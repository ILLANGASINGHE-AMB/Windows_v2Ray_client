using System.Text.Json.Serialization;

namespace V2RayClient.Models;

public sealed class ProxyNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GroupId { get; set; } = "local";
    public string Protocol { get; set; } = "vless";
    public string Remarks { get; set; } = "New VLESS Server";
    public string Address { get; set; } = "";
    public int Port { get; set; } = 443;

    // Auth
    public string Uuid { get; set; } = "";
    public string Password { get; set; } = "";
    public string Method { get; set; } = "auto";
    public int AlterId { get; set; } = 0;
    public string Flow { get; set; } = "";

    // Transport
    public string Network { get; set; } = "tcp"; // tcp, ws, grpc, http, httpupgrade, quic
    public string HeaderType { get; set; } = "none";
    public string Host { get; set; } = "";
    public string Path { get; set; } = "";

    // TLS / REALITY
    public string Security { get; set; } = "tls"; // none, tls, reality
    public string Sni { get; set; } = "";
    public string Fingerprint { get; set; } = "chrome";
    public string Alpn { get; set; } = "";
    public bool AllowInsecure { get; set; } = false;
    public string PublicKey { get; set; } = "";
    public string ShortId { get; set; } = "";
    public string SpiderX { get; set; } = "";

    // Hysteria2 / TUIC extras
    public string Obfs { get; set; } = "";
    public string ObfsPassword { get; set; } = "";
    public string CongestionControl { get; set; } = "bbr";

    // Runtime / UI metadata
    public string RawUri { get; set; } = "";
    public int? LatencyMs { get; set; }
    public string CountryFlag { get; set; } = "";
    public bool GeoVerified { get; set; }

    [JsonIgnore]
    public string ProtocolBadge => Protocol.ToUpperInvariant() switch
    {
        "SHADOWSOCKS" => "SS",
        "HYSTERIA2" => "HY2",
        var p => p
    };
}

public sealed class SubscriptionGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Subscription";
    public string Url { get; set; } = "";
    public long UploadBytes { get; set; }
    public long DownloadBytes { get; set; }
    public long TotalBytes { get; set; }
    public long? ExpireUnix { get; set; }
    public DateTime? LastUpdatedUtc { get; set; }
    public bool Collapsed { get; set; }
}

public sealed class AppSettings
{
    public string Language { get; set; } = "English";
    public string DeviceId { get; set; } = Guid.NewGuid().ToString("D").ToUpperInvariant();
    public string? SelectedNodeId { get; set; }

    // Main page quick toggles
    public bool StopOnSleep { get; set; } = false;
    public bool SmartConnect { get; set; } = false;

    // Appearance & Window
    public bool MaskIpAddresses { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool AlwaysOnTop { get; set; } = false;
    public string SortBy { get; set; } = "ping"; // ping, name, manual

    // Tunnel Settings
    public string TunnelMode { get; set; } = "system_proxy"; // system_proxy, tun, proxy_only
    public int MixedPort { get; set; } = 2080;
    public int ClashApiPort { get; set; } = 19090;
    public bool AllowLan { get; set; } = false;
    public string TunStack { get; set; } = "system"; // system, gvisor, mixed
    public int TunMtu { get; set; } = 9000;
    public bool StrictRoute { get; set; } = true;

    // DNS Settings
    public string DnsMode { get; set; } = "dou"; // dou, doh, dot, fakeip
    public string RemoteDns { get; set; } = "1.1.1.1";
    public string DirectDns { get; set; } = "8.8.8.8";

    // Routing Settings
    public string RoutingPreset { get; set; } = "bypass_lan"; // bypass_lan, global, block_ads
    public string CustomDirectDomains { get; set; } = "";
    public string CustomProxyDomains { get; set; } = "";
    public string CustomBlockedDomains { get; set; } = "";

    // Subscription Settings
    public bool AutoUpdateSubOnStart { get; set; } = false;
    public int AutoUpdateIntervalHours { get; set; } = 12;
    public bool SendHwidHeader { get; set; } = true;
    public string SubUserAgent { get; set; } = "V2RayClient/1.0 (Windows; sing-box)";

    // Speed Test & Watchdog Settings
    public string PingMode { get; set; } = "auto"; // auto, tcp, url
    public string PingTestUrl { get; set; } = "https://cp.cloudflare.com/generate_204";
    public int PingTimeoutMs { get; set; } = 4000;
    public bool AutoFailover { get; set; } = true;
    public int HealthCheckIntervalSec { get; set; } = 20;

    // Advanced Settings
    public bool EnableMux { get; set; } = false;
    public bool EnableTlsFragment { get; set; } = false;
    public bool DefaultAllowInsecure { get; set; } = false;
    public bool Sniffing { get; set; } = true;
    public string LogLevel { get; set; } = "info";
}

public sealed class AppStateData
{
    public AppSettings Settings { get; set; } = new();
    public List<SubscriptionGroup> Groups { get; set; } =
    [
        new SubscriptionGroup
        {
            Id = "local",
            Name = "Local",
            Url = ""
        }
    ];
    public List<ProxyNode> Nodes { get; set; } = [];
}

public sealed class RuntimeStatusDto
{
    public bool Connected { get; set; }
    public bool Connecting { get; set; }
    public string? ActiveNodeId { get; set; }
    public string ActiveNodeName { get; set; } = "";
    public string ActiveAddress { get; set; } = "";
    public string CountryFlag { get; set; } = "";
    public double MemoryMb { get; set; }
    public long UploadBytes { get; set; }
    public long DownloadBytes { get; set; }
    public long UploadSpeedBps { get; set; }
    public long DownloadSpeedBps { get; set; }
    public int? ActivePingMs { get; set; }
    public string HealthState { get; set; } = "idle"; // idle, checking, healthy, degraded, unreachable
    public int ConsecutiveFailures { get; set; }
    public string HealthMessage { get; set; } = "";
    public string CoreVersion { get; set; } = "";
    public bool CoreReady { get; set; }
    public bool IsAdmin { get; set; }
    public string LastError { get; set; } = "";
}
