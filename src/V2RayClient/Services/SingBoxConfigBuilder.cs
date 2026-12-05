using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using V2RayClient.Models;

namespace V2RayClient.Services;

public static class SingBoxConfigBuilder
{
    public static string BuildConfigJson(ProxyNode node, AppSettings settings)
    {
        var root = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["level"] = string.IsNullOrWhiteSpace(settings.LogLevel) ? "info" : settings.LogLevel,
                ["timestamp"] = true
            },
            ["experimental"] = new JsonObject
            {
                ["clash_api"] = new JsonObject
                {
                    ["external_controller"] = $"127.0.0.1:{settings.ClashApiPort}"
                }
            },
            ["dns"] = BuildDns(settings),
            ["inbounds"] = BuildInbounds(settings),
            ["outbounds"] = new JsonArray
            {
                BuildProxyOutbound(node, settings),
                new JsonObject
                {
                    ["type"] = "direct",
                    ["tag"] = "direct"
                }
            },
            ["route"] = BuildRoute(settings)
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject BuildDns(AppSettings settings)
    {
        var servers = new JsonArray();
        var remoteAddr = string.IsNullOrWhiteSpace(settings.RemoteDns) ? "1.1.1.1" : settings.RemoteDns.Trim();
        var directAddr = string.IsNullOrWhiteSpace(settings.DirectDns) ? "8.8.8.8" : settings.DirectDns.Trim();

        var mode = (settings.DnsMode ?? "dou").ToLowerInvariant();
        if (mode == "doh")
        {
            var (host, port, path) = ParseDnsEndpoint(remoteAddr, 443, "/dns-query");
            var remote = new JsonObject
            {
                ["type"] = "https",
                ["tag"] = "dns-remote",
                ["server"] = host,
                ["server_port"] = port,
                ["path"] = path,
                ["detour"] = "proxy",
                ["domain_resolver"] = "dns-direct"
            };
            servers.Add(remote);
        }
        else if (mode == "dot")
        {
            var (host, port, _) = ParseDnsEndpoint(remoteAddr, 853, "");
            servers.Add(new JsonObject
            {
                ["type"] = "tls",
                ["tag"] = "dns-remote",
                ["server"] = host,
                ["server_port"] = port,
                ["detour"] = "proxy",
                ["domain_resolver"] = "dns-direct"
            });
        }
        else
        {
            var (host, port, _) = ParseDnsEndpoint(remoteAddr, 53, "");
            servers.Add(new JsonObject
            {
                ["type"] = "udp",
                ["tag"] = "dns-remote",
                ["server"] = host,
                ["server_port"] = port,
                ["detour"] = "proxy"
            });
        }

        var (directHost, directPort, _) = ParseDnsEndpoint(directAddr, 53, "");
        servers.Add(new JsonObject
        {
            ["type"] = "udp",
            ["tag"] = "dns-direct",
            ["server"] = directHost,
            ["server_port"] = directPort
        });

        var dnsObj = new JsonObject
        {
            ["servers"] = servers,
            ["final"] = "dns-remote"
        };

        if (mode == "fakeip")
        {
            servers.Add(new JsonObject
            {
                ["type"] = "fakeip",
                ["tag"] = "dns-fakeip",
                ["inet4_range"] = "198.18.0.0/15",
                ["inet6_range"] = "fc00::/18"
            });
            dnsObj["rules"] = new JsonArray
            {
                new JsonObject
                {
                    ["query_type"] = new JsonArray("A", "AAAA"),
                    ["server"] = "dns-fakeip"
                }
            };
        }

        return dnsObj;
    }

    private static JsonArray BuildInbounds(AppSettings settings)
    {
        var inbounds = new JsonArray();
        var listenAddr = settings.AllowLan ? "0.0.0.0" : "127.0.0.1";

        if (string.Equals(settings.TunnelMode, "tun", StringComparison.OrdinalIgnoreCase))
        {
            inbounds.Add(new JsonObject
            {
                ["type"] = "tun",
                ["tag"] = "tun-in",
                ["address"] = new JsonArray("172.19.0.1/30"),
                ["mtu"] = settings.TunMtu is >= 1280 and <= 9000 ? settings.TunMtu : 9000,
                ["auto_route"] = true,
                ["strict_route"] = settings.StrictRoute,
                ["stack"] = settings.TunStack is "gvisor" or "mixed" ? settings.TunStack : "system"
            });
        }

        inbounds.Add(new JsonObject
        {
            ["type"] = "mixed",
            ["tag"] = "mixed-in",
            ["listen"] = listenAddr,
            ["listen_port"] = settings.MixedPort is > 0 and <= 65535 ? settings.MixedPort : 2080
        });

        return inbounds;
    }

    private static JsonObject BuildProxyOutbound(ProxyNode node, AppSettings settings)
    {
        var proto = (node.Protocol ?? "vless").ToLowerInvariant();
        var outbound = new JsonObject
        {
            ["type"] = proto,
            ["tag"] = "proxy",
            ["server"] = node.Address.Trim(),
            ["server_port"] = node.Port
        };

        if (!IPAddress.TryParse(node.Address.Trim(), out _))
        {
            outbound["domain_resolver"] = "dns-direct";
        }

        switch (proto)
        {
            case "vless":
                outbound["uuid"] = node.Uuid.Trim();
                if (!string.IsNullOrWhiteSpace(node.Flow) &&
                    string.Equals(node.Network, "tcp", StringComparison.OrdinalIgnoreCase) &&
                    node.Security is "tls" or "reality")
                {
                    outbound["flow"] = node.Flow.Trim();
                }
                outbound["packet_encoding"] = "xudp";
                ApplyTls(outbound, node, settings);
                ApplyTransport(outbound, node);
                ApplyMultiplex(outbound, node, settings);
                break;

            case "vmess":
                outbound["uuid"] = node.Uuid.Trim();
                outbound["security"] = string.IsNullOrWhiteSpace(node.Method) ? "auto" : node.Method.Trim();
                outbound["alter_id"] = node.AlterId;
                outbound["packet_encoding"] = "xudp";
                ApplyTls(outbound, node, settings);
                ApplyTransport(outbound, node);
                ApplyMultiplex(outbound, node, settings);
                break;

            case "trojan":
                outbound["password"] = node.Password;
                ApplyTls(outbound, node, settings);
                ApplyTransport(outbound, node);
                ApplyMultiplex(outbound, node, settings);
                break;

            case "shadowsocks":
                outbound["method"] = string.IsNullOrWhiteSpace(node.Method) || node.Method == "auto"
                    ? "aes-256-gcm"
                    : node.Method.Trim();
                outbound["password"] = node.Password;
                ApplyMultiplex(outbound, node, settings);
                break;

            case "hysteria2":
                outbound["password"] = node.Password;
                if (!string.IsNullOrWhiteSpace(node.Obfs))
                {
                    outbound["obfs"] = new JsonObject
                    {
                        ["type"] = node.Obfs,
                        ["password"] = node.ObfsPassword
                    };
                }
                outbound["tls"] = BuildBasicTls(node, settings, defaultAlpn: "h3");
                break;

            case "tuic":
                outbound["uuid"] = node.Uuid.Trim();
                outbound["password"] = node.Password;
                outbound["congestion_control"] = string.IsNullOrWhiteSpace(node.CongestionControl) ? "bbr" : node.CongestionControl;
                outbound["tls"] = BuildBasicTls(node, settings, defaultAlpn: "h3");
                break;
        }

        return outbound;
    }

    private static void ApplyTls(JsonObject outbound, ProxyNode node, AppSettings settings)
    {
        var sec = (node.Security ?? "none").ToLowerInvariant();
        if (sec is not ("tls" or "reality"))
            return;

        var sni = !string.IsNullOrWhiteSpace(node.Sni)
            ? node.Sni.Trim()
            : (!string.IsNullOrWhiteSpace(node.Host) ? node.Host.Trim() : node.Address.Trim());

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = sni,
            ["insecure"] = node.AllowInsecure || settings.DefaultAllowInsecure
        };

        if (settings.EnableTlsFragment)
        {
            tls["record_fragment"] = true;
        }

        if (!string.IsNullOrWhiteSpace(node.Alpn))
        {
            var alpnArr = new JsonArray();
            foreach (var item in node.Alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                alpnArr.Add(item);
            if (alpnArr.Count > 0)
                tls["alpn"] = alpnArr;
        }

        var fp = !string.IsNullOrWhiteSpace(node.Fingerprint) ? node.Fingerprint.Trim() : (sec == "reality" ? "chrome" : "");
        if (!string.IsNullOrWhiteSpace(fp))
        {
            tls["utls"] = new JsonObject
            {
                ["enabled"] = true,
                ["fingerprint"] = fp
            };
        }

        if (sec == "reality")
        {
            tls["reality"] = new JsonObject
            {
                ["enabled"] = true,
                ["public_key"] = node.PublicKey.Trim(),
                ["short_id"] = node.ShortId.Trim()
            };
        }

        outbound["tls"] = tls;
    }

    private static JsonObject BuildBasicTls(ProxyNode node, AppSettings settings, string defaultAlpn)
    {
        var sni = !string.IsNullOrWhiteSpace(node.Sni) ? node.Sni.Trim() : node.Address.Trim();
        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = sni,
            ["insecure"] = node.AllowInsecure || settings.DefaultAllowInsecure
        };
        var alpnText = string.IsNullOrWhiteSpace(node.Alpn) ? defaultAlpn : node.Alpn;
        var arr = new JsonArray();
        foreach (var item in alpnText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            arr.Add(item);
        if (arr.Count > 0)
            tls["alpn"] = arr;
        return tls;
    }

    private static void ApplyTransport(JsonObject outbound, ProxyNode node)
    {
        var net = (node.Network ?? "tcp").ToLowerInvariant();
        switch (net)
        {
            case "ws":
            {
                var (cleanPath, earlyData) = ExtractWsEarlyData(node.Path);
                var ws = new JsonObject
                {
                    ["type"] = "ws",
                    ["path"] = string.IsNullOrWhiteSpace(cleanPath) ? "/" : cleanPath
                };
                if (!string.IsNullOrWhiteSpace(node.Host))
                {
                    ws["headers"] = new JsonObject { ["Host"] = node.Host.Trim() };
                }
                if (earlyData > 0)
                {
                    ws["max_early_data"] = earlyData;
                    ws["early_data_header_name"] = "Sec-WebSocket-Protocol";
                }
                outbound["transport"] = ws;
                break;
            }

            case "grpc":
            {
                outbound["transport"] = new JsonObject
                {
                    ["type"] = "grpc",
                    ["service_name"] = (node.Path ?? "").TrimStart('/')
                };
                break;
            }

            case "http":
            {
                var http = new JsonObject
                {
                    ["type"] = "http",
                    ["path"] = string.IsNullOrWhiteSpace(node.Path) ? "/" : node.Path
                };
                if (!string.IsNullOrWhiteSpace(node.Host))
                {
                    var hosts = new JsonArray();
                    foreach (var h in node.Host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        hosts.Add(h);
                    if (hosts.Count > 0) http["host"] = hosts;
                }
                outbound["transport"] = http;
                break;
            }

            case "httpupgrade":
            {
                var hu = new JsonObject
                {
                    ["type"] = "httpupgrade",
                    ["path"] = string.IsNullOrWhiteSpace(node.Path) ? "/" : node.Path
                };
                if (!string.IsNullOrWhiteSpace(node.Host))
                    hu["host"] = node.Host.Trim();
                outbound["transport"] = hu;
                break;
            }

            case "quic":
            {
                outbound["transport"] = new JsonObject { ["type"] = "quic" };
                break;
            }

            case "tcp":
            {
                if (string.Equals(node.HeaderType, "http", StringComparison.OrdinalIgnoreCase))
                {
                    var http = new JsonObject
                    {
                        ["type"] = "http",
                        ["path"] = string.IsNullOrWhiteSpace(node.Path) ? "/" : node.Path
                    };
                    if (!string.IsNullOrWhiteSpace(node.Host))
                        http["host"] = new JsonArray(node.Host.Trim());
                    outbound["transport"] = http;
                }
                break;
            }
        }
    }

    private static void ApplyMultiplex(JsonObject outbound, ProxyNode node, AppSettings settings)
    {
        if (!settings.EnableMux)
            return;

        // XTLS Vision cannot be combined with multiplex
        if (!string.IsNullOrWhiteSpace(node.Flow))
            return;

        outbound["multiplex"] = new JsonObject
        {
            ["enabled"] = true,
            ["protocol"] = "h2mux",
            ["max_connections"] = 4,
            ["min_streams"] = 4
        };
    }

    private static JsonObject BuildRoute(AppSettings settings)
    {
        var rules = new JsonArray();

        if (settings.Sniffing)
        {
            rules.Add(new JsonObject { ["action"] = "sniff" });
        }

        rules.Add(new JsonObject
        {
            ["protocol"] = "dns",
            ["action"] = "hijack-dns"
        });

        var blocked = SplitList(settings.CustomBlockedDomains);
        if (string.Equals(settings.RoutingPreset, "block_ads", StringComparison.OrdinalIgnoreCase))
        {
            blocked.AddRange(["doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com", "app-measurement.com"]);
        }
        if (blocked.Count > 0)
        {
            var (domains, cidrs) = PartitionDomainsAndCidrs(blocked);
            if (domains.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["domain_suffix"] = ToJsonArray(domains),
                    ["action"] = "reject"
                });
            }
            if (cidrs.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["ip_cidr"] = ToJsonArray(cidrs),
                    ["action"] = "reject"
                });
            }
        }

        var directList = SplitList(settings.CustomDirectDomains);
        if (directList.Count > 0)
        {
            var (domains, cidrs) = PartitionDomainsAndCidrs(directList);
            if (domains.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["domain_suffix"] = ToJsonArray(domains),
                    ["outbound"] = "direct"
                });
            }
            if (cidrs.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["ip_cidr"] = ToJsonArray(cidrs),
                    ["outbound"] = "direct"
                });
            }
        }

        var proxyList = SplitList(settings.CustomProxyDomains);
        if (proxyList.Count > 0)
        {
            var (domains, cidrs) = PartitionDomainsAndCidrs(proxyList);
            if (domains.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["domain_suffix"] = ToJsonArray(domains),
                    ["outbound"] = "proxy"
                });
            }
            if (cidrs.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["ip_cidr"] = ToJsonArray(cidrs),
                    ["outbound"] = "proxy"
                });
            }
        }

        if (!string.Equals(settings.RoutingPreset, "global", StringComparison.OrdinalIgnoreCase))
        {
            rules.Add(new JsonObject
            {
                ["domain_suffix"] = new JsonArray("local", "lan", "localhost"),
                ["outbound"] = "direct"
            });
            rules.Add(new JsonObject
            {
                ["ip_is_private"] = true,
                ["outbound"] = "direct"
            });
        }

        return new JsonObject
        {
            ["default_domain_resolver"] = "dns-direct",
            ["auto_detect_interface"] = true,
            ["rules"] = rules,
            ["final"] = "proxy"
        };
    }

    private static (string Path, int EarlyData) ExtractWsEarlyData(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return ("/", 0);

        var path = rawPath.Trim();
        var qIdx = path.IndexOf('?');
        if (qIdx < 0)
            return (path, 0);

        var basePath = path[..qIdx];
        var query = HttpUtility.ParseQueryString(path[(qIdx + 1)..]);
        var edStr = query["ed"];
        if (int.TryParse(edStr, out var ed) && ed > 0)
        {
            query.Remove("ed");
            var remaining = query.ToString();
            var finalPath = string.IsNullOrWhiteSpace(basePath) ? "/" : basePath;
            if (!string.IsNullOrWhiteSpace(remaining))
                finalPath += "?" + remaining;
            return (finalPath, ed);
        }

        return (path, 0);
    }

    private static (string Host, int Port, string Path) ParseDnsEndpoint(string input, int defaultPort, string defaultPath)
    {
        var s = input.Trim();
        if (s.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(s, UriKind.Absolute, out var uri))
        {
            var port = uri.IsDefaultPort ? defaultPort : uri.Port;
            var path = string.IsNullOrWhiteSpace(uri.AbsolutePath) || uri.AbsolutePath == "/" ? defaultPath : uri.AbsolutePath;
            return (uri.IdnHost, port, path);
        }

        if (Uri.TryCreate($"https://{s}", UriKind.Absolute, out var fallbackUri))
        {
            var port = fallbackUri.IsDefaultPort ? defaultPort : fallbackUri.Port;
            var path = string.IsNullOrWhiteSpace(fallbackUri.AbsolutePath) || fallbackUri.AbsolutePath == "/" ? defaultPath : fallbackUri.AbsolutePath;
            return (fallbackUri.IdnHost, port, path);
        }

        return (s, defaultPort, defaultPath);
    }

    private static List<string> SplitList(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return text
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !x.StartsWith('#'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static (List<string> Domains, List<string> Cidrs) PartitionDomainsAndCidrs(List<string> items)
    {
        var domains = new List<string>();
        var cidrs = new List<string>();
        foreach (var raw in items)
        {
            var item = raw.Trim().TrimStart('.');
            if (string.IsNullOrWhiteSpace(item)) continue;
            if (item.Contains('/') || IPAddress.TryParse(item, out _))
            {
                cidrs.Add(item.Contains('/') ? item : (item.Contains(':') ? $"{item}/128" : $"{item}/32"));
            }
            else
            {
                domains.Add(item);
            }
        }
        return (domains, cidrs);
    }

    private static JsonArray ToJsonArray(IEnumerable<string> items)
    {
        var arr = new JsonArray();
        foreach (var item in items)
            arr.Add(item);
        return arr;
    }
}
