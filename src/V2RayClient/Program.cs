using V2RayClient.Services;

namespace V2RayClient;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\V2RayClient_Windows_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\V2RayClient_Windows_Activate_Event";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        using var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);

        if (!createdNew)
        {
            activateEvent.Set();
            return;
        }

        ApplicationConfiguration.Initialize();

        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
        {
            WindowsSystemHelper.DisableSystemProxy();
        };

        var store = new StateStore();
        store.Load();

        using var engine = new TunnelEngine();
        bool startMinimized = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        bool autoConnect = args.Any(a => string.Equals(a, "--autoconnect", StringComparison.OrdinalIgnoreCase));

        var mainForm = new MainForm(store, engine, startMinimized, autoConnect);

        // Background waiter to restore window if user launches V2RayClient.exe again
        using var cts = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                if (activateEvent.WaitOne(1000) && !cts.IsCancellationRequested)
                {
                    mainForm.RestoreFromTray();
                }
            }
        }, cts.Token);

        try
        {
            Application.Run(mainForm);
        }
        finally
        {
            cts.Cancel();
            WindowsSystemHelper.DisableSystemProxy();
        }
    }
}
