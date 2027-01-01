using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using AuraTV.Services;

namespace AuraTV;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\AuraTV_SingleInstance_Mutex_v1";
    private const string WakeEventName = "Local\\AuraTV_WakeInstance_Event_v1";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeCts;
    private MainWindow? _mainWindow;

    public static string[] StartupArgs { get; private set; } = Array.Empty<string>();

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupArgs = e.Args;
        InstallCrashHandlers();

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Grant foreground activation permission before waking the existing instance
            try { AllowSetForegroundWindow(-1); } catch { }
            try
            {
                using var existingWake = EventWaitHandle.OpenExisting(WakeEventName);
                existingWake.Set();
            }
            catch { }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown(0);
            return;
        }

        base.OnStartup(e);

        SessionEnding += (_, _) =>
        {
            _mainWindow?.PrepareForSystemShutdown();
            SleepService.SetKeepAwake(false);
        };

        _mainWindow = new MainWindow();
        MainWindow = _mainWindow;
        StartWakeListener(_mainWindow);
        _mainWindow.Show();
    }

    private void StartWakeListener(MainWindow mainWindow)
    {
        try
        {
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            _wakeCts = new CancellationTokenSource();
            var ct = _wakeCts.Token;

            Task.Run(() =>
            {
                try
                {
                    var handles = new WaitHandle[] { _wakeEvent, ct.WaitHandle };
                    while (!ct.IsCancellationRequested)
                    {
                        int idx = WaitHandle.WaitAny(handles);
                        if (idx == 0)
                        {
                            Dispatcher.BeginInvoke(() => mainWindow.WakeFromSecondInstance());
                        }
                        else
                        {
                            break;
                        }
                    }
                }
                catch (ObjectDisposedException) { }
                catch (OperationCanceledException) { }
            });
        }
        catch { }
    }

    private const long MaxCrashLogBytes = 512 * 1024;
    private static readonly object CrashLogLock = new();
    private readonly Queue<DateTime> _recentUiFaults = new();
    private readonly object _faultLock = new();

    private void InstallCrashHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash("DispatcherUnhandledException", args.Exception);

            // Circuit breaker: recover cleanly from isolated UI faults, but let crash storms exit safely
            bool allowRecovery;
            lock (_faultLock)
            {
                DateTime now = DateTime.UtcNow;
                while (_recentUiFaults.Count > 0 && (now - _recentUiFaults.Peek()).TotalSeconds > 10)
                    _recentUiFaults.Dequeue();
                _recentUiFaults.Enqueue(now);
                allowRecovery = _recentUiFaults.Count < 3;
            }

            if (allowRecovery && _mainWindow != null)
            {
                args.Handled = true;
                try { _mainWindow.RecoverFromUiFault(args.Exception); } catch { }
            }
            else
            {
                EmergencyReleaseSystemState();
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogCrash("AppDomainUnhandledException", args.ExceptionObject as Exception);
            EmergencyReleaseSystemState();
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogCrash("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
    }

    private void EmergencyReleaseSystemState()
    {
        try { SleepService.SetKeepAwake(false); } catch { }
        try { _mainWindow?.PrepareForSystemShutdown(); } catch { }
        try { AudioService.Shutdown(); } catch { }
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            lock (CrashLogLock)
            {
                Directory.CreateDirectory(SettingsStore.LogsFolder);
                string path = Path.Combine(SettingsStore.LogsFolder, "crash.log");
                if (File.Exists(path) && new FileInfo(path).Length >= MaxCrashLogBytes)
                {
                    string prev = Path.Combine(SettingsStore.LogsFolder, "crash.prev.log");
                    try { File.Move(path, prev, overwrite: true); } catch { }
                }
                string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}\r\n\r\n";
                File.AppendAllText(path, entry);
            }
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SleepService.SetKeepAwake(false);
        AudioService.Shutdown();

        try { _wakeCts?.Cancel(); } catch { }
        try { _wakeEvent?.Dispose(); } catch { }
        try { _wakeCts?.Dispose(); } catch { }

        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            try { _instanceMutex.Dispose(); } catch { }
            _instanceMutex = null;
        }

        base.OnExit(e);
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
}
