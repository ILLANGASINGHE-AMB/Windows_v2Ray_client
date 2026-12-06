using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using V2RayClient.Models;
using V2RayClient.Services;

namespace V2RayClient;

public sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions WebJsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly StateStore _store;
    private readonly TunnelEngine _engine;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayConnectItem;
    private readonly ToolStripMenuItem _trayStatusItem;
    private readonly bool _startMinimized;
    private readonly bool _autoConnectOnLaunch;
    private bool _allowExit;
    private bool _webReady;
    private DateTime _lastPushUtc = DateTime.MinValue;
    private string _lastPushedHealthState = "idle";
    private readonly SemaphoreSlim _failoverLock = new(1, 1);
    private readonly Dictionary<string, DateTime> _recentFailedNodes = new();
    private string? _notifiedOutageNodeId;
    private bool _reconnectedOnceForOutage;

    public MainForm(StateStore store, TunnelEngine engine, bool startMinimized, bool autoConnectOnLaunch)
    {
        _store = store;
        _engine = engine;
        _startMinimized = startMinimized;
        _autoConnectOnLaunch = autoConnectOnLaunch;

        Text = "V2Ray Client";
        Size = new Size(436, 820);
        MinimumSize = new Size(390, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(24, 24, 26);
        ForeColor = Color.White;
        Icon = AppPaths.LoadEmbeddedAppIcon();
        TopMost = _store.Data.Settings.AlwaysOnTop;

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(24, 24, 26)
        };
        Controls.Add(_webView);

        // System Tray Menu
        var trayMenu = new ContextMenuStrip();
        _trayStatusItem = new ToolStripMenuItem("V2Ray Client • Disconnected") { Enabled = false };
        _trayConnectItem = new ToolStripMenuItem("Connect", null, async (_, _) => await ToggleConnectionAsync());
        var trayOpenItem = new ToolStripMenuItem("Show V2Ray Client", null, (_, _) => RestoreFromTray());
        var trayResetProxyItem = new ToolStripMenuItem("Reset System Proxy", null, (_, _) =>
        {
            WindowsSystemHelper.DisableSystemProxy();
        });
        var trayQuitItem = new ToolStripMenuItem("Quit V2Ray Client", null, async (_, _) => await QuitApplicationAsync());

        trayMenu.Items.Add(_trayStatusItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(_trayConnectItem);
        trayMenu.Items.Add(trayOpenItem);
        trayMenu.Items.Add(trayResetProxyItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(trayQuitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = Icon,
            Text = "V2Ray Client",
            Visible = true,
            ContextMenuStrip = trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        _engine.StateChanged += OnEngineStateChanged;
        _engine.NodeGeoResolved += _ => _store.Save();
        _engine.TunnelHealthFailed += (node, failures) => _ = HandleTunnelUnreachableAsync(node, failures, manualRetry: false);
        _engine.TunnelHealthRestored += OnTunnelHealthRestored;
        _engine.UnexpectedCoreExit += crashedNode => _ = HandleUnexpectedCoreExitAsync(crashedNode);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += OnSessionEnding;

        Load += async (_, _) => await InitializeAsync();
        FormClosing += OnMainFormClosing;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowsSystemHelper.ApplyDarkTitleBar(Handle);
    }

    public void RestoreFromTray()
    {
        if (InvokeRequired)
        {
            BeginInvoke(RestoreFromTray);
            return;
        }

        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private async Task InitializeAsync()
    {
        WindowsSystemHelper.CleanupStaleProxyOnStartup(_store.Data.Settings.MixedPort);

        var (ready, ver, _) = AppPaths.EnsureEmbeddedCoreExtracted();
        _engine.CoreReady = ready;
        if (!string.IsNullOrWhiteSpace(ver))
            _engine.CoreVersion = ver;

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: AppPaths.WebViewDataDir);

            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            core.AddWebResourceRequestedFilter("https://app.v2rayclient.local/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.WebMessageReceived += OnWebMessageReceived;

            core.Navigate("https://app.v2rayclient.local/index.html");
            _webReady = true;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            await OfferWebView2InstallAsync();
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Failed to initialize UI engine:\n{ex.Message}",
                "V2Ray Client",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        if (_startMinimized)
        {
            WindowState = FormWindowState.Minimized;
            Hide();
        }

        if (_store.Data.Settings.AutoUpdateSubOnStart)
        {
            _ = RefreshAllSubscriptionsBackgroundAsync();
        }

        if (_autoConnectOnLaunch)
        {
            await Task.Delay(350);
            await ToggleConnectionAsync(forceConnect: true);
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
            return;

        var path = uri.AbsolutePath.TrimStart('/');
        if (string.IsNullOrWhiteSpace(path))
            path = "index.html";

        var stream = AppPaths.OpenEmbeddedUiAsset(path);
        if (stream == null)
        {
            e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                Stream.Null, 404, "Not Found", "Content-Type: text/plain");
            return;
        }

        var mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".woff2" => "font/woff2",
            ".ico" => "image/x-icon",
            _ => "application/octet-stream"
        };

        e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
            stream, 200, "OK", $"Content-Type: {mime}\r\nCache-Control: no-store");
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string reqId = "";
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            reqId = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            var action = root.TryGetProperty("action", out var actEl) ? actEl.GetString() ?? "" : "";
            var payload = root.TryGetProperty("payload", out var payEl) ? payEl.Clone() : default;

            var result = await HandleRpcAsync(action, payload);
            SendWebResponse(reqId, ok: true, data: result, error: null);
        }
        catch (Exception ex)
        {
            SendWebResponse(reqId, ok: false, data: null, error: ex.Message);
        }
    }

    private async Task<object?> HandleRpcAsync(string action, JsonElement payload)
    {
        switch (action)
        {
            case "getInitialState":
                return BuildFullSnapshot();

            case "toggleConnect":
                _notifiedOutageNodeId = null;
                _reconnectedOnceForOutage = false;
                _recentFailedNodes.Clear();
                return await ToggleConnectionAsync();

            case "retryNow":
                return await RetryOrFailoverNowAsync();

            case "relaunchAsAdmin":
                _store.Save();
                if (WindowsSystemHelper.RelaunchAsAdmin("--autoconnect"))
                {
                    await QuitApplicationAsync();
                    return new { launched = true };
                }
                return new { launched = false, error = "Administrator elevation was cancelled." };

            case "selectNode":
            {
                var nodeId = payload.GetProperty("nodeId").GetString();
                var node = _store.Data.Nodes.FirstOrDefault(n => n.Id == nodeId);
                if (node == null) throw new InvalidOperationException("Server not found.");
                _notifiedOutageNodeId = null;
                _reconnectedOnceForOutage = false;
                _store.Data.Settings.SelectedNodeId = node.Id;
                _store.Save();

                if (_engine.IsConnected)
                {
                    var (ok, needsAdmin, err) = await _engine.StartAsync(node, _store.Data.Settings);
                    return new { state = _store.Data, runtime = _engine.BuildStatusDto(), ok, needsAdmin, error = err };
                }
                return new { state = _store.Data, runtime = _engine.BuildStatusDto(), ok = true };
            }

            case "pingActive":
            {
                var target = _engine.ActiveNode ?? GetSelectedOrFirstNode();
                if (target == null) throw new InvalidOperationException("Add or select a server first.");
                var ms = await SubscriptionAndPingService.PingNodeAsync(
                    target, _store.Data.Settings, _engine.IsConnected);
                if (_engine.ActiveNode?.Id == target.Id)
                    _engine.UpdateActivePing(ms);
                _store.Save();
                return new { nodeId = target.Id, latencyMs = ms, state = _store.Data, runtime = _engine.BuildStatusDto() };
            }

            case "pingAll":
            {
                var groupId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("groupId", out var gEl)
                    ? gEl.GetString()
                    : null;
                var targets = string.IsNullOrWhiteSpace(groupId)
                    ? _store.Data.Nodes.ToList()
                    : _store.Data.Nodes.Where(n => n.GroupId == groupId).ToList();

                await SubscriptionAndPingService.PingManyAsync(
                    targets,
                    _store.Data.Settings,
                    _engine.ActiveNode?.Id,
                    each =>
                    {
                        if (_engine.ActiveNode?.Id == each.Id)
                            _engine.UpdateActivePing(each.LatencyMs);
                        PushWebEvent("nodePingUpdated", new { nodeId = each.Id, latencyMs = each.LatencyMs });
                    });

                SortNodesIfConfigured();
                _store.Save();
                return new { state = _store.Data, runtime = _engine.BuildStatusDto() };
            }

            case "importClipboard":
            {
                string clipText = "";
                Bitmap? clipImage = null;
                if (Clipboard.ContainsText())
                    clipText = Clipboard.GetText();
                else if (Clipboard.ContainsImage() && Clipboard.GetImage() is Bitmap bmp)
                    clipImage = bmp;

                if (clipImage != null)
                {
                    using (clipImage)
                    {
                        var decoded = QrHelper.DecodeQrFromBitmap(clipImage);
                        clipText = string.Join("\n", decoded);
                    }
                }

                if (string.IsNullOrWhiteSpace(clipText))
                    throw new InvalidOperationException("Clipboard is empty. Copy a vless:// link or subscription URL first.");

                return await ImportRawContentAsync(clipText, "local");
            }

            case "importText":
            {
                var text = payload.GetProperty("text").GetString() ?? "";
                var groupId = payload.TryGetProperty("groupId", out var gEl) ? gEl.GetString() ?? "local" : "local";
                return await ImportRawContentAsync(text, groupId);
            }

            case "scanQrScreen":
            {
                var wasVisible = Visible;
                if (wasVisible) Opacity = 0.0;
                await Task.Delay(160);
                List<string> qrTexts;
                try
                {
                    qrTexts = QrHelper.ScanAllScreensForQr();
                }
                finally
                {
                    if (wasVisible) Opacity = 1.0;
                }

                if (qrTexts.Count == 0)
                    throw new InvalidOperationException("No QR code detected on screen.");

                return await ImportRawContentAsync(string.Join("\n", qrTexts), "local");
            }

            case "importFileOrQr":
            {
                using var ofd = new OpenFileDialog
                {
                    Title = "Import QR Image or Config File",
                    Filter = "Supported Files|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.txt;*.json;*.conf|QR Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Config Text Files|*.txt;*.json;*.conf|All Files|*.*"
                };
                if (ofd.ShowDialog(this) != DialogResult.OK)
                    return new { cancelled = true };

                var ext = Path.GetExtension(ofd.FileName).ToLowerInvariant();
                if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
                {
                    var qrList = QrHelper.DecodeQrFromFile(ofd.FileName);
                    if (qrList.Count == 0)
                        throw new InvalidOperationException("No QR code found in the selected image.");
                    return await ImportRawContentAsync(string.Join("\n", qrList), "local");
                }
                else
                {
                    var content = await File.ReadAllTextAsync(ofd.FileName);
                    return await ImportRawContentAsync(content, "local");
                }
            }

            case "saveNode":
            {
                var incoming = JsonSerializer.Deserialize<ProxyNode>(payload.GetRawText(), WebJsonOpts)
                    ?? throw new InvalidOperationException("Invalid server config.");
                if (string.IsNullOrWhiteSpace(incoming.Address))
                    throw new InvalidOperationException("Server address is required.");
                if (incoming.Port is <= 0 or > 65535)
                    throw new InvalidOperationException("Port must be between 1 and 65535.");

                if (string.IsNullOrWhiteSpace(incoming.Id))
                    incoming.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(incoming.GroupId))
                    incoming.GroupId = "local";

                var inferredFlag = ShareLinkCodec.InferCountryFlag(incoming.Remarks);
                var previous = _store.Data.Nodes.FirstOrDefault(n => n.Id == incoming.Id);
                incoming.CountryFlag = inferredFlag != "\U0001F310"
                    ? inferredFlag
                    : (previous != null && previous.Address == incoming.Address && previous.GeoVerified
                        ? previous.CountryFlag
                        : "\U0001F310");
                incoming.GeoVerified = previous != null && previous.Address == incoming.Address && previous.GeoVerified;
                incoming.RawUri = ShareLinkCodec.ToShareUri(incoming);

                var idx = _store.Data.Nodes.FindIndex(n => n.Id == incoming.Id);
                if (idx >= 0)
                    _store.Data.Nodes[idx] = incoming;
                else
                    _store.Data.Nodes.Insert(0, incoming);

                _store.Data.Settings.SelectedNodeId ??= incoming.Id;
                _store.Save();

                if (_engine.IsConnected && _engine.ActiveNode?.Id == incoming.Id)
                {
                    await _engine.StartAsync(incoming, _store.Data.Settings);
                }

                return new { state = _store.Data, runtime = _engine.BuildStatusDto() };
            }

            case "deleteNode":
            {
                var nodeId = payload.GetProperty("nodeId").GetString() ?? "";
                if (_engine.IsConnected && _engine.ActiveNode?.Id == nodeId)
                    await _engine.StopAsync();

                _store.Data.Nodes.RemoveAll(n => n.Id == nodeId);
                if (_store.Data.Settings.SelectedNodeId == nodeId)
                    _store.Data.Settings.SelectedNodeId = _store.Data.Nodes.FirstOrDefault()?.Id;
                _store.Save();
                return new { state = _store.Data, runtime = _engine.BuildStatusDto() };
            }

            case "getShareInfo":
            {
                var nodeId = payload.GetProperty("nodeId").GetString() ?? "";
                var node = _store.Data.Nodes.FirstOrDefault(n => n.Id == nodeId)
                    ?? throw new InvalidOperationException("Server not found.");
                var uri = ShareLinkCodec.ToShareUri(node);
                var qr = QrHelper.GenerateQrPngDataUri(uri);
                var sbJson = SingBoxConfigBuilder.BuildConfigJson(node, _store.Data.Settings);
                return new { uri, qrDataUri = qr, singBoxJson = sbJson, remarks = node.Remarks };
            }

            case "copyText":
            {
                var text = payload.GetProperty("text").GetString() ?? "";
                if (!string.IsNullOrEmpty(text))
                    Clipboard.SetText(text);
                return new { copied = true };
            }

            case "addSubscription":
            {
                var url = payload.GetProperty("url").GetString() ?? "";
                var name = payload.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
                    throw new InvalidOperationException("Enter a valid http:// or https:// subscription URL.");

                var (group, nodes) = await SubscriptionAndPingService.FetchSubscriptionAsync(url, name, _store.Data.Settings);
                _store.Data.Groups.Add(group);
                _store.Data.Nodes.AddRange(nodes);
                if (string.IsNullOrWhiteSpace(_store.Data.Settings.SelectedNodeId) && nodes.Count > 0)
                    _store.Data.Settings.SelectedNodeId = nodes[0].Id;
                _store.Save();
                return new { addedCount = nodes.Count, state = _store.Data };
            }

            case "refreshSubscription":
            {
                var groupId = payload.GetProperty("groupId").GetString() ?? "";
                var existing = _store.Data.Groups.FirstOrDefault(g => g.Id == groupId && !string.IsNullOrWhiteSpace(g.Url))
                    ?? throw new InvalidOperationException("Subscription group not found.");

                var (updatedGroup, freshNodes) = await SubscriptionAndPingService.FetchSubscriptionAsync(
                    existing.Url, existing.Name, _store.Data.Settings, existing.Id);

                existing.UploadBytes = updatedGroup.UploadBytes;
                existing.DownloadBytes = updatedGroup.DownloadBytes;
                existing.TotalBytes = updatedGroup.TotalBytes;
                existing.ExpireUnix = updatedGroup.ExpireUnix;
                existing.LastUpdatedUtc = updatedGroup.LastUpdatedUtc;

                _store.Data.Nodes.RemoveAll(n => n.GroupId == existing.Id);
                _store.Data.Nodes.AddRange(freshNodes);
                _store.Save();
                return new { count = freshNodes.Count, state = _store.Data };
            }

            case "toggleGroupCollapse":
            {
                var groupId = payload.GetProperty("groupId").GetString() ?? "";
                var g = _store.Data.Groups.FirstOrDefault(x => x.Id == groupId);
                if (g != null)
                {
                    g.Collapsed = !g.Collapsed;
                    _store.Save();
                }
                return new { state = _store.Data };
            }

            case "deleteGroup":
            {
                var groupId = payload.GetProperty("groupId").GetString() ?? "";
                if (groupId == "local")
                {
                    _store.Data.Nodes.RemoveAll(n => n.GroupId == "local");
                }
                else
                {
                    _store.Data.Groups.RemoveAll(g => g.Id == groupId);
                    _store.Data.Nodes.RemoveAll(n => n.GroupId == groupId);
                }
                _store.Save();
                return new { state = _store.Data, runtime = _engine.BuildStatusDto() };
            }

            case "exportGroup":
            {
                var groupId = payload.GetProperty("groupId").GetString() ?? "";
                var uris = _store.Data.Nodes
                    .Where(n => string.IsNullOrEmpty(groupId) || n.GroupId == groupId)
                    .Select(ShareLinkCodec.ToShareUri)
                    .ToList();
                var joined = string.Join(Environment.NewLine, uris);
                if (!string.IsNullOrWhiteSpace(joined))
                    Clipboard.SetText(joined);
                return new { count = uris.Count };
            }

            case "updateSettings":
            {
                var prev = JsonSerializer.Serialize(_store.Data.Settings);
                var updated = JsonSerializer.Deserialize<AppSettings>(payload.GetRawText(), WebJsonOpts)
                    ?? throw new InvalidOperationException("Invalid settings payload.");

                var prevSnap = JsonSerializer.Deserialize<AppSettings>(prev)!;
                _store.Data.Settings = updated;
                SortNodesIfConfigured();
                _store.Save();

                TopMost = updated.AlwaysOnTop;
                if (prevSnap.StartWithWindows != updated.StartWithWindows)
                    WindowsSystemHelper.SetStartWithWindows(updated.StartWithWindows);

                bool tunnelChanged =
                    prevSnap.TunnelMode != updated.TunnelMode ||
                    prevSnap.MixedPort != updated.MixedPort ||
                    prevSnap.AllowLan != updated.AllowLan ||
                    prevSnap.TunStack != updated.TunStack ||
                    prevSnap.TunMtu != updated.TunMtu ||
                    prevSnap.StrictRoute != updated.StrictRoute ||
                    prevSnap.DnsMode != updated.DnsMode ||
                    prevSnap.RemoteDns != updated.RemoteDns ||
                    prevSnap.DirectDns != updated.DirectDns ||
                    prevSnap.RoutingPreset != updated.RoutingPreset ||
                    prevSnap.CustomDirectDomains != updated.CustomDirectDomains ||
                    prevSnap.CustomProxyDomains != updated.CustomProxyDomains ||
                    prevSnap.CustomBlockedDomains != updated.CustomBlockedDomains ||
                    prevSnap.EnableMux != updated.EnableMux ||
                    prevSnap.EnableTlsFragment != updated.EnableTlsFragment ||
                    prevSnap.Sniffing != updated.Sniffing;

                if (_engine.IsConnected && tunnelChanged && _engine.ActiveNode != null)
                {
                    var (ok, needsAdmin, err) = await _engine.StartAsync(_engine.ActiveNode, updated);
                    return new { state = _store.Data, runtime = _engine.BuildStatusDto(), ok, needsAdmin, error = err };
                }

                return new { state = _store.Data, runtime = _engine.BuildStatusDto(), ok = true };
            }

            case "getDiagnostics":
            {
                var (proxyOn, proxyServer) = WindowsSystemHelper.GetCurrentSystemProxy();
                return new
                {
                    logs = _engine.GetLogs(),
                    proxyEnabled = proxyOn,
                    proxyServer,
                    dataDir = AppPaths.DataDir,
                    singBoxPath = AppPaths.SingBoxExe,
                    isAdmin = WindowsSystemHelper.IsAdministrator(),
                    runtime = _engine.BuildStatusDto()
                };
            }

            case "clearLogs":
                _engine.ClearLogs();
                return new { cleared = true };

            case "forceResetProxy":
                WindowsSystemHelper.DisableSystemProxy();
                return new { reset = true };

            case "openDataFolder":
                Process.Start(new ProcessStartInfo
                {
                    FileName = AppPaths.DataDir,
                    UseShellExecute = true
                });
                return new { opened = true };

            case "resetApp":
                await _engine.StopAsync();
                WindowsSystemHelper.DisableSystemProxy();
                _store.ResetAll();
                return BuildFullSnapshot();

            default:
                throw new InvalidOperationException($"Unknown action: {action}");
        }
    }

    private async Task<object> ToggleConnectionAsync(bool forceConnect = false)
    {
        if (_engine.IsConnected && !forceConnect)
        {
            await _engine.StopAsync();
            return new { state = _store.Data, runtime = _engine.BuildStatusDto(), ok = true };
        }

        if (_store.Data.Nodes.Count == 0)
            throw new InvalidOperationException("No server configs yet. Switch to Configs (+) to import a VLESS link or subscription.");

        ProxyNode? node;
        if (_store.Data.Settings.SmartConnect && _store.Data.Nodes.Count > 1)
        {
            var withPing = _store.Data.Nodes.Where(n => n.LatencyMs is > 0).OrderBy(n => n.LatencyMs).FirstOrDefault();
            if (withPing == null)
            {
                await SubscriptionAndPingService.PingManyAsync(_store.Data.Nodes, _store.Data.Settings, null);
                withPing = _store.Data.Nodes.Where(n => n.LatencyMs is > 0).OrderBy(n => n.LatencyMs).FirstOrDefault();
            }
            node = withPing ?? GetSelectedOrFirstNode();
            if (node != null)
            {
                _notifiedOutageNodeId = null;
                _reconnectedOnceForOutage = false;
                _store.Data.Settings.SelectedNodeId = node.Id;
                _store.Save();
            }
        }
        else
        {
            node = GetSelectedOrFirstNode();
        }

        if (node == null)
            throw new InvalidOperationException("Please select a server config first.");

        var (ok, needsAdmin, error) = await _engine.StartAsync(node, _store.Data.Settings);
        if (ok)
        {
            // Initial reachability check is handled automatically by TunnelEngine's watchdog (~1.8s after connect)
            _store.Save();
        }

        return new { state = _store.Data, runtime = _engine.BuildStatusDto(), ok, needsAdmin, error };
    }

    private async Task<object> ImportRawContentAsync(string text, string targetGroupId)
    {
        var trimmed = text.Trim();

        // Check if single HTTP/HTTPS subscription URL
        if ((trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
            !trimmed.Contains('\n') &&
            Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            var (group, subNodes) = await SubscriptionAndPingService.FetchSubscriptionAsync(trimmed, null, _store.Data.Settings);
            _store.Data.Groups.Add(group);
            _store.Data.Nodes.AddRange(subNodes);
            if (string.IsNullOrWhiteSpace(_store.Data.Settings.SelectedNodeId) && subNodes.Count > 0)
                _store.Data.Settings.SelectedNodeId = subNodes[0].Id;
            _store.Save();
            return new { importedCount = subNodes.Count, isSubscription = true, groupName = group.Name, state = _store.Data };
        }

        var nodes = ShareLinkCodec.ParseMany(trimmed, targetGroupId, _store.Data.Settings.DefaultAllowInsecure);
        if (nodes.Count == 0)
            throw new InvalidOperationException("No valid VLESS/VMess/Trojan/SS/Hy2 configs found in input.");

        _store.Data.Nodes.InsertRange(0, nodes);
        _store.Data.Settings.SelectedNodeId ??= nodes[0].Id;
        SortNodesIfConfigured();
        _store.Save();
        return new { importedCount = nodes.Count, isSubscription = false, state = _store.Data };
    }

    private void SortNodesIfConfigured()
    {
        var sort = (_store.Data.Settings.SortBy ?? "ping").ToLowerInvariant();
        if (sort == "ping")
        {
            _store.Data.Nodes = _store.Data.Nodes
                .OrderBy(n => n.LatencyMs is > 0 ? n.LatencyMs.Value : int.MaxValue)
                .ThenBy(n => n.Remarks, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        else if (sort == "name")
        {
            _store.Data.Nodes = _store.Data.Nodes
                .OrderBy(n => n.Remarks, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private ProxyNode? GetSelectedOrFirstNode()
    {
        var selId = _store.Data.Settings.SelectedNodeId;
        if (!string.IsNullOrWhiteSpace(selId))
        {
            var match = _store.Data.Nodes.FirstOrDefault(n => n.Id == selId);
            if (match != null) return match;
        }
        return _store.Data.Nodes.FirstOrDefault();
    }

    private async Task RefreshAllSubscriptionsBackgroundAsync()
    {
        foreach (var group in _store.Data.Groups.Where(g => !string.IsNullOrWhiteSpace(g.Url)).ToList())
        {
            try
            {
                var (updated, nodes) = await SubscriptionAndPingService.FetchSubscriptionAsync(
                    group.Url, group.Name, _store.Data.Settings, group.Id);
                group.UploadBytes = updated.UploadBytes;
                group.DownloadBytes = updated.DownloadBytes;
                group.TotalBytes = updated.TotalBytes;
                group.ExpireUnix = updated.ExpireUnix;
                group.LastUpdatedUtc = updated.LastUpdatedUtc;
                _store.Data.Nodes.RemoveAll(n => n.GroupId == group.Id);
                _store.Data.Nodes.AddRange(nodes);
                _store.Save();
                PushWebEvent("stateChanged", BuildFullSnapshot());
            }
            catch
            {
                // Non-fatal startup refresh failure
            }
        }
    }

    private object BuildFullSnapshot()
    {
        var (proxyOn, proxyServer) = WindowsSystemHelper.GetCurrentSystemProxy();
        return new
        {
            state = _store.Data,
            runtime = _engine.BuildStatusDto(),
            proxyStatus = new { enabled = proxyOn, server = proxyServer }
        };
    }

    private void OnEngineStateChanged()
    {
        if (IsDisposed) return;

        var now = DateTime.UtcNow;
        var currentHealth = _engine.HealthState;
        // Deliver connect/disconnect and health-state transitions immediately without throttling
        bool isTransition = !_engine.IsConnected || _engine.IsConnecting || currentHealth != _lastPushedHealthState;
        if (!isTransition && (now - _lastPushUtc).TotalMilliseconds < 400)
            return;
        _lastPushUtc = now;
        _lastPushedHealthState = currentHealth;

        if (InvokeRequired)
        {
            BeginInvoke(UpdateTrayAndWeb);
        }
        else
        {
            UpdateTrayAndWeb();
        }
    }

    private void UpdateTrayAndWeb()
    {
        if (IsDisposed) return;

        var status = _engine.BuildStatusDto();
        bool unreachable = status.Connected && string.Equals(status.HealthState, "unreachable", StringComparison.OrdinalIgnoreCase);
        _trayStatusItem.Text = unreachable
            ? $"V2Ray Client • Server Unreachable ({status.ActiveNodeName})"
            : (status.Connected
                ? $"V2Ray Client • Connected ({status.ActiveNodeName})"
                : (status.Connecting ? "V2Ray Client • Connecting..." : "V2Ray Client • Disconnected"));
        _trayConnectItem.Text = status.Connected ? "Disconnect" : "Connect";
        _trayIcon.Text = unreachable
            ? TruncateTrayText($"V2Ray Client: Unreachable - {status.ActiveNodeName}")
            : (status.Connected
                ? TruncateTrayText($"V2Ray Client: Connected - {status.ActiveNodeName}")
                : "V2Ray Client: Disconnected");

        PushWebEvent("runtimeUpdated", status);
    }

    private void PushWebEvent(string eventName, object payload)
    {
        if (!_webReady || _webView.CoreWebView2 == null) return;
        try
        {
            var json = JsonSerializer.Serialize(new { type = "event", @event = eventName, data = payload }, WebJsonOpts);
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch { }
    }

    private void SendWebResponse(string id, bool ok, object? data, string? error)
    {
        if (!_webReady || _webView.CoreWebView2 == null || string.IsNullOrEmpty(id)) return;
        try
        {
            var json = JsonSerializer.Serialize(new { type = "response", id, ok, data, error }, WebJsonOpts);
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch { }
    }

    private void OnTunnelHealthRestored(ProxyNode node, int ms)
    {
        _notifiedOutageNodeId = null;
        _reconnectedOnceForOutage = false;
        _recentFailedNodes.Remove(node.Id);
        _store.Save();
        PushStateAndNotify("Connection Restored", $"Tunnel to {node.Remarks} is online ({ms} ms).", ToolTipIcon.Info);
    }

    private async Task HandleUnexpectedCoreExitAsync(ProxyNode crashedNode)
    {
        if (_allowExit || IsDisposed) return;
        if (!_store.Data.Settings.AutoFailover)
        {
            PushStateAndNotify("Tunnel Stopped", $"Proxy core stopped unexpectedly while connected to {crashedNode.Remarks}.", ToolTipIcon.Warning);
            return;
        }

        await Task.Delay(800);
        if (_allowExit || IsDisposed || _engine.IsConnected) return;

        var (ok, _, _) = await _engine.StartAsync(crashedNode, _store.Data.Settings);
        if (ok)
        {
            PushStateAndNotify("Tunnel Reconnected", $"Recovered from unexpected core stop on {crashedNode.Remarks}.", ToolTipIcon.Info);
        }
        else
        {
            await HandleTunnelUnreachableAsync(crashedNode, 2, manualRetry: false);
        }
    }

    private async Task<object> RetryOrFailoverNowAsync()
    {
        var active = _engine.ActiveNode ?? GetSelectedOrFirstNode();
        if (active == null)
            throw new InvalidOperationException("No server configured to retry.");

        if (_engine.IsConnected)
        {
            var probeMs = await SubscriptionAndPingService.ProbeTunnelHealthAsync(_store.Data.Settings);
            if (probeMs > 0)
            {
                active.LatencyMs = probeMs;
                _engine.UpdateActivePing(probeMs);
                _notifiedOutageNodeId = null;
                _reconnectedOnceForOutage = false;
                _store.Save();
                return new { recovered = true, latencyMs = probeMs, state = _store.Data, runtime = _engine.BuildStatusDto() };
            }
        }

        _reconnectedOnceForOutage = false;
        await HandleTunnelUnreachableAsync(active, 2, manualRetry: true);
        return new { recovered = false, state = _store.Data, runtime = _engine.BuildStatusDto() };
    }

    private async Task HandleTunnelUnreachableAsync(ProxyNode failedNode, int consecutiveFailures, bool manualRetry)
    {
        if (!await _failoverLock.WaitAsync(0))
            return;

        try
        {
            if (_allowExit || IsDisposed) return;
            if (!manualRetry && (!_engine.IsConnected || _engine.ActiveNode?.Id != failedNode.Id))
                return;

            var now = DateTime.UtcNow;
            _recentFailedNodes[failedNode.Id] = now;
            failedNode.LatencyMs = -1;
            _store.Save();

            if (!_store.Data.Settings.AutoFailover && !manualRetry)
            {
                _engine.SetHealthMessage("Server unreachable");
                if (_notifiedOutageNodeId != failedNode.Id)
                {
                    _notifiedOutageNodeId = failedNode.Id;
                    PushStateAndNotify("Server Unreachable", $"'{failedNode.Remarks}' is not responding through the tunnel.", ToolTipIcon.Warning);
                }
                else
                {
                    PushStateOnUiThread();
                }
                return;
            }

            // Expire cooldown entries older than 90 seconds
            foreach (var kv in _recentFailedNodes.Where(kv => (now - kv.Value).TotalSeconds > 90).ToList())
                _recentFailedNodes.Remove(kv.Key);

            var otherNodes = _store.Data.Nodes.Where(n => n.Id != failedNode.Id).ToList();
            if (otherNodes.Count > 0)
            {
                var freshCandidates = otherNodes.Where(n => !_recentFailedNodes.ContainsKey(n.Id)).ToList();
                var pool = freshCandidates.Count > 0 ? freshCandidates : otherNodes;

                await SubscriptionAndPingService.PingManyAsync(pool, _store.Data.Settings, connectedNodeId: null);
                var nextBest = pool
                    .Where(n => n.LatencyMs is > 0)
                    .OrderBy(n => _recentFailedNodes.ContainsKey(n.Id) ? 1 : 0)
                    .ThenBy(n => n.LatencyMs!.Value)
                    .FirstOrDefault();

                if (nextBest != null)
                {
                    _engine.AppendLog($"Failover: '{failedNode.Remarks}' unreachable -> switching to '{nextBest.Remarks}' ({nextBest.LatencyMs} ms).");
                    _store.Data.Settings.SelectedNodeId = nextBest.Id;
                    SortNodesIfConfigured();
                    _store.Save();

                    var (ok, _, _) = await _engine.StartAsync(nextBest, _store.Data.Settings);
                    if (ok)
                    {
                        _notifiedOutageNodeId = null;
                        _reconnectedOnceForOutage = false;
                        PushStateAndNotify(
                            "Switched to Backup Server",
                            $"'{failedNode.Remarks}' was unreachable — connected to '{nextBest.Remarks}' ({nextBest.LatencyMs} ms).",
                            ToolTipIcon.Warning);
                        return;
                    }
                }
            }

            // Either single server or all candidate servers are currently unreachable (e.g. network drop)
            if (!_reconnectedOnceForOutage || manualRetry)
            {
                _reconnectedOnceForOutage = true;
                _engine.AppendLog($"Reconnecting tunnel to '{failedNode.Remarks}' while waiting for reachability...");
                await _engine.StartAsync(failedNode, _store.Data.Settings, preserveUnreachableState: true);
            }

            var waitMsg = otherNodes.Count > 0
                ? "All servers unreachable — retrying every " + Math.Clamp(_store.Data.Settings.HealthCheckIntervalSec, 15, 60) + "s"
                : "Server unreachable — retrying every " + Math.Clamp(_store.Data.Settings.HealthCheckIntervalSec, 15, 60) + "s";
            _engine.SetHealthMessage(waitMsg);

            if (_notifiedOutageNodeId != failedNode.Id || manualRetry)
            {
                _notifiedOutageNodeId = failedNode.Id;
                var body = otherNodes.Count > 0
                    ? $"'{failedNode.Remarks}' and backup servers are unreachable. Will reconnect automatically."
                    : $"'{failedNode.Remarks}' is unreachable. Will reconnect automatically when back online.";
                PushStateAndNotify("Server Unreachable", body, ToolTipIcon.Warning);
            }
            else
            {
                PushStateOnUiThread();
            }
        }
        finally
        {
            _failoverLock.Release();
        }
    }

    private void PushStateOnUiThread()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(PushStateOnUiThread);
            return;
        }
        PushWebEvent("stateChanged", BuildFullSnapshot());
    }

    private void PushStateAndNotify(string title, string message, ToolTipIcon icon)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => PushStateAndNotify(title, message, icon));
            return;
        }

        UpdateTrayAndWeb();
        PushWebEvent("stateChanged", BuildFullSnapshot());
        PushWebEvent("notification", new { title, message, level = icon == ToolTipIcon.Info ? "info" : "warning" });

        try
        {
            _trayIcon.ShowBalloonTip(4000, title, message, icon);
        }
        catch { }
    }

    private async void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend && _store.Data.Settings.StopOnSleep && _engine.IsConnected)
        {
            await _engine.StopAsync();
        }
        else if (e.Mode == PowerModes.Resume && _engine.IsConnected && _engine.ActiveNode != null)
        {
            await Task.Delay(2500);
            if (_engine.IsConnected && _engine.ActiveNode != null)
            {
                var ms = await SubscriptionAndPingService.ProbeTunnelHealthAsync(_store.Data.Settings);
                if (ms <= 0)
                {
                    await HandleTunnelUnreachableAsync(_engine.ActiveNode, 2, manualRetry: false);
                }
                else
                {
                    _engine.UpdateActivePing(ms);
                }
            }
        }
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        WindowsSystemHelper.DisableSystemProxy();
        _engine.Dispose();
    }

    private void OnMainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_allowExit && e.CloseReason == CloseReason.UserClosing && _store.Data.Settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        WindowsSystemHelper.DisableSystemProxy();
        _engine.Dispose();
    }

    private async Task QuitApplicationAsync()
    {
        _allowExit = true;
        await _engine.StopAsync();
        WindowsSystemHelper.DisableSystemProxy();
        _trayIcon.Visible = false;
        Application.Exit();
    }

    private async Task OfferWebView2InstallAsync()
    {
        var answer = MessageBox.Show(
            "Microsoft Edge WebView2 Runtime is required to display the interface.\n\nWould you like to download and install it automatically now?",
            "V2Ray Client Setup",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (answer != DialogResult.Yes)
        {
            _allowExit = true;
            Close();
            return;
        }

        try
        {
            var installerPath = Path.Combine(Path.GetTempPath(), "MicrosoftEdgeWebView2Setup.exe");
            using (var http = new HttpClient())
            {
                var bytes = await http.GetByteArrayAsync("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
                await File.WriteAllBytesAsync(installerPath, bytes);
            }
            var p = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "/install",
                UseShellExecute = true
            });
            if (p != null) await p.WaitForExitAsync();
            Application.Restart();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not install WebView2 automatically:\n{ex.Message}", "V2Ray Client", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _allowExit = true;
            Close();
        }
    }

    private static string TruncateTrayText(string s) =>
        s.Length <= 60 ? s : s[..57] + "...";
}
