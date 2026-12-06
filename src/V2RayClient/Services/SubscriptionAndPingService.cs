using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using V2RayClient.Models;

namespace V2RayClient.Services;

public static class SubscriptionAndPingService
{
    public static async Task<(SubscriptionGroup Group, List<ProxyNode> Nodes)> FetchSubscriptionAsync(
        string url,
        string? customName,
        AppSettings settings,
        string? existingGroupId = null,
        CancellationToken ct = default)
    {
        using var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseProxy = false
        };
        using var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        var ua = string.IsNullOrWhiteSpace(settings.SubUserAgent) ? "V2RayClient/1.0 (Windows; sing-box)" : settings.SubUserAgent.Trim();
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ua);
        if (settings.SendHwidHeader && !string.IsNullOrWhiteSpace(settings.DeviceId))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("x-hwid", settings.DeviceId);
            client.DefaultRequestHeaders.TryAddWithoutValidation("x-device-os", "Windows");
            client.DefaultRequestHeaders.TryAddWithoutValidation("x-ver-os", Environment.OSVersion.Version.ToString());
            client.DefaultRequestHeaders.TryAddWithoutValidation("x-device-model", "Desktop");
        }

        using var resp = await client.GetAsync(url.Trim(), ct);
        resp.EnsureSuccessStatusCode();

        var body = await resp.Content.ReadAsStringAsync(ct);
        var groupId = existingGroupId ?? Guid.NewGuid().ToString("N");

        var group = new SubscriptionGroup
        {
            Id = groupId,
            Url = url.Trim(),
            Name = !string.IsNullOrWhiteSpace(customName)
                ? customName.Trim()
                : ExtractProfileTitle(resp, url),
            LastUpdatedUtc = DateTime.UtcNow
        };

        ParseSubscriptionUserInfo(resp, group);

        var nodes = ShareLinkCodec.ParseMany(body, groupId, settings.DefaultAllowInsecure);
        return (group, nodes);
    }

    public static async Task<int> PingNodeAsync(
        ProxyNode node,
        AppSettings settings,
        bool useLiveLocalProxy,
        CancellationToken ct = default)
    {
        var timeoutMs = Math.Clamp(settings.PingTimeoutMs, 1000, 15000);

        if (useLiveLocalProxy && !string.Equals(settings.PingMode, "tcp", StringComparison.OrdinalIgnoreCase))
        {
            var urlDelay = await ProbeTunnelHealthAsync(settings, ct);
            node.LatencyMs = urlDelay;
            return urlDelay;
        }

        var tcpDelay = await MeasureTcpLatencyAsync(node.Address, node.Port, timeoutMs, ct);
        node.LatencyMs = tcpDelay;
        return tcpDelay;
    }

    public static async Task PingManyAsync(
        IEnumerable<ProxyNode> nodes,
        AppSettings settings,
        string? connectedNodeId,
        Action<ProxyNode>? onEachUpdated = null,
        CancellationToken ct = default)
    {
        using var sem = new SemaphoreSlim(12);
        var tasks = nodes.Select(async node =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var useProxy = !string.IsNullOrWhiteSpace(connectedNodeId) && node.Id == connectedNodeId;
                await PingNodeAsync(node, settings, useProxy, ct);
                onEachUpdated?.Invoke(node);
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    /// <summary>
    /// Detects the country of the connected server. Asks public geo-IP services through the live
    /// tunnel first (gives the real exit location, even behind CDNs), then falls back to a direct
    /// lookup of the server's own IP. Returns an ISO alpha-2 code, or null if undetermined.
    /// </summary>
    public static async Task<string?> ResolveCountryCodeAsync(string serverAddress, int mixedPort, CancellationToken ct = default)
    {
        var viaProxy = await QueryCountryAsync("https://ipwho.is/", "country_code", mixedPort, ct)
                       ?? await QueryCountryAsync("http://ip-api.com/json/?fields=status,countryCode", "countryCode", mixedPort, ct);
        if (viaProxy != null)
            return viaProxy;

        try
        {
            var ip = System.Net.IPAddress.TryParse(serverAddress.Trim(), out var parsed)
                ? parsed
                : (await Dns.GetHostAddressesAsync(serverAddress.Trim(), ct)).FirstOrDefault();
            if (ip != null)
                return await QueryCountryAsync($"https://ipwho.is/{ip}", "country_code", null, ct);
        }
        catch
        {
            // Undetermined
        }
        return null;
    }

    private static async Task<string?> QueryCountryAsync(string url, string field, int? mixedPort, CancellationToken ct)
    {
        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = mixedPort.HasValue,
                Proxy = mixedPort.HasValue ? new WebProxy($"http://127.0.0.1:{mixedPort.Value}") : null,
                ConnectTimeout = TimeSpan.FromSeconds(5)
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "V2RayClient/1.0");
            var json = await client.GetStringAsync(url, ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(field, out var el))
            {
                var code = el.GetString();
                if (!string.IsNullOrWhiteSpace(code) && code.Trim().Length == 2)
                    return code.Trim().ToUpperInvariant();
            }
        }
        catch
        {
            // Try next provider
        }
        return null;
    }

    /// <summary>
    /// End-to-end tunnel reachability check through the local mixed proxy.
    /// Tries the user's configured test URL first, then a secondary lightweight 204 endpoint
    /// so single-CDN hiccups do not cause false "Server unreachable" alarms.
    /// Returns latency in ms (> 0) when reachable, or -1 when the tunnel cannot reach the internet.
    /// </summary>
    public static async Task<int> ProbeTunnelHealthAsync(AppSettings settings, CancellationToken ct = default)
    {
        var timeoutMs = Math.Clamp(settings.PingTimeoutMs, 1500, 10000);
        var primaryUrl = string.IsNullOrWhiteSpace(settings.PingTestUrl)
            ? "https://cp.cloudflare.com/generate_204"
            : settings.PingTestUrl.Trim();

        var ms = await MeasureViaLocalProxyAsync(settings.MixedPort, primaryUrl, timeoutMs, ct);
        if (ms > 0)
            return ms;

        const string fallbackUrl = "http://www.gstatic.com/generate_204";
        if (!string.Equals(primaryUrl, fallbackUrl, StringComparison.OrdinalIgnoreCase))
        {
            ms = await MeasureViaLocalProxyAsync(settings.MixedPort, fallbackUrl, timeoutMs, ct);
            if (ms > 0)
                return ms;
        }

        return -1;
    }

    private static async Task<int> MeasureViaLocalProxyAsync(int mixedPort, string testUrl, int timeoutMs, CancellationToken ct)
    {
        try
        {
            var url = string.IsNullOrWhiteSpace(testUrl) ? "https://cp.cloudflare.com/generate_204" : testUrl.Trim();
            using var handler = new SocketsHttpHandler
            {
                Proxy = new WebProxy($"http://127.0.0.1:{mixedPort}"),
                UseProxy = true,
                ConnectTimeout = TimeSpan.FromMilliseconds(timeoutMs)
            };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromMilliseconds(timeoutMs)
            };

            var sw = Stopwatch.StartNew();
            using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            sw.Stop();
            if ((int)resp.StatusCode is >= 200 and < 400)
                return Math.Max(1, (int)sw.ElapsedMilliseconds);
        }
        catch
        {
            // Fall back
        }
        return -1;
    }

    private static async Task<int> MeasureTcpLatencyAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            using var tcp = new TcpClient();
            var sw = Stopwatch.StartNew();
            await tcp.ConnectAsync(host.Trim(), port, cts.Token);
            sw.Stop();
            return Math.Max(1, (int)sw.ElapsedMilliseconds);
        }
        catch
        {
            return -1;
        }
    }

    private static string ExtractProfileTitle(HttpResponseMessage resp, string url)
    {
        if (resp.Headers.TryGetValues("profile-title", out var vals))
        {
            var raw = vals.FirstOrDefault() ?? "";
            if (raw.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
            {
                var decoded = ShareLinkCodec.TryDecodeBase64(raw["base64:".Length..]);
                if (!string.IsNullOrWhiteSpace(decoded)) return decoded.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(raw))
            {
                return raw.Trim();
            }
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var u))
            return $"Subscription-{u.Host}";

        return "Subscription";
    }

    private static void ParseSubscriptionUserInfo(HttpResponseMessage resp, SubscriptionGroup group)
    {
        IEnumerable<string>? values = null;
        if (!resp.Headers.TryGetValues("Subscription-Userinfo", out values) &&
            !resp.Headers.TryGetValues("subscription-userinfo", out values))
        {
            return;
        }

        var header = values.FirstOrDefault() ?? "";
        foreach (var part in header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length != 2) continue;
            if (!long.TryParse(kv[1], out var val)) continue;

            switch (kv[0].ToLowerInvariant())
            {
                case "upload":
                    group.UploadBytes = Math.Max(0, val);
                    break;
                case "download":
                    group.DownloadBytes = Math.Max(0, val);
                    break;
                case "total":
                    group.TotalBytes = Math.Max(0, val);
                    break;
                case "expire":
                    group.ExpireUnix = val > 0 ? val : null;
                    break;
            }
        }
    }
}
