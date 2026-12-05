using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using V2RayClient.Models;

namespace V2RayClient.Services;

public static class ShareLinkCodec
{
    private static readonly string[] SupportedSchemes =
    [
        "vless://", "vmess://", "trojan://", "ss://", "hy2://", "hysteria2://", "tuic://"
    ];

    public static List<ProxyNode> ParseMany(string rawText, string groupId = "local", bool defaultAllowInsecure = false)
    {
        var results = new List<ProxyNode>();
        if (string.IsNullOrWhiteSpace(rawText))
            return results;

        var trimmed = rawText.Trim();

        // Check if entire payload is Base64 / Base64Url encoded subscription text
        if (!ContainsSupportedScheme(trimmed))
        {
            var decoded = TryDecodeBase64(trimmed);
            if (!string.IsNullOrWhiteSpace(decoded) && ContainsSupportedScheme(decoded))
            {
                trimmed = decoded;
            }
        }

        var lines = trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            var node = ParseSingle(line, groupId, defaultAllowInsecure);
            if (node != null && !string.IsNullOrWhiteSpace(node.Address) && node.Port is > 0 and <= 65535)
            {
                results.Add(node);
            }
        }

        return results;
    }

    public static ProxyNode? ParseSingle(string uriText, string groupId = "local", bool defaultAllowInsecure = false)
    {
        if (string.IsNullOrWhiteSpace(uriText))
            return null;

        var line = uriText.Trim();
        try
        {
            if (line.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
                return ParseVless(line, groupId, defaultAllowInsecure);
            if (line.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
                return ParseVmess(line, groupId, defaultAllowInsecure);
            if (line.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase))
                return ParseTrojan(line, groupId, defaultAllowInsecure);
            if (line.StartsWith("ss://", StringComparison.OrdinalIgnoreCase))
                return ParseShadowsocks(line, groupId);
            if (line.StartsWith("hy2://", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase))
                return ParseHysteria2(line, groupId, defaultAllowInsecure);
            if (line.StartsWith("tuic://", StringComparison.OrdinalIgnoreCase))
                return ParseTuic(line, groupId, defaultAllowInsecure);
        }
        catch
        {
            // Ignore malformed URI lines
        }

        return null;
    }

    private static ProxyNode? ParseVless(string raw, string groupId, bool defaultAllowInsecure)
    {
        var uri = new Uri(raw);
        var q = HttpUtility.ParseQueryString(uri.Query);
        var remark = DecodeFragment(uri.Fragment, $"{uri.IdnHost}:{uri.Port}");

        var security = NormalizeLower(q["security"], "none");
        var network = NormalizeNetwork(q["type"] ?? q["network"]);
        var sni = FirstNonEmpty(q["sni"], q["peer"], q["host"]);
        var hostHeader = FirstNonEmpty(q["host"]);
        var path = FirstNonEmpty(q["path"], q["serviceName"]);

        var node = new ProxyNode
        {
            GroupId = groupId,
            Protocol = "vless",
            Remarks = remark,
            Address = TrimIpv6Brackets(uri.IdnHost),
            Port = uri.Port > 0 ? uri.Port : 443,
            Uuid = Uri.UnescapeDataString(uri.UserInfo),
            Flow = NormalizeFlow(q["flow"]),
            Network = network,
            HeaderType = NormalizeLower(q["headerType"], "none"),
            Host = hostHeader,
            Path = path,
            Security = security,
            Sni = sni,
            Fingerprint = NormalizeLower(FirstNonEmpty(q["fp"], q["fingerprint"]), security is "tls" or "reality" ? "chrome" : ""),
            Alpn = FirstNonEmpty(q["alpn"]),
            AllowInsecure = ParseBool(q["allowInsecure"] ?? q["insecure"], defaultAllowInsecure),
            PublicKey = FirstNonEmpty(q["pbk"], q["publicKey"]),
            ShortId = FirstNonEmpty(q["sid"], q["shortId"]),
            SpiderX = FirstNonEmpty(q["spx"], q["spiderX"]),
            CountryFlag = InferCountryFlag(remark),
            RawUri = raw
        };

        return node;
    }

    private static ProxyNode? ParseTrojan(string raw, string groupId, bool defaultAllowInsecure)
    {
        var uri = new Uri(raw);
        var q = HttpUtility.ParseQueryString(uri.Query);
        var remark = DecodeFragment(uri.Fragment, $"{uri.IdnHost}:{uri.Port}");
        var security = NormalizeLower(q["security"], "tls");
        var network = NormalizeNetwork(q["type"] ?? q["network"]);

        return new ProxyNode
        {
            GroupId = groupId,
            Protocol = "trojan",
            Remarks = remark,
            Address = TrimIpv6Brackets(uri.IdnHost),
            Port = uri.Port > 0 ? uri.Port : 443,
            Password = Uri.UnescapeDataString(uri.UserInfo),
            Network = network,
            HeaderType = NormalizeLower(q["headerType"], "none"),
            Host = FirstNonEmpty(q["host"]),
            Path = FirstNonEmpty(q["path"], q["serviceName"]),
            Security = security,
            Sni = FirstNonEmpty(q["sni"], q["peer"], q["host"]),
            Fingerprint = NormalizeLower(FirstNonEmpty(q["fp"], q["fingerprint"]), "chrome"),
            Alpn = FirstNonEmpty(q["alpn"]),
            AllowInsecure = ParseBool(q["allowInsecure"] ?? q["insecure"], defaultAllowInsecure),
            PublicKey = FirstNonEmpty(q["pbk"]),
            ShortId = FirstNonEmpty(q["sid"]),
            CountryFlag = InferCountryFlag(remark),
            RawUri = raw
        };
    }

    private static ProxyNode? ParseVmess(string raw, string groupId, bool defaultAllowInsecure)
    {
        var payload = raw["vmess://".Length..].Trim();
        var decoded = TryDecodeBase64(payload);
        if (!string.IsNullOrWhiteSpace(decoded) && decoded.TrimStart().StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(decoded);
            var root = doc.RootElement;
            var host = GetJsonStr(root, "add");
            var portStr = GetJsonStr(root, "port");
            var port = int.TryParse(portStr, out var p) ? p : 443;
            var ps = FirstNonEmpty(GetJsonStr(root, "ps"), $"{host}:{port}");
            var tlsVal = NormalizeLower(GetJsonStr(root, "tls"), "none");
            var security = tlsVal is "tls" or "1" or "true" ? "tls" : "none";
            var net = NormalizeNetwork(GetJsonStr(root, "net"));

            return new ProxyNode
            {
                GroupId = groupId,
                Protocol = "vmess",
                Remarks = ps,
                Address = TrimIpv6Brackets(host),
                Port = port,
                Uuid = GetJsonStr(root, "id"),
                AlterId = int.TryParse(GetJsonStr(root, "aid"), out var aid) ? aid : 0,
                Method = FirstNonEmpty(GetJsonStr(root, "scy"), "auto"),
                Network = net,
                HeaderType = NormalizeLower(GetJsonStr(root, "type"), "none"),
                Host = GetJsonStr(root, "host"),
                Path = GetJsonStr(root, "path"),
                Security = security,
                Sni = FirstNonEmpty(GetJsonStr(root, "sni"), GetJsonStr(root, "host")),
                Fingerprint = NormalizeLower(GetJsonStr(root, "fp"), security == "tls" ? "chrome" : ""),
                Alpn = GetJsonStr(root, "alpn"),
                AllowInsecure = ParseBool(GetJsonStr(root, "allowInsecure"), defaultAllowInsecure),
                CountryFlag = InferCountryFlag(ps),
                RawUri = raw
            };
        }

        // Fallback URL-style vmess://
        var uri = new Uri(raw);
        var q = HttpUtility.ParseQueryString(uri.Query);
        var remark = DecodeFragment(uri.Fragment, $"{uri.IdnHost}:{uri.Port}");
        var userParts = Uri.UnescapeDataString(uri.UserInfo).Split(':', 2);
        var uuid = userParts.Length == 2 ? userParts[1] : userParts[0];
        var method = userParts.Length == 2 ? userParts[0] : "auto";

        return new ProxyNode
        {
            GroupId = groupId,
            Protocol = "vmess",
            Remarks = remark,
            Address = TrimIpv6Brackets(uri.IdnHost),
            Port = uri.Port > 0 ? uri.Port : 443,
            Uuid = uuid,
            Method = method,
            Network = NormalizeNetwork(q["type"] ?? q["network"]),
            Host = FirstNonEmpty(q["host"]),
            Path = FirstNonEmpty(q["path"]),
            Security = ParseBool(q["tls"], false) || string.Equals(q["security"], "tls", StringComparison.OrdinalIgnoreCase) ? "tls" : "none",
            Sni = FirstNonEmpty(q["sni"], q["peer"]),
            AllowInsecure = ParseBool(q["allowInsecure"], defaultAllowInsecure),
            CountryFlag = InferCountryFlag(remark),
            RawUri = raw
        };
    }

    private static ProxyNode? ParseShadowsocks(string raw, string groupId)
    {
        var body = raw["ss://".Length..];
        var remark = "";
        var hashIdx = body.IndexOf('#');
        if (hashIdx >= 0)
        {
            remark = Uri.UnescapeDataString(body[(hashIdx + 1)..]);
            body = body[..hashIdx];
        }

        var queryIdx = body.IndexOf('?');
        if (queryIdx >= 0)
        {
            body = body[..queryIdx];
        }

        string userInfo;
        string hostPort;
        if (body.Contains('@'))
        {
            var atIdx = body.LastIndexOf('@');
            var rawUser = body[..atIdx];
            hostPort = body[(atIdx + 1)..];
            var decodedUser = TryDecodeBase64(Uri.UnescapeDataString(rawUser));
            userInfo = !string.IsNullOrWhiteSpace(decodedUser) && decodedUser.Contains(':')
                ? decodedUser
                : Uri.UnescapeDataString(rawUser);
        }
        else
        {
            var decodedAll = TryDecodeBase64(body) ?? "";
            var atIdx = decodedAll.LastIndexOf('@');
            if (atIdx < 0) return null;
            userInfo = decodedAll[..atIdx];
            hostPort = decodedAll[(atIdx + 1)..];
        }

        var colonIdx = userInfo.IndexOf(':');
        if (colonIdx < 0) return null;
        var method = userInfo[..colonIdx];
        var password = userInfo[(colonIdx + 1)..];

        if (!Uri.TryCreate($"http://{hostPort}", UriKind.Absolute, out var hostUri))
            return null;

        var finalRemark = string.IsNullOrWhiteSpace(remark) ? $"{hostUri.IdnHost}:{hostUri.Port}" : remark;
        return new ProxyNode
        {
            GroupId = groupId,
            Protocol = "shadowsocks",
            Remarks = finalRemark,
            Address = TrimIpv6Brackets(hostUri.IdnHost),
            Port = hostUri.Port > 0 ? hostUri.Port : 8388,
            Method = method,
            Password = password,
            Network = "tcp",
            Security = "none",
            CountryFlag = InferCountryFlag(finalRemark),
            RawUri = raw
        };
    }

    private static ProxyNode? ParseHysteria2(string raw, string groupId, bool defaultAllowInsecure)
    {
        var normalized = raw.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase)
            ? "hy2://" + raw["hysteria2://".Length..]
            : raw;
        var uri = new Uri(normalized);
        var q = HttpUtility.ParseQueryString(uri.Query);
        var remark = DecodeFragment(uri.Fragment, $"{uri.IdnHost}:{uri.Port}");

        return new ProxyNode
        {
            GroupId = groupId,
            Protocol = "hysteria2",
            Remarks = remark,
            Address = TrimIpv6Brackets(uri.IdnHost),
            Port = uri.Port > 0 ? uri.Port : 443,
            Password = Uri.UnescapeDataString(uri.UserInfo),
            Security = "tls",
            Sni = FirstNonEmpty(q["sni"], uri.IdnHost),
            Alpn = FirstNonEmpty(q["alpn"], "h3"),
            AllowInsecure = ParseBool(q["insecure"] ?? q["allowInsecure"], defaultAllowInsecure),
            Obfs = FirstNonEmpty(q["obfs"]),
            ObfsPassword = FirstNonEmpty(q["obfs-password"]),
            CountryFlag = InferCountryFlag(remark),
            RawUri = raw
        };
    }

    private static ProxyNode? ParseTuic(string raw, string groupId, bool defaultAllowInsecure)
    {
        var uri = new Uri(raw);
        var q = HttpUtility.ParseQueryString(uri.Query);
        var remark = DecodeFragment(uri.Fragment, $"{uri.IdnHost}:{uri.Port}");
        var parts = Uri.UnescapeDataString(uri.UserInfo).Split(':', 2);

        return new ProxyNode
        {
            GroupId = groupId,
            Protocol = "tuic",
            Remarks = remark,
            Address = TrimIpv6Brackets(uri.IdnHost),
            Port = uri.Port > 0 ? uri.Port : 443,
            Uuid = parts[0],
            Password = parts.Length > 1 ? parts[1] : "",
            Security = "tls",
            Sni = FirstNonEmpty(q["sni"], uri.IdnHost),
            Alpn = FirstNonEmpty(q["alpn"], "h3"),
            AllowInsecure = ParseBool(q["allow_insecure"] ?? q["insecure"] ?? q["allowInsecure"], defaultAllowInsecure),
            CongestionControl = FirstNonEmpty(q["congestion_control"], "bbr"),
            CountryFlag = InferCountryFlag(remark),
            RawUri = raw
        };
    }

    public static string ToShareUri(ProxyNode node)
    {
        var host = node.Address.Contains(':') && !node.Address.StartsWith('[')
            ? $"[{node.Address}]"
            : node.Address;
        var remark = Uri.EscapeDataString(string.IsNullOrWhiteSpace(node.Remarks) ? $"{node.Address}:{node.Port}" : node.Remarks);

        switch (node.Protocol.ToLowerInvariant())
        {
            case "vless":
            {
                var q = new List<string> { "encryption=none" };
                if (!string.IsNullOrWhiteSpace(node.Flow))
                    q.Add($"flow={Uri.EscapeDataString(node.Flow)}");
                q.Add($"security={Uri.EscapeDataString(string.IsNullOrWhiteSpace(node.Security) ? "none" : node.Security)}");
                q.Add($"type={Uri.EscapeDataString(string.IsNullOrWhiteSpace(node.Network) ? "tcp" : node.Network)}");
                if (!string.IsNullOrWhiteSpace(node.HeaderType) && node.HeaderType != "none")
                    q.Add($"headerType={Uri.EscapeDataString(node.HeaderType)}");
                if (!string.IsNullOrWhiteSpace(node.Sni))
                    q.Add($"sni={Uri.EscapeDataString(node.Sni)}");
                if (!string.IsNullOrWhiteSpace(node.Fingerprint))
                    q.Add($"fp={Uri.EscapeDataString(node.Fingerprint)}");
                if (!string.IsNullOrWhiteSpace(node.Alpn))
                    q.Add($"alpn={Uri.EscapeDataString(node.Alpn)}");
                if (!string.IsNullOrWhiteSpace(node.Host))
                    q.Add($"host={Uri.EscapeDataString(node.Host)}");
                if (!string.IsNullOrWhiteSpace(node.Path))
                {
                    var key = node.Network == "grpc" ? "serviceName" : "path";
                    q.Add($"{key}={Uri.EscapeDataString(node.Path)}");
                }
                if (node.Security == "reality")
                {
                    if (!string.IsNullOrWhiteSpace(node.PublicKey))
                        q.Add($"pbk={Uri.EscapeDataString(node.PublicKey)}");
                    if (!string.IsNullOrWhiteSpace(node.ShortId))
                        q.Add($"sid={Uri.EscapeDataString(node.ShortId)}");
                    if (!string.IsNullOrWhiteSpace(node.SpiderX))
                        q.Add($"spx={Uri.EscapeDataString(node.SpiderX)}");
                }
                if (node.AllowInsecure)
                    q.Add("allowInsecure=1");

                return $"vless://{Uri.EscapeDataString(node.Uuid)}@{host}:{node.Port}?{string.Join("&", q)}#{remark}";
            }

            case "trojan":
            {
                var q = new List<string>
                {
                    $"security={Uri.EscapeDataString(string.IsNullOrWhiteSpace(node.Security) ? "tls" : node.Security)}",
                    $"type={Uri.EscapeDataString(string.IsNullOrWhiteSpace(node.Network) ? "tcp" : node.Network)}"
                };
                if (!string.IsNullOrWhiteSpace(node.Sni)) q.Add($"sni={Uri.EscapeDataString(node.Sni)}");
                if (!string.IsNullOrWhiteSpace(node.Fingerprint)) q.Add($"fp={Uri.EscapeDataString(node.Fingerprint)}");
                if (!string.IsNullOrWhiteSpace(node.Host)) q.Add($"host={Uri.EscapeDataString(node.Host)}");
                if (!string.IsNullOrWhiteSpace(node.Path)) q.Add($"path={Uri.EscapeDataString(node.Path)}");
                if (node.AllowInsecure) q.Add("allowInsecure=1");
                return $"trojan://{Uri.EscapeDataString(node.Password)}@{host}:{node.Port}?{string.Join("&", q)}#{remark}";
            }

            case "shadowsocks":
            {
                var creds = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{node.Method}:{node.Password}"));
                return $"ss://{creds}@{host}:{node.Port}#{remark}";
            }

            case "hysteria2":
            {
                var q = new List<string>();
                if (!string.IsNullOrWhiteSpace(node.Sni)) q.Add($"sni={Uri.EscapeDataString(node.Sni)}");
                if (node.AllowInsecure) q.Add("insecure=1");
                if (!string.IsNullOrWhiteSpace(node.Obfs)) q.Add($"obfs={Uri.EscapeDataString(node.Obfs)}");
                if (!string.IsNullOrWhiteSpace(node.ObfsPassword)) q.Add($"obfs-password={Uri.EscapeDataString(node.ObfsPassword)}");
                var qs = q.Count > 0 ? "?" + string.Join("&", q) : "";
                return $"hy2://{Uri.EscapeDataString(node.Password)}@{host}:{node.Port}{qs}#{remark}";
            }

            case "vmess":
            {
                var obj = new Dictionary<string, string>
                {
                    ["v"] = "2",
                    ["ps"] = node.Remarks,
                    ["add"] = node.Address,
                    ["port"] = node.Port.ToString(CultureInfo.InvariantCulture),
                    ["id"] = node.Uuid,
                    ["aid"] = node.AlterId.ToString(CultureInfo.InvariantCulture),
                    ["scy"] = string.IsNullOrWhiteSpace(node.Method) ? "auto" : node.Method,
                    ["net"] = node.Network,
                    ["type"] = node.HeaderType,
                    ["host"] = node.Host,
                    ["path"] = node.Path,
                    ["tls"] = node.Security == "tls" ? "tls" : "",
                    ["sni"] = node.Sni,
                    ["alpn"] = node.Alpn,
                    ["fp"] = node.Fingerprint
                };
                var json = JsonSerializer.Serialize(obj);
                return "vmess://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
            }

            default:
                return !string.IsNullOrWhiteSpace(node.RawUri) ? node.RawUri : $"vless://{node.Uuid}@{host}:{node.Port}#{remark}";
        }
    }

    public static string InferCountryFlag(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "🌐";

        // Check if text already contains a regional indicator emoji flag
        for (int i = 0; i < text.Length - 3; i++)
        {
            if (char.IsSurrogatePair(text, i))
            {
                int cp1 = char.ConvertToUtf32(text, i);
                if (cp1 is >= 0x1F1E6 and <= 0x1F1FF && i + 3 < text.Length && char.IsSurrogatePair(text, i + 2))
                {
                    int cp2 = char.ConvertToUtf32(text, i + 2);
                    if (cp2 is >= 0x1F1E6 and <= 0x1F1FF)
                        return text.Substring(i, 4);
                }
            }
        }

        var lower = text.ToLowerInvariant();
        (string[] keys, string flag)[] map =
        [
            (["singapore", "sgp", " sg", "_sg", "-sg"], "🇸🇬"),
            (["india", "indian", "mumbai", "hyderabad", "chennai", " in", "_in"], "🇮🇳"),
            (["united states", "usa", "us-", "aws", "ashburn", "virginia", "silicon", "los angeles", "dallas", "seattle", "new york"], "🇺🇸"),
            (["germany", "frankfurt", "de-", "_de"], "🇩🇪"),
            (["japan", "tokyo", "osaka", "jp-", "_jp"], "🇯🇵"),
            (["united kingdom", "london", "uk-", "_uk", "gb-"], "🇬🇧"),
            (["netherlands", "amsterdam", "nl-", "_nl"], "🇳🇱"),
            (["hong kong", "hk-", "_hk"], "🇭🇰"),
            (["france", "paris", "fr-", "_fr"], "🇫🇷"),
            (["canada", "toronto", "ca-", "_ca"], "🇨🇦"),
            (["australia", "sydney", "au-", "_au"], "🇦🇺"),
            (["korea", "seoul", "kr-", "_kr"], "🇰🇷"),
            (["taiwan", "taipei", "tw-", "_tw"], "🇹🇼"),
            (["uae", "dubai"], "🇦🇪"),
            (["finland", "helsinki"], "🇫🇮"),
            (["sweden", "stockholm"], "🇸🇪"),
            (["switzerland", "zurich"], "🇨🇭"),
            (["turkey", "istanbul"], "🇹🇷"),
            (["brazil", "sao paulo"], "🇧🇷")
        ];

        foreach (var (keys, flag) in map)
        {
            if (keys.Any(k => lower.Contains(k, StringComparison.Ordinal)))
                return flag;
        }

        return "🌐";
    }

    public static string? TryDecodeBase64(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var clean = input.Trim().Replace('-', '+').Replace('_', '/').Replace("\r", "").Replace("\n", "").Replace(" ", "");
        var mod = clean.Length % 4;
        if (mod == 2) clean += "==";
        else if (mod == 3) clean += "=";
        else if (mod == 1) return null;

        try
        {
            var bytes = Convert.FromBase64String(clean);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static bool ContainsSupportedScheme(string s) =>
        SupportedSchemes.Any(scheme => s.Contains(scheme, StringComparison.OrdinalIgnoreCase));

    private static string DecodeFragment(string fragment, string fallback)
    {
        if (string.IsNullOrWhiteSpace(fragment))
            return fallback;
        var raw = fragment.TrimStart('#');
        try
        {
            var decoded = Uri.UnescapeDataString(raw);
            return string.IsNullOrWhiteSpace(decoded) ? fallback : decoded;
        }
        catch
        {
            return string.IsNullOrWhiteSpace(raw) ? fallback : raw;
        }
    }

    private static string TrimIpv6Brackets(string host) =>
        host.Trim().TrimStart('[').TrimEnd(']');

    private static string NormalizeLower(string? val, string fallback) =>
        string.IsNullOrWhiteSpace(val) ? fallback : val.Trim().ToLowerInvariant();

    private static string NormalizeFlow(string? flow)
    {
        if (string.IsNullOrWhiteSpace(flow)) return "";
        var f = flow.Trim().ToLowerInvariant();
        if (f.StartsWith("xtls-rprx-vision", StringComparison.Ordinal))
            return "xtls-rprx-vision";
        return f;
    }

    private static string NormalizeNetwork(string? net)
    {
        var n = NormalizeLower(net, "tcp");
        return n switch
        {
            "websocket" => "ws",
            "h2" => "http",
            "gun" => "grpc",
            "splithttp" or "xhttp" => "httpupgrade",
            _ => n
        };
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }
        return "";
    }

    private static bool ParseBool(string? val, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(val)) return fallback;
        return val.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" => true,
            "0" or "false" or "no" => false,
            _ => fallback
        };
    }

    private static string GetJsonStr(JsonElement root, string prop)
    {
        if (!root.TryGetProperty(prop, out var el)) return "";
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString() ?? "",
            JsonValueKind.Number => el.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }
}
