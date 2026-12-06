using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using V2RayClient.Models;

namespace V2RayClient.Services;

public sealed class TunnelEngine : IDisposable
{
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly ConcurrentQueue<string> _logs = new();
    private const int MaxLogLines = 400;

    private Process? _coreProcess;
    private CancellationTokenSource? _telemetryCts;
    private ProxyNode? _activeNode;
    private string _activeTunnelMode = "system_proxy";
    private volatile bool _stoppingIntentionally;

    public bool IsConnected => _coreProcess is { HasExited: false } && _activeNode != null;
    public bool IsConnecting { get; private set; }
    public ProxyNode? ActiveNode => _activeNode;
    public double CoreMemoryMb { get; private set; }
    public long UploadBytes { get; private set; }
    public long DownloadBytes { get; private set; }
    public long UploadSpeedBps { get; private set; }
    public long DownloadSpeedBps { get; private set; }
    public int? ActivePingMs { get; private set; }
    public string HealthState { get; private set; } = "idle"; // idle, checking, healthy, degraded, unreachable
    public int ConsecutiveFailures { get; private set; }
    public string HealthMessage { get; private set; } = "";
    public string CoreVersion { get; set; } = "1.14.7";
    public bool CoreReady { get; set; }
    public string LastError { get; private set; } = "";

    public event Action? StateChanged;
    public event Action<ProxyNode>? NodeGeoResolved;
    public event Action<ProxyNode, int>? TunnelHealthFailed;
    public event Action<ProxyNode, int>? TunnelHealthRestored;
    public event Action<ProxyNode>? UnexpectedCoreExit;

    private async Task ResolveCountryAsync(ProxyNode node, int mixedPort, CancellationToken ct)
    {
        try
        {
            // The tunnel needs a moment to come up, so retry a few times.
            for (int attempt = 0; attempt < 5 && !ct.IsCancellationRequested; attempt++)
            {
                await Task.Delay(attempt == 0 ? 900 : 1800, ct);
                if (!ReferenceEquals(_activeNode, node)) return;

                var code = await SubscriptionAndPingService.ResolveCountryCodeAsync(node.Address, mixedPort, ct);
                if (code == null) continue;
                if (!ReferenceEquals(_activeNode, node)) return;

                node.CountryFlag = ShareLinkCodec.FlagFromCountryCode(code);
                node.GeoVerified = true;
                AppendLog($"Server country detected: {code}");
                NodeGeoResolved?.Invoke(node);
                StateChanged?.Invoke();
                return;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Flag detection is best-effort
        }
    }

    public IReadOnlyList<string> GetLogs() => _logs.ToArray();

    public void ClearLogs()
    {
        while (_logs.TryDequeue(out _)) { }
    }

    public void AppendLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        _logs.Enqueue($"[{DateTime.Now:HH:mm:ss}] {line}");
        while (_logs.Count > MaxLogLines && _logs.TryDequeue(out _)) { }
    }

    public async Task<(bool Ok, bool NeedsAdmin, string Error)> StartAsync(
        ProxyNode node,
        AppSettings settings,
        bool preserveUnreachableState = false)
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            IsConnecting = !preserveUnreachableState;
            LastError = "";
            StateChanged?.Invoke();

            await StopInternalAsync();
            _stoppingIntentionally = false;

            if (string.Equals(settings.TunnelMode, "tun", StringComparison.OrdinalIgnoreCase) &&
                !WindowsSystemHelper.IsAdministrator())
            {
                IsConnecting = false;
                StateChanged?.Invoke();
                return (false, true, "TUN Mode requires Administrator privileges.");
            }

            var (ready, ver, extractErr) = AppPaths.EnsureEmbeddedCoreExtracted();
            CoreReady = ready;
            if (!string.IsNullOrWhiteSpace(ver)) CoreVersion = ver;
            if (!ready)
            {
                LastError = extractErr;
                IsConnecting = false;
                StateChanged?.Invoke();
                return (false, false, extractErr);
            }

            var configJson = SingBoxConfigBuilder.BuildConfigJson(node, settings);
            await File.WriteAllTextAsync(AppPaths.ActiveConfigFile, configJson);

            // Validate config before launching
            var checkPsi = new ProcessStartInfo
            {
                FileName = AppPaths.SingBoxExe,
                Arguments = $"check -c \"{AppPaths.ActiveConfigFile}\"",
                WorkingDirectory = AppPaths.BinDir,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            using (var checkProc = Process.Start(checkPsi))
            {
                if (checkProc != null)
                {
                    var stderr = await checkProc.StandardError.ReadToEndAsync();
                    await checkProc.WaitForExitAsync();
                    if (checkProc.ExitCode != 0)
                    {
                        var err = string.IsNullOrWhiteSpace(stderr) ? "Invalid proxy configuration." : stderr.Trim();
                        AppendLog("Config validation failed: " + err);
                        LastError = err;
                        IsConnecting = false;
                        StateChanged?.Invoke();
                        return (false, false, err);
                    }
                }
            }

            var runPsi = new ProcessStartInfo
            {
                FileName = AppPaths.SingBoxExe,
                Arguments = $"run -c \"{AppPaths.ActiveConfigFile}\"",
                WorkingDirectory = AppPaths.BinDir,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            var proc = new Process { StartInfo = runPsi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.Exited += (_, _) =>
            {
                if (_coreProcess == proc)
                {
                    var crashedNode = _activeNode;
                    var unexpected = !_stoppingIntentionally;
                    WindowsSystemHelper.DisableSystemProxy();
                    _activeNode = null;
                    UploadSpeedBps = 0;
                    DownloadSpeedBps = 0;
                    HealthState = unexpected ? "unreachable" : "idle";
                    HealthMessage = unexpected ? "Tunnel process stopped unexpectedly" : "";
                    AppendLog("sing-box core exited.");
                    StateChanged?.Invoke();
                    if (unexpected && crashedNode != null)
                    {
                        _ = Task.Run(() => UnexpectedCoreExit?.Invoke(crashedNode));
                    }
                }
            };

            if (!proc.Start())
            {
                LastError = "Failed to start sing-box process.";
                IsConnecting = false;
                StateChanged?.Invoke();
                return (false, false, LastError);
            }

            WindowsSystemHelper.AttachKillOnCloseJob(proc);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            await Task.Delay(450);
            if (proc.HasExited)
            {
                LastError = "Tunnel exited immediately. Check Diagnostics logs for details.";
                IsConnecting = false;
                StateChanged?.Invoke();
                return (false, false, LastError);
            }

            _coreProcess = proc;
            _activeNode = node;
            _activeTunnelMode = settings.TunnelMode;
            ActivePingMs = preserveUnreachableState ? -1 : null;
            HealthState = preserveUnreachableState ? "unreachable" : "checking";
            ConsecutiveFailures = preserveUnreachableState ? Math.Max(2, ConsecutiveFailures) : 0;
            HealthMessage = preserveUnreachableState ? "Server unreachable — retrying automatically" : "";
            UploadBytes = 0;
            DownloadBytes = 0;
            UploadSpeedBps = 0;
            DownloadSpeedBps = 0;

            if (string.Equals(settings.TunnelMode, "system_proxy", StringComparison.OrdinalIgnoreCase))
            {
                var bypassLan = !string.Equals(settings.RoutingPreset, "global", StringComparison.OrdinalIgnoreCase);
                WindowsSystemHelper.EnableSystemProxy(settings.MixedPort, bypassLan);
                AppendLog($"Windows System Proxy enabled on 127.0.0.1:{settings.MixedPort}");
            }
            else if (string.Equals(settings.TunnelMode, "tun", StringComparison.OrdinalIgnoreCase))
            {
                WindowsSystemHelper.DisableSystemProxy();
                AppendLog("TUN virtual network interface active.");
            }
            else
            {
                WindowsSystemHelper.DisableSystemProxy();
                AppendLog($"Local Mixed Proxy listening on 127.0.0.1:{settings.MixedPort}");
            }

            StartTelemetryLoop(node, settings);
            if (_telemetryCts != null)
            {
                var geoToken = _telemetryCts.Token;
                _ = Task.Run(() => ResolveCountryAsync(node, settings.MixedPort, geoToken), geoToken);
            }
            IsConnecting = false;
            StateChanged?.Invoke();
            return (true, false, "");
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AppendLog("Error starting tunnel: " + ex.Message);
            IsConnecting = false;
            StateChanged?.Invoke();
            return (false, false, ex.Message);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            await StopInternalAsync();
            StateChanged?.Invoke();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public void UpdateActivePing(int? ms)
    {
        ActivePingMs = ms;
        if (IsConnected && ms.HasValue)
        {
            if (ms.Value > 0)
            {
                ConsecutiveFailures = 0;
                HealthState = "healthy";
                HealthMessage = "";
            }
            else
            {
                ConsecutiveFailures = Math.Max(2, ConsecutiveFailures + 1);
                HealthState = "unreachable";
                HealthMessage = "Server unreachable";
            }
        }
        StateChanged?.Invoke();
    }

    public void SetHealthMessage(string message)
    {
        HealthMessage = message;
        StateChanged?.Invoke();
    }

    private async Task StopInternalAsync()
    {
        _stoppingIntentionally = true;
        try
        {
            _telemetryCts?.Cancel();
            _telemetryCts?.Dispose();
            _telemetryCts = null;
        }
        catch { }

        if (string.Equals(_activeTunnelMode, "system_proxy", StringComparison.OrdinalIgnoreCase))
        {
            WindowsSystemHelper.DisableSystemProxy();
        }

        var proc = _coreProcess;
        _coreProcess = null;
        _activeNode = null;
        UploadSpeedBps = 0;
        DownloadSpeedBps = 0;
        CoreMemoryMb = 0;
        ActivePingMs = null;
        HealthState = "idle";
        ConsecutiveFailures = 0;
        HealthMessage = "";

        if (proc != null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    using var cts = new CancellationTokenSource(2000);
                    await proc.WaitForExitAsync(cts.Token);
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
            AppendLog("Disconnected.");
        }
    }

    private void StartTelemetryLoop(ProxyNode node, AppSettings settings)
    {
        _telemetryCts = new CancellationTokenSource();
        var ct = _telemetryCts.Token;

        _ = Task.Run(() => StreamTrafficLoopAsync(settings.ClashApiPort, ct), ct);
        _ = Task.Run(() => StreamMemoryLoopAsync(settings.ClashApiPort, ct), ct);
        _ = Task.Run(() => RunHealthWatchdogLoopAsync(node, settings, ct), ct);
    }

    private async Task RunHealthWatchdogLoopAsync(ProxyNode node, AppSettings settings, CancellationToken ct)
    {
        bool firstCheck = true;
        while (!ct.IsCancellationRequested && IsConnected && ReferenceEquals(_activeNode, node))
        {
            try
            {
                int delayMs = firstCheck
                    ? 1800
                    : (HealthState == "degraded"
                        ? 5000
                        : Math.Clamp(settings.HealthCheckIntervalSec, 15, 60) * 1000);
                firstCheck = false;

                await Task.Delay(delayMs, ct);
                if (ct.IsCancellationRequested || !IsConnected || !ReferenceEquals(_activeNode, node))
                    break;

                var ms = await SubscriptionAndPingService.ProbeTunnelHealthAsync(settings, ct);
                if (ct.IsCancellationRequested || !IsConnected || !ReferenceEquals(_activeNode, node))
                    break;

                if (ms > 0)
                {
                    bool wasUnreachable = HealthState == "unreachable";
                    ConsecutiveFailures = 0;
                    HealthState = "healthy";
                    HealthMessage = "";
                    ActivePingMs = ms;
                    node.LatencyMs = ms;

                    if (!node.GeoVerified)
                    {
                        _ = Task.Run(() => ResolveCountryAsync(node, settings.MixedPort, ct), ct);
                    }

                    StateChanged?.Invoke();

                    if (wasUnreachable)
                    {
                        AppendLog($"Tunnel connectivity restored to '{node.Remarks}' ({ms} ms).");
                        _ = Task.Run(() => TunnelHealthRestored?.Invoke(node, ms));
                    }
                }
                else
                {
                    ConsecutiveFailures++;
                    AppendLog($"Health check #{ConsecutiveFailures} failed on '{node.Remarks}'.");

                    if (ConsecutiveFailures == 1 && HealthState != "unreachable")
                    {
                        HealthState = "degraded";
                        StateChanged?.Invoke();
                    }
                    else
                    {
                        node.LatencyMs = -1;
                        ActivePingMs = -1;
                        HealthState = "unreachable";
                        if (string.IsNullOrWhiteSpace(HealthMessage))
                            HealthMessage = "Server unreachable";
                        StateChanged?.Invoke();

                        var failuresSnap = ConsecutiveFailures;
                        _ = Task.Run(() => TunnelHealthFailed?.Invoke(node, failuresSnap));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(3000, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task StreamTrafficLoopAsync(int clashPort, CancellationToken ct)
    {
        var uri = new Uri($"ws://127.0.0.1:{clashPort}/traffic");
        var buffer = new byte[4096];

        while (!ct.IsCancellationRequested && IsConnected)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(uri, ct);
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(buffer, ct);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    var json = Encoding.UTF8.GetString(buffer, 0, res.Count);
                    using var doc = JsonDocument.Parse(json);
                    var up = doc.RootElement.TryGetProperty("up", out var u) ? u.GetInt64() : 0;
                    var down = doc.RootElement.TryGetProperty("down", out var d) ? d.GetInt64() : 0;
                    UploadSpeedBps = up;
                    DownloadSpeedBps = down;
                    UploadBytes += up;
                    DownloadBytes += down;
                    StateChanged?.Invoke();
                }
            }
            catch
            {
                await Task.Delay(1000, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task StreamMemoryLoopAsync(int clashPort, CancellationToken ct)
    {
        var uri = new Uri($"ws://127.0.0.1:{clashPort}/memory");
        var buffer = new byte[4096];

        while (!ct.IsCancellationRequested && IsConnected)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(uri, ct);
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(buffer, ct);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    var json = Encoding.UTF8.GetString(buffer, 0, res.Count);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("inuse", out var inuse))
                    {
                        CoreMemoryMb = Math.Round(inuse.GetInt64() / 1048576.0, 1);
                    }
                }
            }
            catch
            {
                if (_coreProcess is { HasExited: false })
                {
                    try
                    {
                        _coreProcess.Refresh();
                        CoreMemoryMb = Math.Round(_coreProcess.WorkingSet64 / 1048576.0, 1);
                    }
                    catch { }
                }
                await Task.Delay(1500, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    public RuntimeStatusDto BuildStatusDto()
    {
        double mem = CoreMemoryMb;
        if (mem <= 0.1)
        {
            try
            {
                using var self = Process.GetCurrentProcess();
                mem = Math.Round(self.WorkingSet64 / 1048576.0, 1);
            }
            catch { mem = 22.5; }
        }

        return new RuntimeStatusDto
        {
            Connected = IsConnected,
            Connecting = IsConnecting,
            ActiveNodeId = _activeNode?.Id,
            ActiveNodeName = _activeNode?.Remarks ?? "",
            ActiveAddress = _activeNode?.Address ?? "",
            CountryFlag = _activeNode?.CountryFlag ?? "",
            MemoryMb = mem,
            UploadBytes = UploadBytes,
            DownloadBytes = DownloadBytes,
            UploadSpeedBps = UploadSpeedBps,
            DownloadSpeedBps = DownloadSpeedBps,
            ActivePingMs = ActivePingMs,
            HealthState = HealthState,
            ConsecutiveFailures = ConsecutiveFailures,
            HealthMessage = HealthMessage,
            CoreVersion = CoreVersion,
            CoreReady = CoreReady,
            IsAdmin = WindowsSystemHelper.IsAdministrator(),
            LastError = LastError
        };
    }

    public void Dispose()
    {
        try
        {
            StopInternalAsync().GetAwaiter().GetResult();
        }
        catch { }
    }
}
