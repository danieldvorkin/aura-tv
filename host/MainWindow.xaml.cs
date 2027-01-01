using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AuraTV.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AuraTV;

public partial class MainWindow : Window
{
    private const int MaxWarmSessions = 2;
    private const int BackgroundSessionIdleEvictMinutes = 10;
    private const int TrayOrBlackoutEvictMinutes = 2;
    private const int HighSystemMemoryLoadThreshold = 88;
    private const double HighWebViewMemoryMbThreshold = 900.0;
    private const string YoutubeTvUserAgent = "Mozilla/5.0 (PS4; Leanback Shell) Cobalt/26.lts.0-qa; compatible;";
    private const string LeanBrowserArgs =
        "--autoplay-policy=no-user-gesture-required " +
        "--disable-extensions " +
        "--disable-component-extensions-with-background-pages " +
        "--disable-default-apps " +
        "--disable-sync " +
        "--disable-features=msWebOOUI,msPdfOOUI,msEdgeSidebarV2,msHubApps,msEdgeCollections,Translate";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> TwoLabelPublicSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "net.au", "org.au", "co.nz", "co.jp", "ne.jp", "com.br", "com.mx", "co.kr", "com.cn"
    };

    private sealed class StreamSession
    {
        public required string AppId { get; init; }
        public required string Name { get; set; }
        public required string AccentColor { get; set; }
        public required string LaunchUrl { get; set; }
        public required WebView2 Control { get; init; }
        public string PageTitle { get; set; } = "";
        public string CurrentUrl { get; set; } = "";
        public bool IsYouTubeTv { get; set; }
        public bool IsHtml5VideoFullscreen { get; set; }
        public bool IsFullViewportVideoPlaying { get; set; }
        public bool HasFullViewportVideo { get; set; }
        public bool HasActiveVideo { get; set; }
        public int VideoWidth { get; set; }
        public int VideoHeight { get; set; }
        public double? VideoSessionZoomOverride { get; set; }
        public string? QualityFlagScriptId { get; set; }
        public bool QualityPrefDirty { get; set; }
        public bool IsInitialized { get; set; }
        public bool IsDisposed { get; set; }
        public CancellationTokenSource? SuspendCts { get; set; }
        public DateTime LastActivatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastBackgroundedUtc { get; set; } = DateTime.UtcNow;
    }

    private readonly SettingsStore _settings = new();
    private readonly Dictionary<string, StreamSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AuthPopupWindow> _openPopups = new();
    private ConnectAccountWindow? _activeConnectWindow;
    private readonly GamepadService _gamepad = new();
    private readonly NetworkService _network = new();
    private readonly DispatcherTimer _streamSplashFailsafe;
    private readonly DispatcherTimer _streamLoadTimeoutTimer;
    private readonly DispatcherTimer _bootWatchdogTimer;
    private readonly DispatcherTimer _memoryGuardTimer;
    private readonly DispatcherTimer _edgeSummonTimer;
    private readonly DispatcherTimer _sleepTimerTick;
    private readonly Stopwatch _hotkeyClock = Stopwatch.StartNew();
    private readonly Queue<DateTime> _envRebuildTimestamps = new();

    private WebView2 _homeWebView;
    private CoreWebView2Environment? _webViewEnv;
    private OverlayWindow? _overlay;
    private TrayService? _tray;
    private HwndSource? _hwndSource;
    private List<MonitorDescriptor>? _cachedMonitors;
    private MonitorDescriptor? _cachedCurrentMonitor;
    private bool? _cachedStartupEnabled;
    private bool _hasUpperMonitor;
    private CancellationTokenSource? _homeSuspendCts;
    private int _bootWatchdogTicks;
    private bool _isRebuildingEnv;
    private int _memoryGuardBusy;
    private int _freeMemoryBusy;
    private volatile uint[] _cachedOwnedWebViewPids = Array.Empty<uint>();

    private string _defaultUserAgent = "";
    private string _webViewVersion = "";
    private string? _activeAppId;
    private bool _isFullscreen;
    private bool _forcedFullscreenForVideo;
    private bool _homeReady;
    private bool _isBlackout;
    private bool _isParkedInTray;
    private bool _startParkedInTray;
    private bool _needsTrayDisplayPlacement;
    private bool _isClosing;
    private string? _pendingTrayTargetDev;
    private string? _pendingTrayTargetPath;
    private string? _pendingTrayTargetFriendly;
    private long _lastEscPressMs;
    private long _launchSeq;
    private int _edgeDwellTicks;
    private int _lastEdgeCursorX = int.MinValue;
    private int _lastEdgeCursorY = int.MinValue;
    private bool _pointerSummonedBar;
    private DateTime? _sleepDeadlineUtc;
    private bool _sleepOneMinuteWarned;

    public MainWindow()
    {
        InitializeComponent();
        _homeWebView = HomeWebView;
        _homeWebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 8, 9, 14);

        // Parse --tray before initial Show() and park off-screen so silent tray startup puts ZERO opaque pixels on any display
        if (App.StartupArgs.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)))
        {
            _startParkedInTray = true;
            WindowStyle = WindowStyle.None;
            Left = -32000;
            Top = -32000;
            ShowActivated = false;
            ShowInTaskbar = false;
        }

        SourceInitialized += MainWindow_SourceInitialized;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        LocationChanged += (_, _) => SyncOverlayBounds();
        SizeChanged += (_, _) => SyncOverlayBounds();
        StateChanged += MainWindow_StateChanged;
        DpiChanged += (_, _) => SyncOverlayBounds();
        PreviewKeyDown += MainWindow_PreviewKeyDown;

        _gamepad.ActionTriggered += OnGamepadAction;
        _gamepad.ConnectionChanged += _ => Dispatcher.BeginInvoke(BroadcastSystemState);

        _network.StatusChanged += (net, flipped) => Dispatcher.BeginInvoke(() =>
        {
            _overlay?.UpdateNetworkStatus(net);
            if (flipped)
            {
                _overlay?.ShowToast(net.IsOnline
                    ? $"Back online ({(net.Type == "wifi" ? "Wi-Fi" : "Ethernet")})"
                    : "Network disconnected — streaming may pause");
            }
            SendToHome("networkState", net);
        });

        AudioService.AudioChanged += (st, isExternal, devicesChanged) => Dispatcher.BeginInvoke(() =>
        {
            if (devicesChanged && !_isParkedInTray && !_startParkedInTray && !_isClosing)
                AudioService.SyncAppOutputToProcesses(GetOwnedWebViewPids());
            if (isExternal)
                _overlay?.ShowVolumeHud(st.VolumePercent, st.Muted);
            // Only push into an open Control Center on external volume changes or topology updates (avoids mid-drag slider snapback)
            if (_overlay?.IsControlCenterOpen == true && (isExternal || devicesChanged))
                _overlay.UpdateControlCenterAudio(st, rebuildDeviceList: devicesChanged);
            BroadcastAudioState(st);
        });

        _streamSplashFailsafe = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _streamSplashFailsafe.Tick += (_, _) =>
        {
            _streamSplashFailsafe.Stop();
            StreamLoadingSplash.Visibility = Visibility.Collapsed;
        };

        // Fail-safe: if a streaming page stalls >18s without finishing navigation, surface controls so user is never trapped
        _streamLoadTimeoutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
        _streamLoadTimeoutTimer.Tick += (_, _) =>
        {
            _streamLoadTimeoutTimer.Stop();
            if (_isClosing || _isBlackout || _isParkedInTray) return;
            StreamLoadingSplash.Visibility = Visibility.Collapsed;
            if (GetActiveSession() is { } active)
            {
                _overlay?.RevealStreamBar(autoHide: false);
                _overlay?.ShowToast($"{active.Name} is taking a while — press Reload (↻) or Aura Home");
            }
        };

        // Fail-safe: detect a stalled Home boot splash, auto-recover ui-cache once, then expose native recovery buttons
        _bootWatchdogTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        _bootWatchdogTimer.Tick += BootWatchdogTimer_Tick;

        // Low-overhead 60s background idle session reaper & OS memory pressure guard
        _memoryGuardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _memoryGuardTimer.Tick += (_, _) => _ = RunMemoryGuardPassAsync();

        // Host-native 100ms cursor edge/corner summoner (DirectFlip-safe, works on stacked monitors, edge://, and cross-origin iframes!)
        _edgeSummonTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _edgeSummonTimer.Tick += EdgeSummonTimer_Tick;

        // Host-managed living-room sleep timer (runs reliably even while HomeWebView is suspended during a movie)
        _sleepTimerTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _sleepTimerTick.Tick += SleepTimerTick_Tick;
    }

    public void PrepareForSystemShutdown()
    {
        // Restore msedgewebview2.exe per-app route cleanly on Windows sign-out/shutdown (global audio was never touched!)
        AudioService.RestoreWebViewDefaultRouting(GetOwnedWebViewPids());
    }

    /// <summary>
    /// Fail-safe recovery hook called by App.DispatcherUnhandledException circuit breaker on transient UI faults.
    /// </summary>
    public void RecoverFromUiFault(Exception ex)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_isClosing) return;
            try
            {
                _streamSplashFailsafe.Stop();
                _streamLoadTimeoutTimer.Stop();
                StreamLoadingSplash.Visibility = Visibility.Collapsed;
                if (_homeReady) BootSplash.Visibility = Visibility.Collapsed;
                if (_isBlackout) ExitBlackout();
                _overlay?.CloseControlCenter(restoreFocus: false);
                if (IsVisible && !_isParkedInTray)
                {
                    DisplayService.EnsureWindowOnVisibleMonitor(this, _isFullscreen);
                    SyncOverlayBounds();
                }
                _overlay?.ShowToast("Aura TV recovered from an unexpected UI error");
                RestoreWebViewFocus();
            }
            catch { }
        });
    }

    public void WakeFromSecondInstance()
    {
        if (_isParkedInTray) RestoreFromTray();
        if (_isBlackout) ExitBlackout();
        // Restore iconic/minimized state FIRST before checking monitor overlap so a minimized HDMI TV window is never teleported to Primary!
        DisplayService.BringToFront(this);
        _cachedCurrentMonitor = DisplayService.EnsureWindowOnVisibleMonitor(this, _isFullscreen) ?? _cachedCurrentMonitor;
        RestoreWebViewFocus();
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(WndProcHook);

        // Initialize native Win32 System Tray icon
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            _tray = new TrayService(hwnd);
            _tray.OpenRequested += () => Dispatcher.BeginInvoke(WakeFromSecondInstance);
            _tray.CycleDisplayRequested += () => Dispatcher.BeginInvoke(() =>
            {
                if (_isParkedInTray) RestoreFromTray();
                CycleToNextDisplay();
            });
            _tray.BlackoutRequested += () => Dispatcher.BeginInvoke(() =>
            {
                if (_isParkedInTray) RestoreFromTray();
                EnterBlackout();
            });
            _tray.FreeMemoryRequested += () => Dispatcher.BeginInvoke(() => _ = FreeMemoryNowAsync(showToast: true));
            _tray.ExitRequested += () => Dispatcher.BeginInvoke(Close);
        }

        _isFullscreen = _settings.Current.LaunchFullscreen;
        string? targetDev = _settings.Current.TargetDisplayDeviceName;
        string? targetPath = _settings.Current.TargetDisplayDevicePath;
        string? targetFriendly = _settings.Current.TargetDisplayFriendlyName;

        for (int i = 0; i < App.StartupArgs.Length; i++)
        {
            if (string.Equals(App.StartupArgs[i], "--windowed", StringComparison.OrdinalIgnoreCase))
                _isFullscreen = false;
            else if (string.Equals(App.StartupArgs[i], "--fullscreen", StringComparison.OrdinalIgnoreCase))
                _isFullscreen = true;
            else if (string.Equals(App.StartupArgs[i], "--tray", StringComparison.OrdinalIgnoreCase))
                _startParkedInTray = true;
            else if (string.Equals(App.StartupArgs[i], "--display", StringComparison.OrdinalIgnoreCase) && i + 1 < App.StartupArgs.Length)
            {
                if (int.TryParse(App.StartupArgs[i + 1], out int monIdx))
                {
                    var mons = DisplayService.GetMonitors();
                    var match = mons.FirstOrDefault(m => m.Index == monIdx);
                    if (match != null)
                    {
                        targetDev = match.DeviceName;
                        targetPath = match.MonitorDevicePath;
                        targetFriendly = match.FriendlyName;
                    }
                }
            }
        }

        var allMonitors = DisplayService.GetMonitors();
        if (!_settings.Current.HasCompletedSetup && allMonitors.Count > 1 && string.IsNullOrWhiteSpace(targetDev))
            _isFullscreen = false;

        if (_startParkedInTray)
        {
            _needsTrayDisplayPlacement = true;
            _pendingTrayTargetDev = targetDev;
            _pendingTrayTargetPath = targetPath;
            _pendingTrayTargetFriendly = targetFriendly;
            _cachedCurrentMonitor = DisplayService.FindPreferredMonitor(allMonitors, targetPath, targetFriendly, targetDev) ?? allMonitors.FirstOrDefault();
            _hasUpperMonitor = DisplayService.HasMonitorAbove(_cachedCurrentMonitor, allMonitors);
        }
        else
        {
            _cachedCurrentMonitor = DisplayService.MoveWindowToDisplay(this, targetDev, _isFullscreen, targetPath, targetFriendly);
            _hasUpperMonitor = DisplayService.HasMonitorAbove(_cachedCurrentMonitor, allMonitors);
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            try
            {
                string ver = CoreWebView2Environment.GetAvailableBrowserVersionString();
                if (string.IsNullOrWhiteSpace(ver)) throw new InvalidOperationException("Runtime version unavailable.");
            }
            catch
            {
                var res = MessageBox.Show(
                    "Aura TV requires the Microsoft Edge WebView2 Runtime (Evergreen) for PlayReady & Widevine 4K streaming.\n\nWould you like to open Microsoft's official download page now?",
                    "Aura TV — WebView2 Runtime Required",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (res == MessageBoxResult.Yes)
                {
                    try { Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true }); } catch { }
                }
                Application.Current.Shutdown(1);
                return;
            }

            // Start UI extraction, WASAPI audio watcher, and WebView2 environment creation in PARALLEL for snappy cold startup!
            _bootWatchdogTicks = 0;
            _bootWatchdogTimer.Start();

            Task<string> uiFolderTask = Task.Run(() => WebAssetExtractor.ResolveUiFolder(App.StartupArgs));
            Task audioWatchTask = Task.Run(() => AudioService.StartWatching(_settings.Current.PreferredAudioDeviceId));

            _overlay = new OverlayWindow { Owner = this };
            _overlay.DpiChanged += (_, _) => SyncOverlayBounds();
            WireOverlayEvents(_overlay);

            await CreateWebViewEnvironmentAsync();
            if (_isClosing) return;
            string uiFolder = await uiFolderTask;
            if (_isClosing) return;
            await InitializeHomeWebViewAsync(uiFolder);
            if (_isClosing) return;
            try { await audioWatchTask; } catch { }
            if (_isClosing) return;

            if (!_startParkedInTray && !string.IsNullOrWhiteSpace(_settings.Current.PreferredAudioDeviceId))
            {
                ApplyAppOnlyAudioRouting();
            }
            UpdateSleepInhibitor();
            _memoryGuardTimer.Start();

            if (_settings.RecoveredFromBackup)
                _overlay?.ShowToast("Recovered your Aura TV settings from backup");

            if (_startParkedInTray)
            {
                ParkInTray();
            }
            else
            {
                // Trim one-time WPF/startup working set pages gently after first paint settles
                _ = Task.Delay(4500).ContinueWith(_ =>
                {
                    if (!_isClosing) MemoryService.TrimHostWorkingSet(aggressiveGc: false);
                });
            }
        }
        catch (Exception ex)
        {
            _bootWatchdogTimer.Stop();
            try
            {
                Directory.CreateDirectory(SettingsStore.LogsFolder);
                File.AppendAllText(Path.Combine(SettingsStore.LogsFolder, "crash.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] MainWindow_Loaded: {ex}\r\n\r\n");
            }
            catch { }
            BootStatusText.Text = $"Initialization error: {ex.Message}";
            BootRecoveryPanel.Visibility = Visibility.Visible;
            BootRetryBtn.Focus();
        }
    }

    private async Task CreateWebViewEnvironmentAsync()
    {
        Directory.CreateDirectory(SettingsStore.WebViewProfilePath);
        var envOptions = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = LeanBrowserArgs,
            EnableTrackingPrevention = false,
            AllowSingleSignOnUsingOSPrimaryAccount = false
        };

        _webViewEnv = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: SettingsStore.WebViewProfilePath,
            options: envOptions);

        _webViewVersion = _webViewEnv.BrowserVersionString;
        _webViewEnv.ProcessInfosChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!_isParkedInTray && !_startParkedInTray && !_isClosing)
                AudioService.SyncAppOutputToProcesses(GetOwnedWebViewPids());
        });
    }

    private IReadOnlyCollection<uint> GetOwnedWebViewPids()
    {
        // CoreWebView2Environment is STA-bound; background-thread crash handlers read the thread-safe PID snapshot!
        if (!Dispatcher.CheckAccess())
            return _cachedOwnedWebViewPids;

        var pids = new HashSet<uint>();
        try
        {
            if (_webViewEnv != null)
            {
                foreach (var info in _webViewEnv.GetProcessInfos())
                {
                    if (info.ProcessId > 0)
                        pids.Add((uint)info.ProcessId);
                }
            }
        }
        catch { }

        if (pids.Count > 0)
            _cachedOwnedWebViewPids = pids.ToArray();
        else if (_cachedOwnedWebViewPids.Length > 0)
            return _cachedOwnedWebViewPids;

        return pids;
    }

    private void ApplyAppOnlyAudioRouting()
    {
        if (_isClosing || _isParkedInTray) return;
        string? targetId = _settings.Current.PreferredAudioDeviceId;
        if (string.IsNullOrWhiteSpace(targetId)) return;
        AudioService.SetAppOutputDevice(targetId, GetOwnedWebViewPids());
    }

    private void HardenWebViewSettings(CoreWebView2 core, bool isHome)
    {
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;
        core.Settings.IsZoomControlEnabled = false; // Programmatic ZoomFactor still works!
        core.Settings.AreDefaultContextMenusEnabled = !isHome;
        core.Settings.AreBrowserAcceleratorKeysEnabled = !isHome;
        core.Settings.AreDefaultScriptDialogsEnabled = false;

        try { core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark; } catch { }

        core.DownloadStarting += (_, args) =>
        {
            args.Cancel = true;
            args.Handled = true;
            Dispatcher.BeginInvoke(() => _overlay?.ShowToast("Downloads are disabled in TV mode"));
        };

        core.ScriptDialogOpening += (_, args) =>
        {
            if (args.Kind == CoreWebView2ScriptDialogKind.Beforeunload)
                args.Accept();
            else if (args.Kind == CoreWebView2ScriptDialogKind.Alert && !string.IsNullOrWhiteSpace(args.Message))
                Dispatcher.BeginInvoke(() => _overlay?.ShowToast(args.Message));
        };
    }

    private async Task InitializeHomeWebViewAsync(string? preResolvedUiFolder = null)
    {
        if (_webViewEnv == null) return;

        await _homeWebView.EnsureCoreWebView2Async(_webViewEnv);
        var homeCore = _homeWebView.CoreWebView2;
        _defaultUserAgent = homeCore.Settings.UserAgent;

        HardenWebViewSettings(homeCore, isHome: true);

        homeCore.WebMessageReceived += HomeCore_WebMessageReceived;
        homeCore.NavigationCompleted += (_, args) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                if (args.IsSuccess)
                {
                    _homeReady = true;
                    _bootWatchdogTimer.Stop();
                    BootRecoveryPanel.Visibility = Visibility.Collapsed;
                    BootSplash.Visibility = Visibility.Collapsed;
                }
                else if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    Debug.WriteLine($"Home navigation failed: {args.WebErrorStatus}");
                    _bootWatchdogTimer.Stop();
                    BootStatusText.Text = $"Aura TV Home could not load ({args.WebErrorStatus}). Choose a recovery action:";
                    BootRecoveryPanel.Visibility = Visibility.Visible;
                    BootSplash.Visibility = Visibility.Visible;
                    BootRetryBtn.Focus();
                }
            });
        };
        homeCore.NewWindowRequested += OnNewWindowRequested;
        homeCore.ProcessFailed += (_, args) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    _overlay?.ShowToast("Aura TV Home recovered from a graphics reset");
                    try { _homeWebView.CoreWebView2?.Reload(); } catch { }
                }
                else if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    _ = RebuildWebViewEnvironmentAsync();
                }
            });
        };

        string uiFolder = !string.IsNullOrWhiteSpace(preResolvedUiFolder)
            ? preResolvedUiFolder
            : await Task.Run(() => WebAssetExtractor.ResolveUiFolder(App.StartupArgs));
        if (_isClosing) return;

        // Refresh PID cache on UI thread so emergency background crash handlers always have owned PIDs
        GetOwnedWebViewPids();

        homeCore.SetVirtualHostNameToFolderMapping(
            "app.auratv.local",
            uiFolder,
            CoreWebView2HostResourceAccessKind.Allow);

        homeCore.Navigate("https://app.auratv.local/index.html");
        if (!_startParkedInTray)
        {
            Activate();
            _homeWebView.Focus();
        }
    }

    private async void BootWatchdogTimer_Tick(object? sender, EventArgs e)
    {
        if (_homeReady || _isClosing)
        {
            _bootWatchdogTimer.Stop();
            return;
        }

        _bootWatchdogTicks++;
        if (_bootWatchdogTicks == 1)
        {
            // Pause watchdog while re-extracting so tick 2 cannot overlap during slow disk I/O
            _bootWatchdogTimer.Stop();
            BootStatusText.Text = "Home UI slow to respond — refreshing cached UI assets…";
            try
            {
                string freshFolder = await Task.Run(() => WebAssetExtractor.ResolveUiFolder(App.StartupArgs, forceReextract: true));
                if (!_homeReady && !_isClosing && _homeWebView.CoreWebView2 != null)
                {
                    _homeWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        "app.auratv.local", freshFolder, CoreWebView2HostResourceAccessKind.Allow);
                    _homeWebView.CoreWebView2.Navigate("https://app.auratv.local/index.html");
                }
            }
            catch { }
            if (!_homeReady && !_isClosing)
                _bootWatchdogTimer.Start();
        }
        else
        {
            // Second fail-safe stage: expose native WPF recovery buttons so user is NEVER stuck on BootSplash
            _bootWatchdogTimer.Stop();
            BootStatusText.Text = "Aura TV Home did not finish loading. Choose a recovery action:";
            BootRecoveryPanel.Visibility = Visibility.Visible;
            BootRetryBtn.Focus();
        }
    }

    private async void BootRetryBtn_Click(object sender, RoutedEventArgs e)
    {
        BootRecoveryPanel.Visibility = Visibility.Collapsed;
        BootStatusText.Text = "Retrying Aura TV Home…";
        _bootWatchdogTicks = 1;
        _bootWatchdogTimer.Start();
        if (_webViewEnv == null || _homeWebView.CoreWebView2 == null)
            await RebuildWebViewEnvironmentAsync(manualReset: true, forceReextractUi: false);
        else
            try { _homeWebView.CoreWebView2.Navigate("https://app.auratv.local/index.html"); } catch { }
    }

    private async void BootResetCacheBtn_Click(object sender, RoutedEventArgs e)
    {
        BootRecoveryPanel.Visibility = Visibility.Collapsed;
        BootStatusText.Text = "Rebuilding UI cache cleanly…";
        await RebuildWebViewEnvironmentAsync(manualReset: true, forceReextractUi: true);
    }

    private void BootExitBtn_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Fail-safe self-healing rebuild when WebView2's BrowserProcess crashes or exits unexpectedly.
    /// Circuit-breaker protected (max 2 automatic rebuilds per 60 seconds; manual reset bypasses circuit breaker).
    /// </summary>
    private async Task RebuildWebViewEnvironmentAsync(bool manualReset = false, bool forceReextractUi = false)
    {
        if (_isClosing || _isRebuildingEnv) return;

        if (manualReset)
        {
            _envRebuildTimestamps.Clear();
        }
        else
        {
            DateTime now = DateTime.UtcNow;
            while (_envRebuildTimestamps.Count > 0 && (now - _envRebuildTimestamps.Peek()).TotalSeconds > 60)
                _envRebuildTimestamps.Dequeue();
            if (_envRebuildTimestamps.Count >= 2)
            {
                _bootWatchdogTimer.Stop();
                BootStatusText.Text = "WebView2 engine crashed repeatedly. Try resetting UI cache or exiting.";
                BootRecoveryPanel.Visibility = Visibility.Visible;
                BootSplash.Visibility = Visibility.Visible;
                BootRetryBtn.Focus();
                return;
            }
            _envRebuildTimestamps.Enqueue(now);
        }

        _isRebuildingEnv = true;
        try
        {
            _homeReady = false;
            _bootWatchdogTimer.Stop();
            CancelHomeSuspend();
            ClearEvictedActiveStreamState();

            foreach (var id in _sessions.Keys.ToList())
                DisposeSessionInternal(id);
            CloseAllPopups();
            if (_activeConnectWindow is { IsClosingOrClosed: false })
            {
                try { _activeConnectWindow.Close(); } catch { }
                _activeConnectWindow = null;
            }

            BootStatusText.Text = forceReextractUi ? "Rebuilding UI cache cleanly…" : "Recovering 4K Streaming Engine…";
            BootRecoveryPanel.Visibility = Visibility.Collapsed;
            BootSplash.Visibility = Visibility.Visible;

            // Dispose the dead WebView2 control FIRST so no file locks block ForceResetUiCache!
            int idx = RootHostGrid.Children.IndexOf(_homeWebView);
            try
            {
                RootHostGrid.Children.Remove(_homeWebView);
                _homeWebView.Dispose();
            }
            catch { }

            if (forceReextractUi)
                await Task.Run(WebAssetExtractor.ForceResetUiCache);
            if (_isClosing) return;

            var freshHome = new WebView2
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 8, 9, 14),
                Visibility = Visibility.Visible
            };
            if (idx >= 0 && idx <= RootHostGrid.Children.Count)
                RootHostGrid.Children.Insert(idx, freshHome);
            else
                RootHostGrid.Children.Insert(0, freshHome);
            _homeWebView = freshHome;

            _webViewEnv = null;
            _bootWatchdogTicks = 1;
            _bootWatchdogTimer.Start();

            await CreateWebViewEnvironmentAsync();
            if (_isClosing) return;
            string uiFolder = await Task.Run(() => WebAssetExtractor.ResolveUiFolder(App.StartupArgs, forceReextract: forceReextractUi));
            if (_isClosing) return;
            await InitializeHomeWebViewAsync(uiFolder);
            if (_isClosing) return;

            if (!_isParkedInTray && !string.IsNullOrWhiteSpace(_settings.Current.PreferredAudioDeviceId))
                ApplyAppOnlyAudioRouting();

            UpdateSleepInhibitor();
            if (!_memoryGuardTimer.IsEnabled) _memoryGuardTimer.Start();

            _overlay?.ShowToast(forceReextractUi
                ? "Aura TV UI cache rebuilt cleanly"
                : "Aura TV recovered from a WebView2 engine reset");
        }
        catch (Exception ex)
        {
            _bootWatchdogTimer.Stop();
            BootStatusText.Text = $"Recovery failed: {ex.Message}";
            BootRecoveryPanel.Visibility = Visibility.Visible;
            BootSplash.Visibility = Visibility.Visible;
            BootRetryBtn.Focus();
        }
        finally
        {
            _isRebuildingEnv = false;
        }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        UpdateSleepInhibitor();
        SyncOverlayBounds();
        UpdateEdgeSummonTimerState();
    }

    private void UpdateSleepInhibitor()
    {
        bool keepAwake = _settings.Current.KeepAwake && WindowState != WindowState.Minimized && !_isBlackout && !_isParkedInTray && IsVisible;
        SleepService.SetKeepAwake(keepAwake);
    }

    private void UpdateEdgeSummonTimerState()
    {
        bool shouldRun = !string.IsNullOrEmpty(_activeAppId) &&
                         IsVisible &&
                         WindowState != WindowState.Minimized &&
                         !_isBlackout &&
                         !_isParkedInTray &&
                         _openPopups.Count == 0;

        if (shouldRun && !_edgeSummonTimer.IsEnabled)
        {
            _edgeDwellTicks = 0;
            _edgeSummonTimer.Start();
        }
        else if (!shouldRun && _edgeSummonTimer.IsEnabled)
        {
            _edgeSummonTimer.Stop();
            _edgeDwellTicks = 0;
        }
    }

    /// <summary>
    /// Host-native cursor detector: works over edge://, cross-origin iframes, windowed mode, and stacked monitors
    /// while keeping OverlayWindow completely hidden during 4K HDR playback for DWM DirectFlip / MPO!
    /// </summary>
    private void EdgeSummonTimer_Tick(object? sender, EventArgs e)
    {
        if (_overlay == null || _overlay.IsControlCenterOpen || _isBlackout || _openPopups.Count > 0)
        {
            _edgeDwellTicks = 0;
            return;
        }

        if (!DisplayService.TryGetCursorPosition(out int cx, out int cy)) return;
        if (!DisplayService.TryGetClientScreenRect(this, out int left, out int top, out int width, out int height)) return;

        bool moved = _lastEdgeCursorX != int.MinValue && (Math.Abs(cx - _lastEdgeCursorX) >= 2 || Math.Abs(cy - _lastEdgeCursorY) >= 2);
        int prevRelY = _lastEdgeCursorY - top;
        _lastEdgeCursorX = cx;
        _lastEdgeCursorY = cy;

        if (!_overlay.IsStreamBarVisible)
            _pointerSummonedBar = false;

        bool insideWindow = cx >= left && cx <= left + width && cy >= top && cy <= top + height;
        if (!insideWindow)
        {
            _edgeDwellTicks = 0;
            return;
        }

        int relX = cx - left;
        int relY = cy - top;
        double dpi = _cachedCurrentMonitor?.DpiScale ?? 1.0;

        // Generous full-width top edge + top-left & top-right corners (works effortlessly even with stacked dual monitors!)
        int topBandH = (int)Math.Round((_hasUpperMonitor || !_isFullscreen ? 52 : 34) * dpi);
        int cornerSize = (int)Math.Round(72 * dpi);
        int dismissY = (int)Math.Round(136 * dpi);

        bool inTopEdge = relY <= topBandH;
        bool inTopCorner = relY <= cornerSize && (relX <= cornerSize || relX >= width - cornerSize);

        // Never teleport the clickable compact escape pill out from under the pointer when aiming at its buttons!
        bool overEscapePillZone = _overlay.IsEscapePillVisible &&
            (_overlay.IsPointerOnEscapePill ||
             (Math.Abs(relX - width / 2) <= (int)Math.Round(195 * dpi) && relY <= (int)Math.Round(56 * dpi)));

        if (overEscapePillZone)
        {
            _edgeDwellTicks = 0;
            return;
        }

        if (inTopEdge || inTopCorner)
        {
            _edgeDwellTicks++;
            if (_edgeDwellTicks >= 1 && !_overlay.IsStreamBarVisible) // Instant ~100ms reveal
            {
                _pointerSummonedBar = true;
                _overlay.RevealStreamBar(autoHide: true);
            }
        }
        else
        {
            _edgeDwellTicks = 0;
            // Only fast-hide when the pointer was actively moved downward out of the top bar region AND bar is auto-hide
            // (never kills programmatic launch intros, Esc/Gamepad B peeks, or persistent error bars!)
            if (_pointerSummonedBar &&
                _overlay.IsStreamBarVisible &&
                _overlay.IsStreamBarAutoHide &&
                !_overlay.IsPointerOnBar &&
                moved &&
                relY > dismissY &&
                prevRelY <= dismissY + (int)Math.Round(40 * dpi))
            {
                _pointerSummonedBar = false;
                _overlay.HideStreamBarImmediately();
            }
        }
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_WINDOWPOSCHANGED = 0x0047;
        const int WM_DISPLAYCHANGE = 0x007E;
        const int WM_APPCOMMAND = 0x0319;
        const int APPCOMMAND_BROWSER_BACKWARD = 1;
        const int APPCOMMAND_BROWSER_HOME = 7;

        if (_tray != null && _tray.HandleWndProc(msg, wParam, lParam))
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_WINDOWPOSCHANGED)
        {
            SyncOverlayBounds();
        }
        else if (msg == WM_DISPLAYCHANGE)
        {
            Dispatcher.BeginInvoke(() =>
            {
                HandleDisplayTopologyChanged();
                SyncOverlayBounds();
                BroadcastSystemState();
            });
        }
        else if (msg == WM_APPCOMMAND)
        {
            // Hardware volume/mute AND media play/pause APPCOMMANDs are intentionally left to Windows OS + WebView2's
            // native SMTC (HardwareMediaKeyHandling) so keys never double-step volume or play-then-immediately-re-pause!
            int cmd = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
            if (cmd == APPCOMMAND_BROWSER_HOME)
            {
                handled = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!string.IsNullOrEmpty(_activeAppId)) ReturnToHome();
                    else SendToHome("goHome", new { });
                });
                return new IntPtr(1);
            }
            if (cmd == APPCOMMAND_BROWSER_BACKWARD && !string.IsNullOrEmpty(_activeAppId))
            {
                handled = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (GetActiveSession() is { IsInitialized: true } s && s.Control.CoreWebView2?.CanGoBack == true)
                        s.Control.CoreWebView2.GoBack();
                    else
                        _overlay?.RevealStreamBar(autoHide: true);
                });
                return new IntPtr(1);
            }
        }
        return IntPtr.Zero;
    }

    private List<MonitorDescriptor> GetMonitorsCached(bool forceRefresh = false)
    {
        if (forceRefresh || _cachedMonitors == null || _cachedMonitors.Count == 0)
            _cachedMonitors = DisplayService.GetMonitors();
        return _cachedMonitors;
    }

    private void HandleDisplayTopologyChanged()
    {
        var monitors = GetMonitorsCached(forceRefresh: true);
        if (monitors.Count == 0) return;

        var preferred = DisplayService.FindPreferredMonitor(
            monitors,
            _settings.Current.TargetDisplayDevicePath,
            _settings.Current.TargetDisplayFriendlyName,
            _settings.Current.TargetDisplayDeviceName);

        if (preferred != null)
        {
            var current = DisplayService.GetCurrentWindowMonitor(this);
            if (current == null || !string.Equals(current.DeviceName, preferred.DeviceName, StringComparison.OrdinalIgnoreCase))
            {
                _cachedCurrentMonitor = DisplayService.MoveWindowToDisplay(this, preferred.DeviceName, _isFullscreen, preferred.MonitorDevicePath, preferred.FriendlyName);
                _hasUpperMonitor = DisplayService.HasMonitorAbove(_cachedCurrentMonitor, monitors);
                _overlay?.ShowToast($"Reconnected to {preferred.FriendlyName}");

                // Re-apply app-only HDMI TV audio 1.5s later once Windows HD Audio enumerates the reconnected TV
                if (!string.IsNullOrWhiteSpace(_settings.Current.PreferredAudioDeviceId))
                {
                    _ = Task.Delay(1500).ContinueWith(_ => Dispatcher.BeginInvoke(ApplyAppOnlyAudioRouting));
                }
                return;
            }
        }

        // Fail-safe off-screen rescue if active monitor was disconnected while windowed
        var active = !_isParkedInTray
            ? DisplayService.EnsureWindowOnVisibleMonitor(this, _isFullscreen)
            : DisplayService.GetCurrentWindowMonitor(this);
        _cachedCurrentMonitor = active;
        _hasUpperMonitor = DisplayService.HasMonitorAbove(active, monitors);
        if (active != null && _isFullscreen && !_isParkedInTray)
            DisplayService.MoveWindowToDisplay(this, active.DeviceName, true);
    }

    private void WireOverlayEvents(OverlayWindow overlay)
    {
        overlay.GlobalKeyForwarded += HandleGlobalKey;
        overlay.RestoreFocusRequested += RestoreWebViewFocus;
        overlay.ReturnHomeRequested += ReturnToHome;
        overlay.NavigateBackRequested += () =>
        {
            if (GetActiveSession() is { IsInitialized: true } s && s.Control.CoreWebView2?.CanGoBack == true)
                s.Control.CoreWebView2.GoBack();
        };
        overlay.ReloadRequested += () =>
        {
            if (GetActiveSession() is { IsInitialized: true } s)
                s.Control.CoreWebView2?.Reload();
        };
        overlay.BookmarkUpNextRequested += BookmarkCurrentStream;
        overlay.CloseCurrentStreamRequested += () =>
        {
            if (!string.IsNullOrEmpty(_activeAppId)) CloseSession(_activeAppId);
        };
        overlay.OpenAppSwitcherRequested += () =>
        {
            ReturnToHome();
            SendToHome("openAppSwitcher", new { });
        };
        overlay.CycleDisplayRequested += CycleToNextDisplay;
        overlay.ToggleFullscreenRequested += ToggleFullscreen;
        overlay.OpenControlCenterRequested += ToggleControlCenter;
        overlay.BlackoutRequested += EnterBlackout;
        overlay.WakeFromBlackoutRequested += ExitBlackout;
        overlay.ParkInTrayRequested += ParkInTray;
        overlay.ExitAppRequested += () => Close();
        overlay.SelectDisplayRequested += dev => MoveToDisplay(dev, _isFullscreen);
        overlay.SelectAudioDeviceRequested += devId => SelectAudioOutputDevice(devId, rememberPreferred: true);
        overlay.OpenWindowsSoundRequested += AudioService.OpenWindowsSoundSettings;
        overlay.SwitchSessionRequested += ActivateExistingSession;
        overlay.CloseSessionRequested += CloseSession;
        overlay.ZoomDeltaRequested += delta => AdjustActiveStreamZoom(delta, reset: false);
        overlay.ZoomResetRequested += () => AdjustActiveStreamZoom(0, reset: true);
        overlay.MaximizeQualityRequested += () => _ = MaximizeActiveStreamQualityAsync();
        overlay.SleepTimerMinutesRequested += SetSleepTimerMinutes;
        overlay.VolumeChangedRequested += pct =>
        {
            var st = AudioService.SetVolume(pct);
            BroadcastAudioState(st);
        };
        overlay.ToggleMuteRequested += () =>
        {
            var current = AudioService.GetState(includeDevices: false);
            var next = AudioService.SetMuted(!current.Muted);
            _overlay?.ShowVolumeHud(next.VolumePercent, next.Muted);
            BroadcastAudioState(next);
        };
    }

    private void SyncOverlayBounds()
    {
        if (_overlay == null || !IsLoaded) return;
        if (WindowState == WindowState.Minimized || !IsVisible)
        {
            if (_overlay.IsVisible) _overlay.Hide();
            return;
        }
        _overlay.UpdateOverlayWindowVisibility();
        if (_overlay.IsVisible)
            DisplayService.SyncOverlayPhysicalBounds(this, _overlay);
    }

    private void RestoreWebViewFocus()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_isClosing || _isBlackout || _isParkedInTray || !IsVisible) return;
            if (_overlay?.IsControlCenterOpen == true) return;
            if (_activeConnectWindow is { IsClosingOrClosed: false })
            {
                _activeConnectWindow.Activate();
                return;
            }
            if (_openPopups.Any(p => !p.IsClosingOrClosed))
            {
                var topPopup = _openPopups.LastOrDefault(p => !p.IsClosingOrClosed);
                topPopup?.Activate();
                return;
            }

            Activate();
            UIElement target = GetActiveSession() is { IsDisposed: false } s ? s.Control : _homeWebView;
            // Clear stale WPF logical focus first so WPF invokes WebView2.OnGotKeyboardFocus -> MoveFocus(Programmatic)
            // without short-circuiting or simulating Tab onto the page's first header link!
            if (ReferenceEquals(Keyboard.FocusedElement, target))
                Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, target);
            Keyboard.Focus(target);
            target.Focus();
        });
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e) => HandleGlobalKey(e);

    private void HandleGlobalKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;

        if (_isBlackout)
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(ExitBlackout);
            return;
        }

        // Block unwanted desktop browser shortcuts (Print, Save, Open, View Source, Downloads, Find, New/Close Tab, Caret Browsing)
        if (mods == ModifierKeys.Control && key is Key.P or Key.S or Key.O or Key.U or Key.J or Key.F or Key.G or Key.W or Key.N or Key.T)
        {
            e.Handled = true;
            return;
        }
        if (key is Key.F7 or Key.F3)
        {
            e.Handled = true;
            return;
        }

        // Per-service web zoom shortcuts while streaming (Ctrl + / Ctrl - / Ctrl 0)
        if (mods == ModifierKeys.Control && !string.IsNullOrEmpty(_activeAppId))
        {
            if (key is Key.OemPlus or Key.Add)
            {
                e.Handled = true;
                if (!e.IsRepeat) Dispatcher.BeginInvoke(() => AdjustActiveStreamZoom(+0.10, reset: false));
                return;
            }
            if (key is Key.OemMinus or Key.Subtract)
            {
                e.Handled = true;
                if (!e.IsRepeat) Dispatcher.BeginInvoke(() => AdjustActiveStreamZoom(-0.10, reset: false));
                return;
            }
            if (key is Key.D0 or Key.NumPad0)
            {
                e.Handled = true;
                if (!e.IsRepeat) Dispatcher.BeginInvoke(() => AdjustActiveStreamZoom(0, reset: true));
                return;
            }
        }

        if (key == Key.F11 || (key == Key.Enter && mods == ModifierKeys.Alt))
        {
            e.Handled = true;
            if (!e.IsRepeat) Dispatcher.BeginInvoke(ToggleFullscreen);
            return;
        }

        if ((key == Key.Home && mods == ModifierKeys.Alt) ||
            (key == Key.H && mods == (ModifierKeys.Control | ModifierKeys.Shift)) ||
            key == Key.BrowserHome)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!string.IsNullOrEmpty(_activeAppId)) ReturnToHome();
                    else SendToHome("goHome", new { });
                });
            }
            return;
        }

        if (key == Key.C && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            if (!e.IsRepeat) Dispatcher.BeginInvoke(ToggleControlCenter);
            return;
        }

        if (key == Key.M && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            if (!e.IsRepeat) Dispatcher.BeginInvoke(CycleToNextDisplay);
            return;
        }

        if (key == Key.T && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            if (!e.IsRepeat) Dispatcher.BeginInvoke(ParkInTray);
            return;
        }

        if (key == Key.Tab && mods == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!string.IsNullOrEmpty(_activeAppId)) ReturnToHome();
                    SendToHome("openAppSwitcher", new { });
                });
            }
            return;
        }

        if (key == Key.Escape && !e.IsRepeat && !string.IsNullOrEmpty(_activeAppId))
        {
            if (_overlay?.IsControlCenterOpen == true)
            {
                e.Handled = true;
                Dispatcher.BeginInvoke(() => _overlay.CloseControlCenter());
                return;
            }

            var activeSession = GetActiveSession();
            bool inHtml5VideoFs = activeSession?.IsHtml5VideoFullscreen == true;
            if (!inHtml5VideoFs)
            {
                long now = _hotkeyClock.ElapsedMilliseconds;
                if (now - _lastEscPressMs <= 480)
                {
                    _lastEscPressMs = 0;
                    e.Handled = true;
                    Dispatcher.BeginInvoke(ReturnToHome);
                }
                else
                {
                    _lastEscPressMs = now;
                    Dispatcher.BeginInvoke(() => _overlay?.RevealStreamBar(autoHide: true));
                }
            }
        }
        // Hardware VK_VOLUME_UP/DOWN/MUTE are intentionally NOT double-handled here; Windows applies the single
        // hardware step and AudioService's real-time IAudioEndpointVolumeCallback displays our VolumeHud cleanly!
    }

    private void OnGamepadAction(GamepadAction action)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_openPopups.Any(p => !p.IsClosingOrClosed && p.IsActive)) return;
            if (_activeConnectWindow is { IsClosingOrClosed: false }) return;

            if (_isBlackout)
            {
                ExitBlackout();
                return;
            }

            if (action == GamepadAction.VolumeUp)
            {
                var st = AudioService.StepVolume(+5);
                _overlay?.ShowVolumeHud(st.VolumePercent, st.Muted);
                BroadcastAudioState(st);
                return;
            }
            if (action == GamepadAction.VolumeDown)
            {
                var st = AudioService.StepVolume(-5);
                _overlay?.ShowVolumeHud(st.VolumePercent, st.Muted);
                BroadcastAudioState(st);
                return;
            }
            if (action == GamepadAction.Home)
            {
                if (!string.IsNullOrEmpty(_activeAppId)) ReturnToHome();
                else SendToHome("goHome", new { });
                return;
            }
            if (action == GamepadAction.AppSwitcher)
            {
                if (!string.IsNullOrEmpty(_activeAppId)) ReturnToHome();
                SendToHome("openAppSwitcher", new { });
                return;
            }
            if (action == GamepadAction.ControlCenter)
            {
                ToggleControlCenter();
                return;
            }

            if (_overlay?.IsControlCenterOpen == true)
            {
                _overlay.HandleControlCenterGamepad(action);
                return;
            }

            bool streaming = !string.IsNullOrEmpty(_activeAppId);
            if (streaming)
            {
                if (action == GamepadAction.PlayPause)
                {
                    _ = ToggleActiveStreamPlayPauseAsync();
                }
                else if (action == GamepadAction.Back)
                {
                    _ = DispatchCdpKeyToActiveStreamAsync("Escape", "Escape", 27);
                    _overlay?.RevealStreamBar(autoHide: true);
                }
                else
                {
                    var keySpec = action switch
                    {
                        GamepadAction.Up => ("ArrowUp", "ArrowUp", 38),
                        GamepadAction.Down => ("ArrowDown", "ArrowDown", 40),
                        GamepadAction.Left => ("ArrowLeft", "ArrowLeft", 37),
                        GamepadAction.Right => ("ArrowRight", "ArrowRight", 39),
                        GamepadAction.Select => ("Enter", "Enter", 13),
                        _ => ((string?)null, (string?)null, 0)
                    };
                    if (keySpec.Item1 != null)
                        _ = DispatchCdpKeyToActiveStreamAsync(keySpec.Item1, keySpec.Item2!, keySpec.Item3);
                }
            }
            else
            {
                SendToHome("gamepad", new { action = action.ToString() });
            }
        });
    }

    private async Task ToggleActiveStreamPlayPauseAsync()
    {
        var s = GetActiveSession();
        if (s is not { IsInitialized: true, IsDisposed: false } || s.Control.CoreWebView2 == null) return;
        try
        {
            string raw = await s.Control.CoreWebView2.ExecuteScriptAsync(
                "window.__auraTogglePlayPause ? window.__auraTogglePlayPause() : 'fallback-cdp';");
            if (raw.Contains("fallback-cdp", StringComparison.OrdinalIgnoreCase))
            {
                // Cross-origin iframe player (or custom player without top-frame <video>): dispatch trusted CDP Space
                await DispatchCdpKeyToActiveStreamAsync(" ", "Space", 32);
            }
        }
        catch { }
    }

    private async Task DispatchCdpKeyToActiveStreamAsync(string key, string code, int vkCode)
    {
        try
        {
            var s = GetActiveSession();
            if (s is not { IsInitialized: true, IsDisposed: false } || s.Control.CoreWebView2 == null) return;

            bool sendText = key is "Enter" or " ";
            string? textPayload = key == "Enter" ? "\r" : key == " " ? " " : null;

            string downJson = sendText
                ? JsonSerializer.Serialize(new
                {
                    type = "keyDown",
                    key,
                    code,
                    text = textPayload,
                    unmodifiedText = textPayload,
                    windowsVirtualKeyCode = vkCode,
                    nativeVirtualKeyCode = vkCode
                })
                : JsonSerializer.Serialize(new
                {
                    type = "rawKeyDown",
                    key,
                    code,
                    windowsVirtualKeyCode = vkCode,
                    nativeVirtualKeyCode = vkCode
                });

            var upJson = JsonSerializer.Serialize(new
            {
                type = "keyUp",
                key,
                code,
                windowsVirtualKeyCode = vkCode,
                nativeVirtualKeyCode = vkCode
            });

            await s.Control.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", downJson);
            await s.Control.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", upJson);
        }
        catch { }
    }

    private async void HomeCore_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string type = root.TryGetProperty("type", out var tp) ? tp.GetString() ?? "" : "";
            root.TryGetProperty("payload", out var payload);

            switch (type)
            {
                case "init":
                    _homeReady = true;
                    _bootWatchdogTimer.Stop();
                    BootRecoveryPanel.Visibility = Visibility.Collapsed;
                    BootSplash.Visibility = Visibility.Collapsed;
                    BroadcastSystemState();
                    _ = CheckCookiesForKnownServicesAsync();
                    break;

                case "launchApp":
                    {
                        string appId = GetStr(payload, "appId", "custom");
                        string url = GetStr(payload, "url", "https://tv.apple.com");
                        string name = GetStr(payload, "name", "Streaming");
                        string accent = GetStr(payload, "accentColor", "#38BDF8");
                        bool forceNavigate = GetBool(payload, "forceNavigate", false);
                        bool isYouTube = string.Equals(appId, "youtube", StringComparison.OrdinalIgnoreCase);
                        bool useYoutubeTv = isYouTube && _settings.Current.YoutubeTvMode && !url.Contains("search_query", StringComparison.OrdinalIgnoreCase);
                        string clipboardHint = GetStr(payload, "clipboardHint", "");
                        string toastHint = GetStr(payload, "toastHint", "");

                        if (!string.IsNullOrWhiteSpace(clipboardHint))
                        {
                            try { Clipboard.SetText(clipboardHint); } catch { }
                        }

                        await LaunchOrActivateAppAsync(appId, name, url, accent, useYoutubeTv, forceNavigate);

                        if (!string.IsNullOrWhiteSpace(toastHint))
                        {
                            _overlay?.ShowToast(toastHint);
                        }
                        else if (!_settings.Current.HasSeenStreamTip)
                        {
                            _settings.Current.HasSeenStreamTip = true;
                            _settings.Save();
                            BroadcastSystemState();
                            _overlay?.ShowToast("Tip: Dwell at top edge, double-tap Esc, or hold Gamepad B to return Home");
                        }
                        break;
                    }

                case "switchSession":
                    {
                        string appId = GetStr(payload, "appId", "");
                        if (!string.IsNullOrEmpty(appId)) ActivateExistingSession(appId);
                        break;
                    }

                case "closeSession":
                    {
                        string appId = GetStr(payload, "appId", "");
                        if (!string.IsNullOrEmpty(appId)) CloseSession(appId);
                        break;
                    }

                case "saveSettings":
                    {
                        if (payload.ValueKind == JsonValueKind.Object)
                        {
                            var updated = JsonSerializer.Deserialize<AppSettings>(payload.GetRawText(), JsonOpts);
                            if (updated != null)
                            {
                                bool defaultZoomChanged = Math.Abs(updated.DefaultStreamZoom - _settings.Current.DefaultStreamZoom) > 0.005;
                                bool qualityPrefChanged = updated.PreferHighestQuality != _settings.Current.PreferHighestQuality;
                                bool nativeZoomChanged = updated.AutoNativeVideoZoom != _settings.Current.AutoNativeVideoZoom;
                                // Preserve host-owned hardware display path if UI didn't change target display
                                if (string.IsNullOrWhiteSpace(updated.TargetDisplayDevicePath) &&
                                    string.Equals(updated.TargetDisplayDeviceName, _settings.Current.TargetDisplayDeviceName, StringComparison.OrdinalIgnoreCase))
                                {
                                    updated.TargetDisplayDevicePath = _settings.Current.TargetDisplayDevicePath;
                                    updated.TargetDisplayFriendlyName = _settings.Current.TargetDisplayFriendlyName;
                                }
                                if (_settings.Current.HasSeenStreamTip)
                                    updated.HasSeenStreamTip = true;
                                // Preserve host-verified ConnectedAccountsUtc, PreferredAudioDeviceId & CatalogVersion across UI settings updates
                                updated.ConnectedAccountsUtc = new Dictionary<string, string>(_settings.Current.ConnectedAccountsUtc, StringComparer.OrdinalIgnoreCase);
                                updated.PreferredAudioDeviceId = _settings.Current.PreferredAudioDeviceId;
                                updated.CatalogVersion = Math.Max(updated.CatalogVersion, _settings.Current.CatalogVersion);

                                _settings.ReplaceAndSave(updated);
                                UpdateSleepInhibitor();
                                ApplyZoomToAllSessions(defaultZoomChanged || nativeZoomChanged);
                                if (qualityPrefChanged)
                                    _ = SyncQualityPreferenceToSessionsAsync();
                                BroadcastSystemState();
                            }
                        }
                        break;
                    }

                case "setStartup":
                    {
                        bool enabled = GetBool(payload, "enabled", false);
                        bool startInTray = GetBool(payload, "startInTray", _settings.Current.StartInTray);
                        bool ok = StartupService.SetEnabled(enabled, startInTray);
                        _settings.Current.LaunchAtStartup = ok ? enabled : StartupService.IsEnabled();
                        _cachedStartupEnabled = _settings.Current.LaunchAtStartup;
                        _settings.Current.StartInTray = startInTray;
                        _settings.Save();
                        _overlay?.ShowToast(_settings.Current.LaunchAtStartup
                            ? (startInTray ? "Aura TV will start parked in System Tray on sign-in" : "Aura TV will launch automatically on Windows sign-in")
                            : "Removed Aura TV from Windows Startup");
                        BroadcastSystemState();
                        break;
                    }

                case "setSleepTimer":
                    SetSleepTimerMinutes(GetInt(payload, "minutes", 0));
                    break;

                case "parkInTray":
                    ParkInTray();
                    break;

                case "moveToDisplay":
                    {
                        string dev = GetStr(payload, "deviceName", "");
                        bool fs = GetBool(payload, "fullscreen", _isFullscreen);
                        MoveToDisplay(dev, fs);
                        break;
                    }

                case "setFullscreen":
                    SetFullscreen(GetBool(payload, "fullscreen", !_isFullscreen));
                    break;

                case "toggleFullscreen":
                    ToggleFullscreen();
                    break;

                case "cycleDisplay":
                    CycleToNextDisplay();
                    break;

                case "setVolume":
                    {
                        int vol = GetInt(payload, "volume", 50);
                        var st = AudioService.SetVolume(vol);
                        _overlay?.ShowVolumeHud(st.VolumePercent, st.Muted);
                        BroadcastAudioState(st);
                        break;
                    }

                case "stepVolume":
                    {
                        int delta = GetInt(payload, "delta", 5);
                        var st = AudioService.StepVolume(delta);
                        _overlay?.ShowVolumeHud(st.VolumePercent, st.Muted);
                        BroadcastAudioState(st);
                        break;
                    }

                case "setMute":
                    {
                        bool muted = GetBool(payload, "muted", false);
                        var st = AudioService.SetMuted(muted);
                        _overlay?.ShowVolumeHud(st.VolumePercent, st.Muted);
                        BroadcastAudioState(st);
                        break;
                    }

                case "setAudioDevice":
                    {
                        string devId = GetStr(payload, "deviceId", "");
                        bool rememberPreferred = GetBool(payload, "rememberPreferred", false);
                        SelectAudioOutputDevice(devId, rememberPreferred);
                        break;
                    }

                case "openWindowsSound":
                    AudioService.OpenWindowsSoundSettings();
                    break;

                case "enterBlackout":
                    EnterBlackout();
                    break;

                case "refreshSystemState":
                    GetMonitorsCached(forceRefresh: true);
                    _cachedStartupEnabled = StartupService.IsEnabled();
                    BroadcastSystemState();
                    break;

                case "getMemoryStats":
                    _ = PushMemorySnapshotToHomeAsync();
                    break;

                case "freeMemory":
                    await FreeMemoryNowAsync(showToast: true);
                    break;

                case "checkSessionCookies":
                    await CheckAndBroadcastCookieStatusesAsync(payload);
                    break;

                case "connectAccount":
                    {
                        string appId = GetStr(payload, "appId", "custom");
                        string name = GetStr(payload, "name", "Streaming");
                        string url = GetStr(payload, "url", "https://tv.apple.com");
                        string accent = GetStr(payload, "accentColor", "#38BDF8");
                        bool autoLaunchAfter = GetBool(payload, "autoLaunchAfter", false);
                        bool isReconnect = GetBool(payload, "isReconnect", false);
                        OpenConnectAccountWindow(appId, name, url, accent, autoLaunchAfter, isReconnect);
                        break;
                    }

                case "signOutService":
                    {
                        string appId = GetStr(payload, "appId", "");
                        string url = GetStr(payload, "url", "");
                        string name = GetStr(payload, "name", appId);
                        await SignOutServiceAsync(appId, url, name);
                        break;
                    }

                case "signOutAll":
                    await SignOutAllServicesAsync();
                    break;

                case "openDrmDiagnostics":
                    await LaunchOrActivateAppAsync("drm-diag", "DRM & Media Diagnostics", "edge://media-internals", "#38BDF8", false, true);
                    break;

                case "copyToClipboard":
                    {
                        string text = GetStr(payload, "text", "");
                        if (!string.IsNullOrEmpty(text))
                        {
                            try { Clipboard.SetText(text); } catch { }
                        }
                        break;
                    }

                case "showToast":
                    _overlay?.ShowToast(GetStr(payload, "message", ""));
                    break;

                case "exitApp":
                    Close();
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"IPC error: {ex.Message}");
        }
    }

    private static string NormalizeLaunchUrl(string raw)
    {
        string trimmed = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return "https://tv.apple.com";
        if (trimmed.StartsWith("edge://", StringComparison.OrdinalIgnoreCase)) return trimmed;
        if (!trimmed.Contains("://", StringComparison.Ordinal))
            trimmed = "https://" + trimmed;
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.AbsoluteUri
            : "https://tv.apple.com";
    }

    private async Task LaunchOrActivateAppAsync(string appId, string name, string rawUrl, string accentColor, bool isYouTubeTv, bool forceNavigate)
    {
        if (_webViewEnv == null) return;

        long mySeq = ++_launchSeq;
        string targetUrl = isYouTubeTv ? "https://www.youtube.com/tv#/" : NormalizeLaunchUrl(rawUrl);

        if (!string.IsNullOrEmpty(_activeAppId) && !string.Equals(_activeAppId, appId, StringComparison.OrdinalIgnoreCase))
        {
            await BackgroundActiveStreamAsync(forcePause: false);
            if (_launchSeq != mySeq) return;
        }

        if (_sessions.TryGetValue(appId, out var existing) && !existing.IsDisposed)
        {
            CancelSessionSuspend(existing);
            existing.Name = name;
            existing.AccentColor = accentColor;
            existing.LastActivatedUtc = DateTime.UtcNow;

            bool uaChanged = existing.IsYouTubeTv != isYouTubeTv;
            existing.IsYouTubeTv = isYouTubeTv;

            if (existing.IsInitialized && existing.Control.CoreWebView2 != null)
            {
                SetWebViewMemoryTarget(existing.Control.CoreWebView2, low: false);
                try { if (existing.Control.CoreWebView2.IsSuspended) existing.Control.CoreWebView2.Resume(); } catch { }
                existing.Control.CoreWebView2.IsMuted = false;
                if (uaChanged)
                    await ApplyCleanEdgeIdentityAsync(existing.Control.CoreWebView2, isYouTubeTv);
                if (existing.QualityPrefDirty)
                    await SyncSessionQualityPrefAsync(existing);
                SyncSessionEffectiveZoom(existing);
                if (forceNavigate || uaChanged)
                    existing.Control.CoreWebView2.Navigate(targetUrl);
            }
            else if (forceNavigate || uaChanged)
            {
                existing.LaunchUrl = targetUrl;
            }

            ShowSession(existing, showSplash: !existing.IsInitialized);
            _settings.RecordRecentApp(appId);
            BroadcastSystemState();
            return;
        }

        // Evict oldest inactive warm session (never evict the currently active app!)
        if (_sessions.Count >= MaxWarmSessions)
        {
            var oldest = _sessions.Values
                .Where(s => !string.Equals(s.AppId, _activeAppId, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.LastActivatedUtc)
                .FirstOrDefault();
            if (oldest != null) DisposeSessionInternal(oldest.AppId);
        }

        var wv = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.Black,
            Visibility = Visibility.Visible
        };

        StreamingHostGrid.Children.Add(wv);

        var session = new StreamSession
        {
            AppId = appId,
            Name = name,
            AccentColor = accentColor,
            LaunchUrl = targetUrl,
            Control = wv,
            PageTitle = name,
            CurrentUrl = targetUrl,
            IsYouTubeTv = isYouTubeTv,
            LastActivatedUtc = DateTime.UtcNow
        };
        _sessions[appId] = session;

        ShowSession(session, showSplash: true);
        _settings.RecordRecentApp(appId);

        try
        {
            await wv.EnsureCoreWebView2Async(_webViewEnv);
        }
        catch (Exception ex)
        {
            DisposeSessionInternal(appId);
            if (string.Equals(_activeAppId, appId, StringComparison.OrdinalIgnoreCase))
                ReturnToHome();
            _overlay?.ShowToast($"Could not open {name}: {ex.Message}");
            return;
        }

        if (session.IsDisposed || !_sessions.TryGetValue(appId, out var current) || !ReferenceEquals(current, session))
        {
            try { wv.Dispose(); } catch { }
            return;
        }

        var core = wv.CoreWebView2;

        // Ensure newly spawned AudioService / MediaFoundationServiceBroker child processes inherit Aura TV's app-only audio output
        if (!_isParkedInTray && !_startParkedInTray && !_isClosing)
            AudioService.SyncAppOutputToProcesses(GetOwnedWebViewPids());

        HardenWebViewSettings(core, isHome: false);
        wv.ZoomFactor = _settings.GetZoomForService(appId);

        core.PermissionRequested += (_, args) =>
        {
            args.Handled = true;
            args.State = args.PermissionKind switch
            {
                CoreWebView2PermissionKind.Autoplay => CoreWebView2PermissionState.Allow,
                CoreWebView2PermissionKind.Notifications or
                CoreWebView2PermissionKind.Geolocation => CoreWebView2PermissionState.Deny,
                _ => CoreWebView2PermissionState.Default
            };
        };

        core.NewWindowRequested += OnNewWindowRequested;

        core.NavigationCompleted += (_, args) =>
        {
            Dispatcher.BeginInvoke(async () =>
            {
                if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
                {
                    _streamSplashFailsafe.Stop();
                    _streamLoadTimeoutTimer.Stop();
                    StreamLoadingSplash.Visibility = Visibility.Collapsed;
                    _overlay?.NotifyStreamNavigationComplete();

                    if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    {
                        _overlay?.RevealStreamBar(autoHide: false);
                        _overlay?.ShowToast($"{session.Name} could not load ({args.WebErrorStatus}) — press Reload or check network");
                        return;
                    }
                }

                await ReconcileLiveSessionAuthAsync(session);
            });
        };

        core.ProcessFailed += (_, args) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    _ = RebuildWebViewEnvironmentAsync();
                }
                else if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
                    {
                        _overlay?.RevealStreamBar(autoHide: false);
                        _overlay?.ShowToast($"{session.Name} stopped responding — press Reload (↻) or Close App");
                    }
                    else
                    {
                        CloseSession(session.AppId);
                    }
                }
                else if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                {
                    bool wasCurrent = string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase);
                    CloseSession(session.AppId);
                    _overlay?.ShowToast($"{session.Name} recovered from a graphics reset");
                    if (wasCurrent) ReturnToHome();
                }
            });
        };

        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            bool videoFs = core.ContainsFullScreenElement;
            session.IsHtml5VideoFullscreen = videoFs;
            Dispatcher.BeginInvoke(() =>
            {
                if (!videoFs && !session.HasFullViewportVideo)
                    session.VideoSessionZoomOverride = null;
                SyncSessionEffectiveZoom(session);

                if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
                    _overlay?.SetVideoFullscreen(videoFs);

                if (videoFs)
                {
                    if (!_isFullscreen)
                    {
                        _forcedFullscreenForVideo = true;
                        SetFullscreen(true, persist: false);
                    }
                }
                else if (_forcedFullscreenForVideo)
                {
                    _forcedFullscreenForVideo = false;
                    SetFullscreen(false, persist: false);
                }
            });
        };

        core.DocumentTitleChanged += (_, _) =>
        {
            session.PageTitle = core.DocumentTitle ?? session.Name;
            if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
            {
                _overlay?.UpdateStreamBarMetadata(session.Name, session.PageTitle, session.AccentColor, _sessions.Count, _cachedCurrentMonitor?.FriendlyName);
            }
            BroadcastSessionsOnly();
        };

        core.SourceChanged += (_, _) =>
        {
            session.CurrentUrl = core.Source ?? session.LaunchUrl;
        };

        core.HistoryChanged += (_, _) =>
        {
            session.CurrentUrl = core.Source ?? session.LaunchUrl;
            Dispatcher.BeginInvoke(async () => await ReconcileLiveSessionAuthAsync(session));
        };

        core.WebMessageReceived += (_, msgArgs) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(msgArgs.WebMessageAsJson);
                var root = doc.RootElement;
                string msgType = GetStr(root, "type", "");
                if (msgType == "auraVideoPlayback")
                {
                    bool playing = GetBool(root, "playing", false);
                    session.IsFullViewportVideoPlaying = playing;
                    if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
                        _overlay?.SetActiveVideoPlayback(playing);
                }
                else if (msgType == "auraVideoQuality")
                {
                    bool hasVideo = GetBool(root, "hasVideo", false);
                    bool hasFullVideo = GetBool(root, "hasFullViewportVideo", false);
                    int vw = GetInt(root, "width", 0);
                    int vh = GetInt(root, "height", 0);
                    session.HasActiveVideo = hasVideo;
                    session.HasFullViewportVideo = hasFullVideo;
                    session.VideoWidth = vw;
                    session.VideoHeight = vh;
                    if (!hasFullVideo && !session.IsHtml5VideoFullscreen)
                        session.VideoSessionZoomOverride = null;

                    Dispatcher.BeginInvoke(() =>
                    {
                        SyncSessionEffectiveZoom(session);
                        if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
                            _overlay?.UpdateVideoQuality(vw, vh, hasVideo, _settings.Current.PreferHighestQuality);
                    });
                }
            }
            catch { }
        };

        // Register quality preference flag as its own tracked script ID so toggling Settings persists across reloads!
        string initQualityFlag = $"window.__auraPreferHighestQuality = {(_settings.Current.PreferHighestQuality ? "true" : "false")};";
        session.QualityFlagScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(initQualityFlag);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(StreamingBridgeScript);
        await ApplyCleanEdgeIdentityAsync(core, session.IsYouTubeTv);

        if (session.IsDisposed || !_sessions.TryGetValue(appId, out var curAfterInit) || !ReferenceEquals(curAfterInit, session))
        {
            try { wv.Dispose(); } catch { }
            return;
        }
        session.IsInitialized = true;

        // Guard against rapid launch superseding this session with a DIFFERENT app while initializing
        if (!string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
        {
            session.LastBackgroundedUtc = DateTime.UtcNow;
            core.IsMuted = true;
            wv.Visibility = Visibility.Collapsed;
            ScheduleSessionSuspend(session, delayMs: 2500);
            return;
        }

        core.Navigate(session.LaunchUrl);
        core.IsMuted = false;
        RestoreWebViewFocus();
        BroadcastSystemState();
    }

    private void ShowSession(StreamSession target, bool showSplash)
    {
        CancelSessionSuspend(target);
        _activeAppId = target.AppId;
        target.LastActivatedUtc = DateTime.UtcNow;

        foreach (var s in _sessions.Values)
            s.Control.Visibility = ReferenceEquals(s, target) ? Visibility.Visible : Visibility.Collapsed;

        // Notify Home UI that stream mode is active (stops idle screensaver) & schedule zero-CPU Home suspension
        SendToHome("streamMode", new { active = true });
        _homeWebView.Visibility = Visibility.Collapsed;
        ScheduleHomeSuspend();

        StreamingHostGrid.Visibility = Visibility.Visible;

        if (showSplash)
        {
            StreamSplashTitle.Text = target.Name;
            try { StreamSplashDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(target.AccentColor)!; }
            catch { StreamSplashDot.Fill = new SolidColorBrush(Color.FromRgb(56, 189, 248)); }
            StreamLoadingSplash.Visibility = Visibility.Visible;
            _streamSplashFailsafe.Stop();
            _streamSplashFailsafe.Start();
            _streamLoadTimeoutTimer.Stop();
            _streamLoadTimeoutTimer.Start();
        }
        else
        {
            _streamSplashFailsafe.Stop();
            _streamLoadTimeoutTimer.Stop();
            StreamLoadingSplash.Visibility = Visibility.Collapsed;
        }

        _overlay?.SetStreamMode(true, target.Name, target.PageTitle, target.AccentColor, _sessions.Count, _cachedCurrentMonitor?.FriendlyName);
        _overlay?.SetVideoFullscreen(target.IsHtml5VideoFullscreen);
        _overlay?.SetActiveVideoPlayback(target.IsFullViewportVideoPlaying);
        _overlay?.UpdateVideoQuality(target.VideoWidth, target.VideoHeight, target.HasActiveVideo, _settings.Current.PreferHighestQuality);
        SyncSessionEffectiveZoom(target);
        _overlay?.UpdateSleepTimerLabel(GetSleepTimerRemainingMinutes());
        _overlay?.UpdateNetworkStatus(_network.Current);
        UpdateEdgeSummonTimerState();
        target.Control.Focus();
    }

    private void CancelSessionSuspend(StreamSession session)
    {
        try { session.SuspendCts?.Cancel(); } catch { }
        try { session.SuspendCts?.Dispose(); } catch { }
        session.SuspendCts = null;
    }

    private static void SetWebViewMemoryTarget(CoreWebView2? core, bool low)
    {
        if (core == null) return;
        // Avoid poking already-suspended WebViews when lowering memory target
        if (low && core.IsSuspended) return;
        try
        {
            core.MemoryUsageTargetLevel = low
                ? CoreWebView2MemoryUsageTargetLevel.Low
                : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch { }
    }

    private void ScheduleSessionSuspend(StreamSession session, int delayMs = 3000)
    {
        CancelSessionSuspend(session);
        var cts = new CancellationTokenSource();
        session.SuspendCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, token);
                await Dispatcher.InvokeAsync(async () =>
                {
                    if (token.IsCancellationRequested || session.IsDisposed || !session.IsInitialized) return;
                    if (ReferenceEquals(GetActiveSession(), session) && !_isBlackout && !_isParkedInTray) return;
                    if (session.Control.Visibility == Visibility.Visible) return;

                    var core = session.Control.CoreWebView2;
                    if (core == null) return;

                    // Purge V8 heaps, decoded images & GPU tile caches BEFORE suspending renderer
                    SetWebViewMemoryTarget(core, low: true);
                    if (core.IsSuspended) return;

                    bool ok = await core.TrySuspendAsync();
                    if (!ok && !token.IsCancellationRequested && !session.IsDisposed && session.Control.Visibility != Visibility.Visible)
                    {
                        await Task.Delay(1500, token);
                        if (!token.IsCancellationRequested && !session.IsDisposed && session.Control.Visibility != Visibility.Visible && !core.IsSuspended)
                            await core.TrySuspendAsync();
                    }
                });
            }
            catch { }
        }, token);
    }

    private void CancelHomeSuspend()
    {
        try { _homeSuspendCts?.Cancel(); } catch { }
        try { _homeSuspendCts?.Dispose(); } catch { }
        _homeSuspendCts = null;
    }

    private void ScheduleHomeSuspend()
    {
        CancelHomeSuspend();
        var cts = new CancellationTokenSource();
        _homeSuspendCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2200, token);
                await Dispatcher.InvokeAsync(async () =>
                {
                    if (token.IsCancellationRequested || _homeWebView.Visibility == Visibility.Visible) return;
                    var core = _homeWebView.CoreWebView2;
                    if (core == null) return;
                    SetWebViewMemoryTarget(core, low: true);
                    if (!core.IsSuspended)
                        await core.TrySuspendAsync();
                });
            }
            catch { }
        }, token);
    }

    private void ResumeHomeIfSuspended()
    {
        CancelHomeSuspend();
        try
        {
            var core = _homeWebView.CoreWebView2;
            SetWebViewMemoryTarget(core, low: false);
            if (core?.IsSuspended == true)
                core.Resume();
        }
        catch { }
    }

    private bool IsEvictableSession(StreamSession s)
    {
        if (s.IsDisposed) return false;
        // Never touch the currently visible stream
        if (ReferenceEquals(GetActiveSession(), s) && !_isParkedInTray && !_isBlackout)
            return false;
        // Respect "Auto-Pause & Mute = OFF": never throttle or kill an actively playing unmuted background stream (e.g. Spotify/YouTube)!
        if (!_isParkedInTray && !_isBlackout && !_settings.Current.PauseBackgroundStreams &&
            s.IsInitialized && s.Control.CoreWebView2 is { IsSuspended: false, IsMuted: false })
            return false;
        return true;
    }

    private void ClearEvictedActiveStreamState()
    {
        _activeAppId = null;
        if (_forcedFullscreenForVideo && !_isParkedInTray && !_isBlackout && !_isClosing)
        {
            _forcedFullscreenForVideo = false;
            SetFullscreen(false, persist: false);
        }
        _streamSplashFailsafe.Stop();
        _streamLoadTimeoutTimer.Stop();
        StreamLoadingSplash.Visibility = Visibility.Collapsed;
        StreamingHostGrid.Visibility = Visibility.Collapsed;
        _overlay?.SetStreamMode(false);
        UpdateEdgeSummonTimerState();
    }

    private async Task RunMemoryGuardPassAsync()
    {
        if (_isClosing) return;
        if (Interlocked.CompareExchange(ref _memoryGuardBusy, 1, 0) != 0) return;

        try
        {
            DateTime now = DateTime.UtcNow;
            int idleMinutes = (_isParkedInTray || _isBlackout)
                ? TrayOrBlackoutEvictMinutes
                : BackgroundSessionIdleEvictMinutes;

            var expiredIds = new List<string>();
            int evictableCount = 0;

            foreach (var s in _sessions.Values)
            {
                if (!IsEvictableSession(s)) continue;

                evictableCount++;
                // Enforce low-memory target on idle hidden tabs (skips already-suspended tabs)
                if (s.IsInitialized)
                    SetWebViewMemoryTarget(s.Control.CoreWebView2, low: true);

                if ((now - s.LastBackgroundedUtc).TotalMinutes >= idleMinutes)
                    expiredIds.Add(s.AppId);
            }

            bool evictedActive = false;
            foreach (var id in expiredIds)
            {
                if (string.Equals(_activeAppId, id, StringComparison.OrdinalIgnoreCase))
                    evictedActive = true;
                DisposeSessionInternal(id);
            }

            if (evictedActive)
                ClearEvictedActiveStreamState();

            if (expiredIds.Count > 0)
            {
                BroadcastSessionsOnly();
                _ = Task.Run(() => MemoryService.TrimHostWorkingSet(aggressiveGc: false));
                return;
            }

            // Fail-safe memory pressure guard: if OS RAM load >= 88% or Aura TV WebView2 >= 900 MB, evict idle background tabs (NEVER active/playing streams!)
            if (evictableCount > 0)
            {
                var pids = GetOwnedWebViewPids();
                var snap = await Task.Run(() => MemoryService.GetSnapshot(pids, _sessions.Count, 0));
                if (_isClosing) return;

                if (snap.SystemMemoryLoadPercent >= HighSystemMemoryLoadThreshold || snap.WebViewTotalMb >= HighWebViewMemoryMbThreshold)
                {
                    var bgIds = _sessions.Values
                        .Where(IsEvictableSession)
                        .OrderBy(s => s.LastBackgroundedUtc)
                        .Select(s => s.AppId)
                        .ToList();

                    bool pressureEvictedActive = false;
                    foreach (var id in bgIds)
                    {
                        if (string.Equals(_activeAppId, id, StringComparison.OrdinalIgnoreCase))
                            pressureEvictedActive = true;
                        DisposeSessionInternal(id);
                    }

                    if (pressureEvictedActive)
                        ClearEvictedActiveStreamState();

                    if (bgIds.Count > 0)
                    {
                        BroadcastSessionsOnly();
                        _ = Task.Run(() => MemoryService.TrimHostWorkingSet(aggressiveGc: true));
                    }
                }
            }
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _memoryGuardBusy, 0);
        }
    }

    private async Task PushMemorySnapshotToHomeAsync()
    {
        if (_isClosing) return;
        try
        {
            var pids = GetOwnedWebViewPids();
            int warmCount = _sessions.Values.Count(s => !s.IsDisposed);
            int suspendedCount = _sessions.Values.Count(s => !s.IsDisposed && s.IsInitialized && s.Control.CoreWebView2?.IsSuspended == true);
            var snap = await Task.Run(() => MemoryService.GetSnapshot(pids, warmCount, suspendedCount));
            if (!_isClosing)
                SendToHome("memoryState", snap);
        }
        catch { }
    }

    private async Task FreeMemoryNowAsync(bool showToast)
    {
        if (_isClosing) return;
        if (Interlocked.CompareExchange(ref _freeMemoryBusy, 1, 0) != 0) return;

        try
        {
            var beforePids = GetOwnedWebViewPids();
            var before = await Task.Run(() => MemoryService.GetSnapshot(beforePids, _sessions.Count, 0));
            if (_isClosing) return;

            // Close all evictable idle background streaming sessions (NEVER interrupts an active or playing stream!)
            var bgIds = _sessions.Values
                .Where(IsEvictableSession)
                .Select(s => s.AppId)
                .ToList();

            bool evictedActive = false;
            foreach (var id in bgIds)
            {
                if (string.Equals(_activeAppId, id, StringComparison.OrdinalIgnoreCase))
                    evictedActive = true;
                DisposeSessionInternal(id);
            }

            if (evictedActive)
                ClearEvictedActiveStreamState();

            if (_homeWebView.Visibility != Visibility.Visible)
                SetWebViewMemoryTarget(_homeWebView.CoreWebView2, low: true);

            await Task.Run(() => MemoryService.TrimHostWorkingSet(aggressiveGc: true));
            await Task.Delay(350);
            if (_isClosing) return;

            var afterPids = GetOwnedWebViewPids();
            int warmCount = _sessions.Values.Count(s => !s.IsDisposed);
            int suspCount = _sessions.Values.Count(s => !s.IsDisposed && s.IsInitialized && s.Control.CoreWebView2?.IsSuspended == true);
            var after = await Task.Run(() => MemoryService.GetSnapshot(afterPids, warmCount, suspCount));
            if (_isClosing) return;

            BroadcastSessionsOnly();
            SendToHome("memoryState", after);

            if (showToast && !_isBlackout && !_isParkedInTray)
            {
                double saved = Math.Max(0, Math.Round(before.TotalMb - after.TotalMb, 0));
                string closedNote = bgIds.Count > 0 ? $" · closed {bgIds.Count} idle {(bgIds.Count == 1 ? "app" : "apps")}" : "";
                string msg = saved >= 5
                    ? $"Memory optimized: freed ~{saved:0} MB ({after.TotalMb:0} MB active{closedNote})"
                    : $"Memory optimized ({after.TotalMb:0} MB active{closedNote})";
                _overlay?.ShowToast(msg);
            }
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _freeMemoryBusy, 0);
        }
    }

    private async Task BackgroundActiveStreamAsync(bool forcePause)
    {
        var s = GetActiveSession();
        if (s == null || s.IsDisposed) return;

        s.LastBackgroundedUtc = DateTime.UtcNow;
        if (!s.IsInitialized || s.Control.CoreWebView2 == null) return;

        bool shouldPause = forcePause || _settings.Current.PauseBackgroundStreams;
        if (shouldPause)
        {
            s.Control.CoreWebView2.IsMuted = true;
            try
            {
                if (s.IsHtml5VideoFullscreen)
                    await s.Control.CoreWebView2.ExecuteScriptAsync("document.fullscreenElement && document.exitFullscreen().catch(function(){});");
                await s.Control.CoreWebView2.ExecuteScriptAsync("window.__auraPauseAllVideos && window.__auraPauseAllVideos();");
            }
            catch { }
        }
    }

    private async void ActivateExistingSession(string appId)
    {
        if (!_sessions.TryGetValue(appId, out var session) || session.IsDisposed) return;

        var previous = GetActiveSession();
        if (previous != null && !ReferenceEquals(previous, session))
        {
            await BackgroundActiveStreamAsync(forcePause: false);
            previous.Control.Visibility = Visibility.Collapsed;
            if (_settings.Current.PauseBackgroundStreams)
                ScheduleSessionSuspend(previous);
        }

        CancelSessionSuspend(session);
        if (session.IsInitialized && session.Control.CoreWebView2 != null)
        {
            SetWebViewMemoryTarget(session.Control.CoreWebView2, low: false);
            try { if (session.Control.CoreWebView2.IsSuspended) session.Control.CoreWebView2.Resume(); } catch { }
            session.Control.CoreWebView2.IsMuted = false;
            if (session.QualityPrefDirty)
                await SyncSessionQualityPrefAsync(session);
        }

        ShowSession(session, showSplash: !session.IsInitialized);
        BroadcastSessionsOnly();
    }

    private void ReturnToHome()
    {
        var leaving = GetActiveSession();
        if (leaving != null && !leaving.IsDisposed)
            leaving.LastBackgroundedUtc = DateTime.UtcNow;

        // Mute, exit fullscreen, and switch UI synchronously FIRST for 0ms perceived lag
        if (leaving is { IsInitialized: true, IsDisposed: false } && _settings.Current.PauseBackgroundStreams)
        {
            if (leaving.Control.CoreWebView2 != null)
            {
                leaving.Control.CoreWebView2.IsMuted = true;
                if (leaving.IsHtml5VideoFullscreen)
                    _ = leaving.Control.CoreWebView2.ExecuteScriptAsync("document.fullscreenElement && document.exitFullscreen().catch(function(){});");
                _ = leaving.Control.CoreWebView2.ExecuteScriptAsync("window.__auraPauseAllVideos && window.__auraPauseAllVideos();");
            }
        }

        if (_forcedFullscreenForVideo)
        {
            _forcedFullscreenForVideo = false;
            SetFullscreen(false, persist: false);
        }

        _activeAppId = null;
        _streamSplashFailsafe.Stop();
        _streamLoadTimeoutTimer.Stop();
        StreamLoadingSplash.Visibility = Visibility.Collapsed;
        StreamingHostGrid.Visibility = Visibility.Collapsed;
        foreach (var s in _sessions.Values)
            s.Control.Visibility = Visibility.Collapsed;

        if (leaving is { IsInitialized: true, IsDisposed: false } && _settings.Current.PauseBackgroundStreams)
            ScheduleSessionSuspend(leaving);

        ResumeHomeIfSuspended();
        _homeWebView.Visibility = Visibility.Visible;
        _overlay?.SetStreamMode(false);
        UpdateEdgeSummonTimerState();

        SendToHome("streamMode", new { active = false });
        Activate();
        _homeWebView.Focus();
        BroadcastSystemState();
        _ = CheckCookiesForKnownServicesAsync();
    }

    private void CloseSession(string appId)
    {
        bool wasActive = string.Equals(_activeAppId, appId, StringComparison.OrdinalIgnoreCase);
        DisposeSessionInternal(appId);
        if (wasActive)
        {
            ReturnToHome();
        }
        else
        {
            if (GetActiveSession() is { } cur)
            {
                _overlay?.UpdateStreamBarMetadata(cur.Name, cur.PageTitle, cur.AccentColor, _sessions.Count, _cachedCurrentMonitor?.FriendlyName);
            }
            BroadcastSessionsOnly();
        }
    }

    private void DisposeSessionInternal(string appId)
    {
        if (_sessions.Remove(appId, out var session))
        {
            CancelSessionSuspend(session);
            session.IsDisposed = true;
            try
            {
                StreamingHostGrid.Children.Remove(session.Control);
                session.Control.Dispose();
            }
            catch { }
        }
    }

    private StreamSession? GetActiveSession() =>
        !string.IsNullOrEmpty(_activeAppId) && _sessions.TryGetValue(_activeAppId, out var s) && !s.IsDisposed ? s : null;

    private static string GetWindowsPlatformVersion() => Environment.OSVersion.Version.Build switch
    {
        >= 26100 => "19.0.0",
        >= 22621 => "15.0.0",
        >= 22000 => "14.0.0",
        _ => "10.0.0"
    };

    /// <summary>
    /// Removes the "Microsoft Edge WebView2" Sec-CH-UA / navigator.userAgentData brand token on streaming,
    /// sign-in, and OAuth popup WebViews so providers see genuine desktop Microsoft Edge while preserving PlayReady SL3000 4K DRM.
    /// </summary>
    internal static async Task ApplyCleanDesktopEdgeIdentityAsync(CoreWebView2 core, string? defaultUa, string? webViewVersion)
    {
        try
        {
            string ua = !string.IsNullOrWhiteSpace(defaultUa) ? defaultUa : core.Settings.UserAgent;
            core.Settings.UserAgent = ua;

            string fullVer = (webViewVersion ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (string.IsNullOrWhiteSpace(fullVer) || !char.IsDigit(fullVer[0]))
                fullVer = "134.0.0.0";
            string major = fullVer.Split('.')[0];

            string cdpPayload = JsonSerializer.Serialize(new
            {
                userAgent = ua,
                platform = "Win32",
                userAgentMetadata = new
                {
                    brands = new object[]
                    {
                        new { brand = "Chromium", version = major },
                        new { brand = "Not)A;Brand", version = "99" },
                        new { brand = "Microsoft Edge", version = major }
                    },
                    fullVersionList = new object[]
                    {
                        new { brand = "Chromium", version = fullVer },
                        new { brand = "Not)A;Brand", version = "99.0.0.0" },
                        new { brand = "Microsoft Edge", version = fullVer }
                    },
                    fullVersion = fullVer,
                    platform = "Windows",
                    platformVersion = GetWindowsPlatformVersion(),
                    architecture = "x86",
                    model = "",
                    mobile = false,
                    bitness = "64",
                    wow64 = false
                }
            });

            await core.CallDevToolsProtocolMethodAsync("Emulation.setUserAgentOverride", cdpPayload);
        }
        catch { }
    }

    private async Task ApplyCleanEdgeIdentityAsync(CoreWebView2 core, bool isYouTubeTv)
    {
        try
        {
            if (isYouTubeTv)
            {
                core.Settings.UserAgent = YoutubeTvUserAgent;
                await core.CallDevToolsProtocolMethodAsync(
                    "Emulation.setUserAgentOverride",
                    JsonSerializer.Serialize(new { userAgent = YoutubeTvUserAgent }));
                return;
            }
            await ApplyCleanDesktopEdgeIdentityAsync(core, _defaultUserAgent, _webViewVersion);
        }
        catch { }
    }

    private double ComputeEffectiveZoom(StreamSession s)
    {
        bool inCinemaVideo = s.HasFullViewportVideo || s.IsHtml5VideoFullscreen;
        if (inCinemaVideo)
        {
            if (s.VideoSessionZoomOverride.HasValue)
                return s.VideoSessionZoomOverride.Value;
            if (_settings.Current.AutoNativeVideoZoom)
                return 1.0;
        }
        return _settings.GetZoomForService(s.AppId);
    }

    private void SyncSessionEffectiveZoom(StreamSession s)
    {
        double desired = ComputeEffectiveZoom(s);
        if (s.IsInitialized && !s.IsDisposed && s.Control.CoreWebView2?.IsSuspended != true)
        {
            if (Math.Abs(s.Control.ZoomFactor - desired) > 0.005)
                s.Control.ZoomFactor = desired;
        }
        if (string.Equals(_activeAppId, s.AppId, StringComparison.OrdinalIgnoreCase))
            _overlay?.UpdateZoomLabel(desired);
    }

    private async Task SyncSessionQualityPrefAsync(StreamSession s)
    {
        if (!s.IsInitialized || s.IsDisposed || s.Control.CoreWebView2 is not { } core || core.IsSuspended)
        {
            s.QualityPrefDirty = true;
            return;
        }

        s.QualityPrefDirty = false;
        bool pref = _settings.Current.PreferHighestQuality;
        try
        {
            if (!string.IsNullOrEmpty(s.QualityFlagScriptId))
            {
                try { core.RemoveScriptToExecuteOnDocumentCreated(s.QualityFlagScriptId); } catch { }
            }
            string initFlag = $"window.__auraPreferHighestQuality = {(pref ? "true" : "false")};";
            s.QualityFlagScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(initFlag);
            if (!s.IsDisposed && core.IsSuspended == false)
                await core.ExecuteScriptAsync($"window.__auraSetPreferHighestQuality && window.__auraSetPreferHighestQuality({(pref ? "true" : "false")});");
        }
        catch { }
    }

    private async Task SyncQualityPreferenceToSessionsAsync()
    {
        foreach (var s in _sessions.Values.ToList())
        {
            if (s.IsInitialized && !s.IsDisposed && s.Control.CoreWebView2 is { IsSuspended: false })
                await SyncSessionQualityPrefAsync(s);
            else
                s.QualityPrefDirty = true;
        }
        if (GetActiveSession() is { } active)
            _overlay?.UpdateVideoQuality(active.VideoWidth, active.VideoHeight, active.HasActiveVideo, _settings.Current.PreferHighestQuality);
    }

    private async Task MaximizeActiveStreamQualityAsync()
    {
        var target = GetActiveSession();
        if (target is not { IsInitialized: true, IsDisposed: false } || target.Control.CoreWebView2 == null) return;

        bool inCinemaVideo = target.HasFullViewportVideo || target.IsHtml5VideoFullscreen;
        if (inCinemaVideo)
        {
            // Lock to native 1.0 pixels cleanly inside the zoom state machine (even if AutoNativeVideoZoom is OFF)
            target.VideoSessionZoomOverride = _settings.Current.AutoNativeVideoZoom ? null : 1.0;
            SyncSessionEffectiveZoom(target);
        }

        try
        {
            string raw = await target.Control.CoreWebView2.ExecuteScriptAsync(
                "window.__auraMaximizeQuality ? JSON.stringify(window.__auraMaximizeQuality(true)) : '{}'");
            if (target.IsDisposed || !ReferenceEquals(GetActiveSession(), target)) return;

            string unescaped = JsonSerializer.Deserialize<string>(raw) ?? "{}";
            using var doc = JsonDocument.Parse(unescaped);
            var root = doc.RootElement;
            string detail = GetStr(root, "detail", "");
            int w = GetInt(root, "width", target.VideoWidth);
            int h = GetInt(root, "height", target.VideoHeight);
            if (w > 0 && h > 0)
            {
                target.VideoWidth = w;
                target.VideoHeight = h;
                target.HasActiveVideo = true;
                _overlay?.UpdateVideoQuality(w, h, true, _settings.Current.PreferHighestQuality);
            }

            bool isNativeZoom = Math.Abs(target.Control.ZoomFactor - 1.0) <= 0.01;
            string tier = OverlayWindow.FormatQualityTier(w, h);
            string msg = !string.IsNullOrWhiteSpace(detail)
                ? $"Max Quality: {detail}"
                : (w > 0 && h > 0
                    ? $"Max Quality Active · {tier} ({w}×{h}){(isNativeZoom ? " · Native 100% pixels" : "")}"
                    : (isNativeZoom
                        ? "Max Quality Ready · Native 100% pixels & desktop Edge PlayReady SL3000"
                        : "Max Quality Ready · Desktop Edge PlayReady SL3000 active"));
            _overlay?.ShowToast(msg);
        }
        catch
        {
            _overlay?.ShowToast("Max Quality Active");
        }
    }

    private void AdjustActiveStreamZoom(double delta, bool reset)
    {
        var s = GetActiveSession();
        if (s is not { IsInitialized: true }) return;

        bool inCinemaVideo = s.HasFullViewportVideo || s.IsHtml5VideoFullscreen;
        if (inCinemaVideo && _settings.Current.AutoNativeVideoZoom)
        {
            // Keep temporary in-video zoom completely separate from persisted browsing menu zoom!
            if (reset)
            {
                s.VideoSessionZoomOverride = null;
                SyncSessionEffectiveZoom(s);
                _overlay?.ShowToast($"{s.Name} Video Zoom: 100% (Native)");
            }
            else
            {
                double next = Math.Round(Math.Clamp(s.Control.ZoomFactor + delta, 0.75, 1.75), 2);
                s.VideoSessionZoomOverride = next;
                SyncSessionEffectiveZoom(s);
                _overlay?.ShowToast($"{s.Name} Video Zoom: {Math.Round(next * 100)}% (This video)");
            }
            return;
        }

        if (reset)
        {
            s.VideoSessionZoomOverride = null;
            double defZoom = _settings.ResetZoomForService(s.AppId);
            SyncSessionEffectiveZoom(s);
            _overlay?.ShowToast($"{s.Name} Zoom: {Math.Round(defZoom * 100)}% (Default)");
        }
        else
        {
            double nextZoom = _settings.GetZoomForService(s.AppId) + delta;
            double saved = _settings.SetZoomForService(s.AppId, nextZoom);
            SyncSessionEffectiveZoom(s);
            _overlay?.ShowToast($"{s.Name} Zoom: {Math.Round(saved * 100)}%");
        }
        BroadcastSystemState();
    }

    private void ApplyZoomToAllSessions(bool forceDefaultRefresh)
    {
        foreach (var s in _sessions.Values)
        {
            if (s.IsInitialized && !s.IsDisposed && s.Control.CoreWebView2?.IsSuspended != true)
            {
                double desired = ComputeEffectiveZoom(s);
                if (forceDefaultRefresh || Math.Abs(s.Control.ZoomFactor - desired) > 0.005)
                    s.Control.ZoomFactor = desired;
            }
        }
        if (GetActiveSession() is { } active)
            _overlay?.UpdateZoomLabel(ComputeEffectiveZoom(active));
    }

    private void BookmarkCurrentStream()
    {
        var s = GetActiveSession();
        if (s == null) return;

        string cleanTitle = CleanStreamPageTitle(s.PageTitle, s.Name);
        string artKey = s.AppId switch
        {
            "netflix" => "hero_thriller",
            "disneyplus" => "hero_fantasy",
            "crave" => "hero_nature",
            "youtube" => "aerial_tokyo",
            _ => "hero_scifi"
        };

        _settings.AddUpNextBookmark(
            cleanTitle,
            $"Saved from {s.Name}",
            s.AppId,
            string.IsNullOrWhiteSpace(s.CurrentUrl) ? s.LaunchUrl : s.CurrentUrl,
            artKey);

        _overlay?.ShowToast($"Saved \"{cleanTitle}\" to Up Next");
        BroadcastSystemState();
    }

    private static string CleanStreamPageTitle(string pageTitle, string serviceName)
    {
        if (string.IsNullOrWhiteSpace(pageTitle)) return serviceName;
        string cleaned = Regex.Replace(
            pageTitle.Trim(),
            @"\s*[\|\-—·]\s*(Netflix|Disney\+|Apple TV\+?|Crave|Prime Video|YouTube|Max|Paramount\+|Crunchyroll|Plex|Spotify|Twitch|Tubi|Pluto TV|STACKTV|Citytv\+|CBC Gem|ICI TOU\.TV|Sportsnet\+?|TSN|DAZN|Fubo|F1 TV|NBA|MLB\.TV|discovery\+|AMC\+|BritBox|Hayu|Shudder|MUBI|Criterion Channel|Acorn TV|Dropout|Nebula|Apple Music|Kanopy|NFB).*$",
            "",
            RegexOptions.IgnoreCase).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? serviceName : cleaned;
    }

    private int GetSleepTimerRemainingMinutes()
    {
        if (!_sleepDeadlineUtc.HasValue) return 0;
        var rem = _sleepDeadlineUtc.Value - DateTime.UtcNow;
        return rem.TotalSeconds <= 0 ? 0 : (int)Math.Ceiling(rem.TotalMinutes);
    }

    private void SetSleepTimerMinutes(int minutes)
    {
        if (minutes <= 0)
        {
            _sleepDeadlineUtc = null;
            _sleepOneMinuteWarned = false;
            _sleepTimerTick.Stop();
            _overlay?.UpdateSleepTimerLabel(0);
            _overlay?.ShowToast("Sleep Timer cancelled");
        }
        else
        {
            _sleepDeadlineUtc = DateTime.UtcNow.AddMinutes(minutes);
            _sleepOneMinuteWarned = false;
            _sleepTimerTick.Start();
            _overlay?.UpdateSleepTimerLabel(minutes);
            _overlay?.ShowToast($"Sleep Timer set for {minutes} minutes");
        }
        BroadcastSystemState();
    }

    private void SleepTimerTick_Tick(object? sender, EventArgs e)
    {
        if (!_sleepDeadlineUtc.HasValue)
        {
            _sleepTimerTick.Stop();
            return;
        }

        var rem = _sleepDeadlineUtc.Value - DateTime.UtcNow;
        if (rem.TotalSeconds <= 0)
        {
            _sleepDeadlineUtc = null;
            _sleepOneMinuteWarned = false;
            _sleepTimerTick.Stop();
            _overlay?.UpdateSleepTimerLabel(0);
            EnterBlackout();
            BroadcastSystemState();
            return;
        }

        if (!_sleepOneMinuteWarned && rem.TotalSeconds <= 60)
        {
            _sleepOneMinuteWarned = true;
            _overlay?.ShowToast("Sleep Timer: Entering OLED Sleep in 1 minute");
        }

        _overlay?.UpdateSleepTimerLabel((int)Math.Ceiling(rem.TotalMinutes));
    }

    private async void EnterBlackout()
    {
        _isBlackout = true;
        _streamSplashFailsafe.Stop();
        _streamLoadTimeoutTimer.Stop();
        StreamLoadingSplash.Visibility = Visibility.Collapsed;
        UpdateEdgeSummonTimerState();
        // Suppress idle Aerial Screensaver behind OLED Blackout Curtain
        SendToHome("streamMode", new { active = true });
        await BackgroundActiveStreamAsync(forcePause: true);
        if (!_isBlackout) return; // User already woke during await!

        if (GetActiveSession() is { IsInitialized: true, IsDisposed: false } s)
        {
            s.LastBackgroundedUtc = DateTime.UtcNow;
            s.Control.Visibility = Visibility.Collapsed;
            ScheduleSessionSuspend(s, delayMs: 800);
        }

        UpdateSleepInhibitor();
        _overlay?.SetBlackout(true);
    }

    private void ExitBlackout()
    {
        if (!_isBlackout) return;
        _isBlackout = false;
        _overlay?.SetBlackout(false);
        UpdateSleepInhibitor();

        if (GetActiveSession() is { IsInitialized: true, IsDisposed: false } s)
        {
            CancelSessionSuspend(s);
            SetWebViewMemoryTarget(s.Control.CoreWebView2, low: false);
            try { if (s.Control.CoreWebView2?.IsSuspended == true) s.Control.CoreWebView2.Resume(); } catch { }
            s.Control.Visibility = Visibility.Visible;
            if (s.Control.CoreWebView2 != null) s.Control.CoreWebView2.IsMuted = false;
            if (s.QualityPrefDirty) _ = SyncSessionQualityPrefAsync(s);
        }
        else
        {
            // Defensively clear stream host & resume Home in case Memory Guard evicted the stream during blackout!
            ClearEvictedActiveStreamState();
            ResumeHomeIfSuspended();
            _homeWebView.Visibility = Visibility.Visible;
            SendToHome("streamMode", new { active = false });
            BroadcastSystemState();
        }

        UpdateEdgeSummonTimerState();
        RestoreWebViewFocus();
    }

    private async void ParkInTray()
    {
        if (_isParkedInTray) return;
        _isParkedInTray = true;
        _startParkedInTray = false;
        _streamSplashFailsafe.Stop();
        _streamLoadTimeoutTimer.Stop();
        StreamLoadingSplash.Visibility = Visibility.Collapsed;
        UpdateEdgeSummonTimerState();

        // Cancel pending sleep timer when parked quietly in tray
        if (_sleepDeadlineUtc.HasValue)
        {
            _sleepDeadlineUtc = null;
            _sleepOneMinuteWarned = false;
            _sleepTimerTick.Stop();
            _overlay?.UpdateSleepTimerLabel(0);
        }

        await BackgroundActiveStreamAsync(forcePause: true);
        if (!_isParkedInTray) return; // User already woke during await!

        DateTime bgUtc = DateTime.UtcNow;
        foreach (var s in _sessions.Values)
        {
            s.LastBackgroundedUtc = bgUtc;
            s.Control.Visibility = Visibility.Collapsed;
            if (s.IsInitialized && !s.IsDisposed) ScheduleSessionSuspend(s, delayMs: 600);
        }
        _homeWebView.Visibility = Visibility.Collapsed;
        ScheduleHomeSuspend();

        _overlay?.Hide();
        Hide();
        ShowInTaskbar = false;
        UpdateSleepInhibitor();

        // Restore msedgewebview2.exe default route while Aura TV is parked in tray (global audio stays untouched)
        AudioService.RestoreWebViewDefaultRouting(GetOwnedWebViewPids());

        // Trim host working set shortly after entering tray so parked footprint stays minimal
        _ = Task.Delay(1500).ContinueWith(_ =>
        {
            if (_isParkedInTray && !_isClosing) MemoryService.TrimHostWorkingSet(aggressiveGc: true);
        });

        _tray?.UpdateTooltip("Aura TV (Parked in Tray — click to open on TV)");
    }

    private void RestoreFromTray()
    {
        if (!_isParkedInTray) return;
        _isParkedInTray = false;

        if (!string.IsNullOrWhiteSpace(_settings.Current.PreferredAudioDeviceId))
            ApplyAppOnlyAudioRouting();

        ShowInTaskbar = true;
        ShowActivated = true;
        if (_needsTrayDisplayPlacement)
        {
            _needsTrayDisplayPlacement = false;
            var allMonitors = GetMonitorsCached(forceRefresh: true);
            _cachedCurrentMonitor = DisplayService.MoveWindowToDisplay(
                this,
                _pendingTrayTargetDev,
                _isFullscreen,
                _pendingTrayTargetPath,
                _pendingTrayTargetFriendly);
            _hasUpperMonitor = DisplayService.HasMonitorAbove(_cachedCurrentMonitor, allMonitors);
        }
        Show();
        DisplayService.BringToFront(this);
        _cachedCurrentMonitor = DisplayService.EnsureWindowOnVisibleMonitor(this, _isFullscreen) ?? _cachedCurrentMonitor;

        if (GetActiveSession() is { IsDisposed: false } s)
        {
            CancelSessionSuspend(s);
            if (s.IsInitialized && s.Control.CoreWebView2 != null)
            {
                SetWebViewMemoryTarget(s.Control.CoreWebView2, low: false);
                try { if (s.Control.CoreWebView2.IsSuspended) s.Control.CoreWebView2.Resume(); } catch { }
                s.Control.CoreWebView2.IsMuted = false;
                if (s.QualityPrefDirty) _ = SyncSessionQualityPrefAsync(s);
            }
            s.Control.Visibility = Visibility.Visible;
            ShowSession(s, showSplash: !s.IsInitialized);
        }
        else
        {
            // Defensively clear stream host & resume Home in case Memory Guard / Free Memory evicted the stream while parked!
            ClearEvictedActiveStreamState();
            ResumeHomeIfSuspended();
            _homeWebView.Visibility = Visibility.Visible;
            SendToHome("streamMode", new { active = false });
            _homeWebView.Focus();
        }

        UpdateSleepInhibitor();
        UpdateEdgeSummonTimerState();
        SyncOverlayBounds();
        _tray?.UpdateTooltip("Aura TV — Living-Room Streaming Hub");
        BroadcastSystemState();
    }

    private void SelectAudioOutputDevice(string deviceId, bool rememberPreferred = true)
    {
        string? normalized = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
        bool ok = AudioService.SetAppOutputDevice(normalized, GetOwnedWebViewPids());
        var fresh = AudioService.GetState(includeDevices: true);

        if (ok)
        {
            if (rememberPreferred)
            {
                _settings.Current.PreferredAudioDeviceId = normalized;
                _settings.Save();
            }
            _overlay?.ShowToast(normalized == null
                ? "Aura TV Audio: Following Windows Default"
                : $"Aura TV Audio Only: {fresh.DeviceName} (Global Windows sound unchanged)");
            if (_overlay?.IsControlCenterOpen == true)
                _overlay.UpdateControlCenterAudio(fresh, rebuildDeviceList: true);
        }
        else
        {
            _overlay?.ShowToast("Could not route app audio — opening Windows Volume Mixer");
            AudioService.OpenWindowsSoundSettings();
        }

        BroadcastSystemState();
    }

    private static bool IsLikelyAuthPopup(string uri, CoreWebView2WindowFeatures features)
    {
        if (features.HasSize && features.Width <= 760) return true;
        if (string.IsNullOrWhiteSpace(uri)) return true;
        string u = uri.ToLowerInvariant();
        return u.Contains("login") || u.Contains("signin") || u.Contains("sign-in") || u.Contains("auth") ||
               u.Contains("oauth") || u.Contains("sso") || u.Contains("idmsa.apple") || u.Contains("accounts.google") ||
               u.Contains("bellmedia") || u.Contains("rogers") || u.Contains("telus") || u.Contains("registerdisney");
    }

    private async void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!e.IsUserInitiated)
        {
            e.Handled = true;
            return;
        }

        var deferral = e.GetDeferral();
        e.Handled = true;
        AuthPopupWindow? popup = null;
        try
        {
            if (sender is not CoreWebView2 sourceCore) return;

            bool isAuth = IsLikelyAuthPopup(e.Uri, e.WindowFeatures);
            int w = e.WindowFeatures.HasSize ? (int)Math.Clamp(e.WindowFeatures.Width, 480, 1140) : (isAuth ? 580 : 1040);
            int h = e.WindowFeatures.HasSize ? (int)Math.Clamp(e.WindowFeatures.Height + 46, 540, 900) : (isAuth ? 740 : 760);

            _overlay?.HideStreamBarImmediately();

            Window popupOwner = _activeConnectWindow is { IsClosingOrClosed: false } ? _activeConnectWindow : this;
            popup = new AuthPopupWindow(w, h, isAuth ? "Secure Sign-In" : "External Page") { Owner = popupOwner };
            _openPopups.Add(popup);
            UpdateEdgeSummonTimerState();
            popup.Closed += (_, _) =>
            {
                _openPopups.Remove(popup);
                UpdateEdgeSummonTimerState();
                RestoreWebViewFocus();
            };
            popup.Show();

            await popup.PopupWebView.EnsureCoreWebView2Async(sourceCore.Environment);
            if (popup.IsClosingOrClosed) return;

            var popupCore = popup.PopupWebView.CoreWebView2;
            HardenWebViewSettings(popupCore, isHome: false);
            await ApplyCleanDesktopEdgeIdentityAsync(popupCore, _defaultUserAgent, _webViewVersion);
            if (popup.IsClosingOrClosed) return;
            popupCore.PermissionRequested += (_, pArgs) =>
            {
                pArgs.Handled = true;
                pArgs.State = pArgs.PermissionKind == CoreWebView2PermissionKind.Autoplay
                    ? CoreWebView2PermissionState.Allow
                    : CoreWebView2PermissionState.Default;
            };
            popupCore.NewWindowRequested += OnNewWindowRequested;
            popupCore.WindowCloseRequested += (_, _) => Dispatcher.BeginInvoke(() => { if (!popup.IsClosingOrClosed) popup.Close(); });
            popupCore.DocumentTitleChanged += (_, _) => popup.UpdateHeader(popupCore.DocumentTitle);
            popupCore.SourceChanged += (_, _) =>
            {
                if (Uri.TryCreate(popupCore.Source, UriKind.Absolute, out var u))
                    popup.UpdateHeader(u.Host);
            };

            e.NewWindow = popupCore;
        }
        catch
        {
            if (popup != null && !popup.IsClosingOrClosed)
            {
                try { popup.Close(); } catch { }
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void ToggleControlCenter()
    {
        if (!string.IsNullOrEmpty(_activeAppId))
        {
            if (_overlay == null) return;
            if (_overlay.IsControlCenterOpen)
            {
                _overlay.CloseControlCenter();
            }
            else
            {
                var audio = AudioService.GetState(includeDevices: true);
                var monitors = DisplayService.GetMonitors();
                var currentMon = DisplayService.GetCurrentWindowMonitor(this);
                _cachedCurrentMonitor = currentMon;
                var activeSession = GetActiveSession();
                double zoom = activeSession != null ? ComputeEffectiveZoom(activeSession) : _settings.Current.DefaultStreamZoom;
                _overlay.OpenControlCenter(audio, monitors, currentMon?.DeviceName, BuildSessionSummaries(), zoom, GetSleepTimerRemainingMinutes(), _network.Current);
                if (activeSession != null)
                    _overlay.UpdateVideoQuality(activeSession.VideoWidth, activeSession.VideoHeight, activeSession.HasActiveVideo, _settings.Current.PreferHighestQuality);
            }
        }
        else
        {
            BroadcastSystemState();
            SendToHome("toggleControlCenter", new { });
        }
    }

    private void MoveToDisplay(string deviceName, bool fullscreen)
    {
        _isFullscreen = fullscreen;
        _forcedFullscreenForVideo = false;

        var moved = DisplayService.MoveWindowToDisplay(this, deviceName, fullscreen);
        var allMons = DisplayService.GetMonitors();
        _cachedCurrentMonitor = moved;
        _hasUpperMonitor = DisplayService.HasMonitorAbove(moved, allMons);
        SyncOverlayBounds();
        Activate();

        if (moved != null)
        {
            _settings.Current.TargetDisplayDeviceName = moved.DeviceName;
            _settings.Current.TargetDisplayDevicePath = moved.MonitorDevicePath;
            _settings.Current.TargetDisplayFriendlyName = moved.FriendlyName;
            _settings.Current.LaunchFullscreen = fullscreen;
            _settings.Save();
            _overlay?.ShowToast($"Display: {moved.FriendlyName} ({moved.Width}×{moved.Height} · {moved.RefreshRateHz}Hz)");

            if (GetActiveSession() is { } s)
                _overlay?.UpdateStreamBarMetadata(s.Name, s.PageTitle, s.AccentColor, _sessions.Count, moved.FriendlyName);
        }

        BroadcastSystemState();
        RestoreWebViewFocus();
    }

    private void CycleToNextDisplay()
    {
        var monitors = DisplayService.GetMonitors();
        if (monitors.Count <= 1)
        {
            _overlay?.ShowToast("Only 1 display detected — connect your TV via HDMI to switch screens");
            return;
        }

        var current = DisplayService.GetCurrentWindowMonitor(this);
        int idx = current != null
            ? monitors.FindIndex(m => string.Equals(m.DeviceName, current.DeviceName, StringComparison.OrdinalIgnoreCase))
            : 0;
        var next = monitors[(idx + 1) % monitors.Count];
        MoveToDisplay(next.DeviceName, _isFullscreen);
    }

    private void ToggleFullscreen()
    {
        _forcedFullscreenForVideo = false;
        SetFullscreen(!_isFullscreen, persist: true);
    }

    private void SetFullscreen(bool fullscreen, bool persist = true)
    {
        _isFullscreen = fullscreen;
        var current = DisplayService.GetCurrentWindowMonitor(this);
        _cachedCurrentMonitor = DisplayService.MoveWindowToDisplay(this, current?.DeviceName, fullscreen);
        SyncOverlayBounds();

        if (persist)
        {
            _settings.Current.LaunchFullscreen = fullscreen;
            _settings.Save();
        }
        BroadcastSystemState();
        if (_overlay?.IsControlCenterOpen != true)
            RestoreWebViewFocus();
    }

    private void OpenConnectAccountWindow(string appId, string name, string launchUrl, string accentHex, bool autoLaunchAfter, bool isReconnect)
    {
        if (_webViewEnv == null || _isClosing) return;

        // Close any previous connect window cleanly before opening a new one
        if (_activeConnectWindow is { IsClosingOrClosed: false })
        {
            try { _activeConnectWindow.Close(); } catch { }
            _activeConnectWindow = null;
        }

        // Pause idle Aerial Screensaver while user completes 2FA / sign-in
        SendToHome("streamMode", new { active = true });

        string normalizedLaunch = NormalizeLaunchUrl(launchUrl);
        string loginUrl = AccountAuthVerifier.GetLoginUrl(appId, normalizedLaunch);
        var win = new ConnectAccountWindow(appId, name, loginUrl, accentHex, isReconnect, _webViewEnv, OnNewWindowRequested)
        {
            Owner = this
        };
        _activeConnectWindow = win;

        bool connectedSuccessfully = false;
        win.AccountConnected += (connectedId, connectedName) =>
        {
            connectedSuccessfully = true;
            Dispatcher.BeginInvoke(async () =>
            {
                if (_isClosing) return;
                _settings.MarkAccountConnected(connectedId);

                // Close any stale logged-out warm session so next launch opens fresh signed-in state!
                if (_sessions.ContainsKey(connectedId))
                    DisposeSessionInternal(connectedId);

                _overlay?.ShowToast($"✓ {connectedName} connected!");
                BroadcastSystemState();
                await CheckCookiesForKnownServicesAsync();
            });
        };

        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeConnectWindow, win))
                _activeConnectWindow = null;
            if (_isClosing) return;

            Dispatcher.BeginInvoke(async () =>
            {
                if (_isClosing) return;
                await CheckCookiesForKnownServicesAsync();
                if (connectedSuccessfully && autoLaunchAfter)
                {
                    bool isYouTube = string.Equals(appId, "youtube", StringComparison.OrdinalIgnoreCase);
                    bool useYtTv = isYouTube && _settings.Current.YoutubeTvMode;
                    await LaunchOrActivateAppAsync(appId, name, normalizedLaunch, accentHex, useYtTv, forceNavigate: true);
                }
                else
                {
                    if (string.IsNullOrEmpty(_activeAppId) && !_isBlackout)
                        SendToHome("streamMode", new { active = false });
                    RestoreWebViewFocus();
                }
            });
        };

        win.Show();
        win.Activate();
    }

    private async Task ReconcileLiveSessionAuthAsync(StreamSession session)
    {
        if (session.IsDisposed || !session.IsInitialized || session.Control.CoreWebView2 == null) return;
        try
        {
            string url = session.Control.CoreWebView2.Source ?? "";
            var cookies = await session.Control.CoreWebView2.CookieManager.GetCookiesAsync("");
            if (session.IsDisposed) return;

            bool wasVerified = _settings.Current.ConnectedAccountsUtc.ContainsKey(session.AppId);

            // If top-level frame lands on a login wall, treat session as signed-out regardless of stale/guest cookies (e.g. Netflix SecureNetflixId)
            if (AccountAuthVerifier.IsLoginWallUrl(session.AppId, url))
            {
                if (wasVerified)
                {
                    _settings.MarkAccountDisconnected(session.AppId);
                    BroadcastSystemState();
                }
                if (string.Equals(_activeAppId, session.AppId, StringComparison.OrdinalIgnoreCase))
                {
                    _overlay?.RevealStreamBar(autoHide: true);
                }
            }
            else if (AccountAuthVerifier.IsPostLoginAuthenticated(session.AppId, url, cookies))
            {
                if (!wasVerified)
                {
                    _settings.MarkAccountConnected(session.AppId);
                    BroadcastSystemState();
                }
            }
        }
        catch { }
    }

    private async Task CheckCookiesForKnownServicesAsync()
    {
        var homeCore = _homeWebView.CoreWebView2;
        if (homeCore == null) return;
        try
        {
            var allCookies = await homeCore.CookieManager.GetCookiesAsync("");
            var ids = AccountAuthVerifier.KnownServiceIds.Concat(_settings.Current.CustomApps.Select(c => c.Id)).Distinct(StringComparer.OrdinalIgnoreCase);
            var statuses = AccountAuthVerifier.EvaluateConnectedStatuses(allCookies, _settings.Current.ConnectedAccountsUtc, ids);
            SendToHome("cookieStatuses", statuses);
        }
        catch { }
    }

    private async Task CheckAndBroadcastCookieStatusesAsync(JsonElement payload)
    {
        var homeCore = _homeWebView.CoreWebView2;
        if (homeCore == null) return;
        try
        {
            var requestedIds = new List<string>();
            if (payload.ValueKind == JsonValueKind.Object &&
                payload.TryGetProperty("services", out var services) &&
                services.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in services.EnumerateArray())
                {
                    string id = GetStr(item, "id", "");
                    if (!string.IsNullOrEmpty(id)) requestedIds.Add(id);
                }
            }

            var allCookies = await homeCore.CookieManager.GetCookiesAsync("");
            var statuses = AccountAuthVerifier.EvaluateConnectedStatuses(allCookies, _settings.Current.ConnectedAccountsUtc, requestedIds);
            SendToHome("cookieStatuses", statuses);
        }
        catch { }
    }

    private static string ExtractRegistrableDomain(string host)
    {
        string[] parts = host.Trim().Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return host;
        string lastTwo = parts[^2] + "." + parts[^1];
        if (TwoLabelPublicSuffixes.Contains(lastTwo) && parts.Length >= 3)
            return parts[^3] + "." + lastTwo;
        return lastTwo;
    }

    private void CloseAllPopups()
    {
        foreach (var p in _openPopups.ToList())
        {
            if (!p.IsClosingOrClosed)
            {
                try { p.Close(); } catch { }
            }
        }
        _openPopups.Clear();
    }

    private async Task SignOutServiceAsync(string appId, string url, string name)
    {
        CloseAllPopups();
        _settings.MarkAccountDisconnected(appId);
        bool closedActive = !string.IsNullOrEmpty(appId) && _sessions.ContainsKey(appId);
        if (closedActive)
        {
            CloseSession(appId);
            await Task.Delay(150); // Allow closing renderer to finish flushing LevelDB/SQLite before wiping storage
        }

        var homeCore = _homeWebView.CoreWebView2;
        if (homeCore != null)
        {
            try
            {
                var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in AccountAuthVerifier.GetDomainsForService(appId))
                    domains.Add(d);

                var originsToClear = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    domains.Add(ExtractRegistrableDomain(uri.Host));
                    originsToClear.Add($"{uri.Scheme}://{uri.Authority}");
                }
                foreach (var d in domains)
                {
                    originsToClear.Add($"https://{d}");
                    if (!d.Contains('.') || d.Split('.').Length == 2)
                        originsToClear.Add($"https://www.{d}");
                }

                var cm = homeCore.CookieManager;
                var allCookies = await cm.GetCookiesAsync("");
                foreach (var c in allCookies)
                {
                    string dom = (c.Domain ?? "").TrimStart('.');
                    if (domains.Any(d => string.Equals(dom, d, StringComparison.OrdinalIgnoreCase) ||
                                         dom.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)))
                    {
                        cm.DeleteCookie(c);
                        if (!string.IsNullOrWhiteSpace(dom))
                            originsToClear.Add($"https://{dom}");
                    }
                }

                foreach (var origin in originsToClear)
                {
                    try
                    {
                        string cdpArgs = JsonSerializer.Serialize(new
                        {
                            origin,
                            storageTypes = "cookies,local_storage,indexeddb,cache_storage,service_workers"
                        });
                        await homeCore.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", cdpArgs);
                    }
                    catch { }
                }
            }
            catch { }
        }

        _overlay?.ShowToast($"Disconnected {name} (cookies & local storage cleared)");
        BroadcastSystemState();
        SendToHome("serviceSignedOut", new { appId });
    }

    private async Task SignOutAllServicesAsync()
    {
        CloseAllPopups();
        _settings.ClearAllConnectedAccounts();
        foreach (var id in _sessions.Keys.ToList())
            DisposeSessionInternal(id);
        await Task.Delay(150);

        try
        {
            var homeCore = _homeWebView.CoreWebView2;
            if (homeCore != null)
            {
                await homeCore.Profile.ClearBrowsingDataAsync(
                    CoreWebView2BrowsingDataKinds.Cookies |
                    CoreWebView2BrowsingDataKinds.LocalStorage |
                    CoreWebView2BrowsingDataKinds.IndexedDb |
                    CoreWebView2BrowsingDataKinds.CacheStorage |
                    CoreWebView2BrowsingDataKinds.AllSite);
            }
        }
        catch
        {
            try { _homeWebView.CoreWebView2?.CookieManager.DeleteAllCookies(); } catch { }
        }

        ReturnToHome();
        _overlay?.ShowToast("Signed out of all streaming services (all cookies & site data cleared)");
        BroadcastSystemState();
        SendToHome("cookieStatuses", new Dictionary<string, bool>());
    }

    private List<ActiveSessionSummary> BuildSessionSummaries()
    {
        return _sessions.Values
            .Where(s => !s.IsDisposed)
            .OrderByDescending(s => s.LastActivatedUtc)
            .Select(s => new ActiveSessionSummary
            {
                AppId = s.AppId,
                Name = s.Name,
                PageTitle = s.PageTitle,
                Url = s.CurrentUrl,
                AccentColor = s.AccentColor,
                IsCurrent = string.Equals(s.AppId, _activeAppId, StringComparison.OrdinalIgnoreCase)
            })
            .ToList();
    }

    private void BroadcastSystemState()
    {
        var monitors = GetMonitorsCached();
        var currentMon = DisplayService.GetCurrentWindowMonitor(this, monitors);
        _cachedCurrentMonitor = currentMon;
        _hasUpperMonitor = DisplayService.HasMonitorAbove(currentMon, monitors);
        var audio = AudioService.GetState(includeDevices: true);
        _cachedStartupEnabled ??= StartupService.IsEnabled();
        _settings.Current.LaunchAtStartup = _cachedStartupEnabled.Value;

        var v = Assembly.GetExecutingAssembly().GetName().Version;
        string appVer = v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.6.0";

        SendToHome("systemState", new
        {
            monitors,
            currentMonitor = currentMon,
            isFullscreen = _isFullscreen,
            audio,
            network = _network.Current,
            sleepTimerEndsAtUtc = _sleepDeadlineUtc?.ToString("O"),
            settings = _settings.Current,
            activeSessions = BuildSessionSummaries(),
            gamepadConnected = _gamepad.IsConnected,
            runtime = new
            {
                appVersion = appVer,
                webView2Version = _webViewVersion,
                profilePath = SettingsStore.WebViewProfilePath,
                drmEngine = "Microsoft Edge WebView2 (PlayReady + Widevine)"
            }
        });
    }

    private void BroadcastAudioState(AudioState audio) => SendToHome("audioState", audio);
    private void BroadcastSessionsOnly() => SendToHome("activeSessions", BuildSessionSummaries());

    private void SendToHome(string type, object payload)
    {
        if (!_homeReady && _homeWebView.CoreWebView2 == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var core = _homeWebView.CoreWebView2;
                // Do not wake suspended HomeWebView while user is watching a movie
                if (core == null || core.IsSuspended) return;
                string json = JsonSerializer.Serialize(new { type, payload }, JsonOpts);
                core.PostWebMessageAsJson(json);
            }
            catch { }
        });
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isClosing = true;
        _streamSplashFailsafe.Stop();
        _streamLoadTimeoutTimer.Stop();
        _bootWatchdogTimer.Stop();
        _memoryGuardTimer.Stop();
        _edgeSummonTimer.Stop();
        _sleepTimerTick.Stop();
        CancelHomeSuspend();
        _gamepad.Dispose();
        _network.Dispose();
        _tray?.Dispose();
        SleepService.SetKeepAwake(false);

        // Shut down WASAPI notification watchers and restore msedgewebview2.exe route BEFORE disposing WebView2!
        var liveWebViewPids = GetOwnedWebViewPids();
        AudioService.Shutdown();
        AudioService.RestoreWebViewDefaultRouting(liveWebViewPids);

        if (_activeConnectWindow is { IsClosingOrClosed: false })
        {
            try { _activeConnectWindow.Close(); } catch { }
            _activeConnectWindow = null;
        }
        CloseAllPopups();
        foreach (var id in _sessions.Keys.ToList())
            DisposeSessionInternal(id);

        try { _hwndSource?.RemoveHook(WndProcHook); } catch { }
        try { _overlay?.Close(); } catch { }
        try { _homeWebView.Dispose(); } catch { }
    }

    private static string GetStr(JsonElement el, string prop, string fallback) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;

    private static bool GetBool(JsonElement el, string prop, bool fallback) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) &&
        (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : fallback;

    private static int GetInt(JsonElement el, string prop, int fallback) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.TryGetInt32(out int i)
            ? i
            : fallback;

    // Zero-overhead Shadow-DOM & same-origin iframe media tracker, scoped play/pause, and debounced playback detector
    private const string StreamingBridgeScript = """
        (function() {
          if (window.__auraBridgeInstalled) return;
          window.__auraBridgeInstalled = true;

          let lastPlayedMedia = null;
          let toggleSeq = 0;
          let toggleBackupTimer = null;
          let playbackReporterFn = null;

          const trackedRoots = new Set();
          const trackedMedia = new Set();

          function clearPendingToggleBackup() {
            toggleSeq++;
            if (toggleBackupTimer) {
              window.clearTimeout(toggleBackupTimer);
              toggleBackupTimer = null;
            }
          }

          function mediaArea(m) {
            try {
              const r = m.getBoundingClientRect();
              return Math.max(0, r.width) * Math.max(0, r.height);
            } catch {
              return 0;
            }
          }

          function getComputedStyleSafe(el) {
            try {
              const win = (el && el.ownerDocument && el.ownerDocument.defaultView) || window;
              return win.getComputedStyle(el);
            } catch {
              return null;
            }
          }

          function isClickableControl(el, allowAutoHiddenHud) {
            if (!el || !el.isConnected) return false;
            try {
              const st = getComputedStyleSafe(el);
              if (!st || st.display === 'none') return false;
              if (!allowAutoHiddenHud && (st.visibility === 'hidden' || parseFloat(st.opacity || '1') < 0.02)) {
                return false;
              }
              const r = el.getBoundingClientRect();
              return r.width >= 8 && r.height >= 8;
            } catch {
              return false;
            }
          }

          function onMediaLifecycleEvent(ev) {
            try {
              const t = ev && ev.target;
              if (!t || (t.tagName !== 'VIDEO' && t.tagName !== 'AUDIO')) return;
              trackedMedia.add(t);

              if (ev.type === 'play' || ev.type === 'playing' || ev.type === 'pause' || ev.type === 'waiting' || ev.type === 'seeking') {
                clearPendingToggleBackup();
              }

              if (ev.type === 'play' || ev.type === 'playing') {
                if (t.tagName === 'VIDEO') {
                  const area = mediaArea(t);
                  if (area >= 10000 || !lastPlayedMedia || !lastPlayedMedia.isConnected || mediaArea(lastPlayedMedia) < 10000) {
                    lastPlayedMedia = t;
                  }
                } else if (!lastPlayedMedia || !lastPlayedMedia.isConnected || mediaArea(lastPlayedMedia) < 10000) {
                  lastPlayedMedia = t;
                }
              }

              if (playbackReporterFn) playbackReporterFn();
            } catch {}
          }

          function attachRootListeners(root) {
            if (!root || trackedRoots.has(root)) return;
            trackedRoots.add(root);
            try {
              root.addEventListener('play', onMediaLifecycleEvent, true);
              root.addEventListener('playing', onMediaLifecycleEvent, true);
              root.addEventListener('pause', onMediaLifecycleEvent, true);
              root.addEventListener('ended', onMediaLifecycleEvent, true);
              root.addEventListener('waiting', onMediaLifecycleEvent, true);
              root.addEventListener('seeking', onMediaLifecycleEvent, true);
              root.addEventListener('loadedmetadata', onMediaLifecycleEvent, true);
              root.addEventListener('resize', onMediaLifecycleEvent, true);
            } catch {}
          }

          // Hook attachShadow BEFORE page scripts run so Shadow-DOM players (Disney+, Apple TV+, Paramount+, Apple Music)
          // automatically report non-composed play/pause events with zero DOM-wide polling!
          try {
            const origAttachShadow = Element.prototype.attachShadow;
            if (typeof origAttachShadow === 'function') {
              Element.prototype.attachShadow = function(init) {
                const sr = origAttachShadow.call(this, init);
                try { attachRootListeners(sr); } catch {}
                return sr;
              };
            }
          } catch {}

          attachRootListeners(document);

          function collectFastMedia(out, seenMedia) {
            // 1. Prune and collect already-observed media (includes Shadow DOM & same-origin iframes)
            trackedMedia.forEach(function(m) {
              if (!m || !m.isConnected) {
                trackedMedia.delete(m);
                return;
              }
              if (!seenMedia.has(m)) {
                seenMedia.add(m);
                out.push(m);
              }
            });

            // 2. Fast tag-indexed scan across document, tracked open shadow roots, and same-origin iframes (NO querySelectorAll('*')!)
            const scanRoots = [];
            trackedRoots.forEach(function(r) {
              if (r !== document && r.host && !r.host.isConnected) {
                trackedRoots.delete(r);
                return;
              }
              scanRoots.push(r);
            });

            try {
              const frames = document.querySelectorAll('iframe');
              for (let i = 0; i < frames.length; i++) {
                try {
                  const doc = frames[i].contentDocument;
                  if (doc) {
                    attachRootListeners(doc);
                    scanRoots.push(doc);
                  }
                } catch {}
              }
            } catch {}

            for (let i = 0; i < scanRoots.length; i++) {
              try {
                const nodes = scanRoots[i].querySelectorAll('video, audio');
                for (let j = 0; j < nodes.length; j++) {
                  const m = nodes[j];
                  trackedMedia.add(m);
                  if (!seenMedia.has(m)) {
                    seenMedia.add(m);
                    out.push(m);
                  }
                }
              } catch {}
            }
          }

          function deepScanPreexistingRoots(root, visited) {
            if (!root || visited.has(root)) return;
            visited.add(root);
            attachRootListeners(root);
            try {
              const all = root.querySelectorAll('*');
              for (let i = 0; i < all.length; i++) {
                const el = all[i];
                if (el.shadowRoot) deepScanPreexistingRoots(el.shadowRoot, visited);
                if (el.tagName === 'IFRAME') {
                  try {
                    if (el.contentDocument) deepScanPreexistingRoots(el.contentDocument, visited);
                  } catch {}
                }
              }
            } catch {}
          }

          function hasMediaSource(m) {
            return Boolean(m && (m.readyState >= 1 || m.currentSrc || m.srcObject));
          }

          function pickPrimaryMedia(list) {
            // 1. Largest currently playing element (accurate on Pause, including 0x0 Widevine audio <video>!)
            const playing = list
              .filter(function(m) { return !m.paused && !m.ended; })
              .sort(function(a, b) { return mediaArea(b) - mediaArea(a); });
            if (playing.length > 0) return playing[0];

            const visibleLoadedVideos = list
              .filter(function(m) { return m.tagName === 'VIDEO' && mediaArea(m) >= 10000 && hasMediaSource(m); })
              .sort(function(a, b) {
                const rDiff = (b.readyState >= 2 ? 1 : 0) - (a.readyState >= 2 ? 1 : 0);
                if (rDiff !== 0) return rDiff;
                return mediaArea(b) - mediaArea(a);
              });

            // 2. Exact media element that was most recently playing (preserves 0x0 Spotify Widevine <video> audio too!)
            if (lastPlayedMedia && lastPlayedMedia.isConnected && hasMediaSource(lastPlayedMedia)) {
              if (mediaArea(lastPlayedMedia) >= 10000 || visibleLoadedVideos.length === 0) {
                return lastPlayedMedia;
              }
            }

            // 3. Largest visible loaded <video>
            if (visibleLoadedVideos.length > 0) return visibleLoadedVideos[0];

            // 4. Audio-only or hidden Widevine <video> audio streams (Spotify, Apple Music)
            const loadedAudioOrHidden = list.find(function(m) {
              return (m.tagName === 'AUDIO' && hasMediaSource(m)) ||
                     (m.tagName === 'VIDEO' && m.readyState >= 2 && Boolean(m.currentSrc || m.srcObject));
            });
            return loadedAudioOrHidden || null;
          }

          function findScopedButton(active, selectors, allowAutoHiddenHud) {
            const rootsToSearch = [];
            try {
              // Walk up from active media element to stay strictly inside its own player container (never unrelated SPA cards!)
              let cur = active;
              for (let depth = 0; cur && depth < 7; depth++) {
                if (cur.nodeType === 1 || cur.nodeType === 11) rootsToSearch.push(cur);
                cur = cur.parentNode || cur.host || null;
              }
              if (active && active.getRootNode) {
                const root = active.getRootNode();
                if (root && rootsToSearch.indexOf(root) === -1) rootsToSearch.push(root);
                if (root && root.host && rootsToSearch.indexOf(root.host) === -1) rootsToSearch.push(root.host);
              }
            } catch {}

            for (let r = 0; r < rootsToSearch.length; r++) {
              const scope = rootsToSearch[r];
              for (let i = 0; i < selectors.length; i++) {
                try {
                  const btn = scope.querySelector(selectors[i]);
                  if (btn && isClickableControl(btn, allowAutoHiddenHud)) return btn;
                } catch {}
              }
            }
            return null;
          }

          function findNativePlayerToggleButton(active, isCurrentlyPaused) {
            const host = (window.location && window.location.hostname || '').toLowerCase();

            // Spotify Web Player: strictly use the footer playback control (NEVER playlist card [data-testid="play-button"]!)
            if (host.indexOf('spotify.com') !== -1) {
              try {
                const btn = document.querySelector('[data-testid="control-button-playpause"]');
                if (btn && isClickableControl(btn, false)) return { button: btn, skipRawBackup: true };
              } catch {}
              return null;
            }

            // YouTube: strictly prefer #movie_player over inline hover previews / miniplayer
            if (host.indexOf('youtube.com') !== -1) {
              const scoped = findScopedButton(active, ['.ytp-play-button'], true);
              if (scoped) return { button: scoped, skipRawBackup: false };
              try {
                const mainBtn = document.querySelector('#movie_player .ytp-play-button');
                if (mainBtn && isClickableControl(mainBtn, true)) return { button: mainBtn, skipRawBackup: false };
              } catch {}
              return null;
            }

            // Netflix Cadmium player
            if (host.indexOf('netflix.com') !== -1) {
              const sel = isCurrentlyPaused
                ? ['[data-uia="control-play-pause-play"]', '[data-uia="control-play-pause-pause"]']
                : ['[data-uia="control-play-pause-pause"]', '[data-uia="control-play-pause-play"]'];
              const btn = findScopedButton(active, sel, true) || document.querySelector(sel[0]);
              if (btn && isClickableControl(btn, true)) return { button: btn, skipRawBackup: false };
              return null;
            }

            // Amazon Prime Video
            if (host.indexOf('primevideo.com') !== -1 || host.indexOf('amazon.') !== -1) {
              const btn = findScopedButton(active, ['.atvwebplayersdk-playpause-button'], true);
              if (btn) return { button: btn, skipRawBackup: false };
              return null;
            }

            // Disney+ (scoped strictly to the active video's player/shadow host!)
            if (host.indexOf('disneyplus.com') !== -1) {
              const sel = isCurrentlyPaused
                ? ['button.play-icon', '[data-testid="play-button"]', 'button.pause-icon']
                : ['button.pause-icon', '[data-testid="pause-button"]', 'button.play-icon'];
              const btn = findScopedButton(active, sel, true);
              if (btn) return { button: btn, skipRawBackup: false };
              return null;
            }

            // Generic embedded players (Video.js, Shaka, JW Player) strictly scoped to active's player container
            const generic = findScopedButton(
              active,
              ['.vjs-play-control', '.shaka-small-play-button', '.jw-icon-playback'],
              true
            );
            return generic ? { button: generic, skipRawBackup: false } : null;
          }

          window.__auraPauseAllVideos = function() {
            clearPendingToggleBackup();
            const list = [];
            collectFastMedia(list, new Set());
            list.forEach(function(m) { try { if (!m.paused) m.pause(); } catch {} });
          };

          window.__auraTogglePlayPause = function() {
            clearPendingToggleBackup();
            const mySeq = toggleSeq;

            const list = [];
            collectFastMedia(list, new Set());
            if (list.length === 0) {
              // One-time deep fallback in case a shadow root existed prior to script injection
              deepScanPreexistingRoots(document, new Set());
              collectFastMedia(list, new Set());
            }

            const active = pickPrimaryMedia(list);
            if (!active) {
              // No top-frame / same-origin media found — let host send trusted CDP Space (handles cross-origin iframes)
              return 'fallback-cdp';
            }

            const wasPaused = active.paused;
            lastPlayedMedia = active;

            const match = findNativePlayerToggleButton(active, wasPaused);
            if (match && match.button) {
              try {
                match.button.click();
                if (!match.skipRawBackup) {
                  toggleBackupTimer = window.setTimeout(function() {
                    toggleBackupTimer = null;
                    if (mySeq !== toggleSeq) return;
                    try {
                      if (active.isConnected && active.paused === wasPaused) {
                        if (wasPaused) {
                          const p = active.play();
                          if (p && typeof p.catch === 'function') p.catch(function() {});
                        } else {
                          active.pause();
                        }
                      }
                    } catch {}
                  }, 360);
                }
                return 'clicked-player';
              } catch {}
            }

            try {
              if (wasPaused) {
                const p = active.play();
                if (p && typeof p.catch === 'function') p.catch(function() {});
              } else {
                active.pause();
              }
              return 'media-toggled';
            } catch {
              return 'fallback-cdp';
            }
          };

          // Report full-viewport active video playback, live decoded resolution, AND enforce highest player quality
          // ONLY from the top frame (prevents ad/analytics iframes from clobbering playback/quality state!).
          if (window === window.top) {
            let preferHighest = window.__auraPreferHighestQuality !== false;
            let lastPostedPlaying = null;
            let pauseDebounceTimer = null;
            let lastQualityKey = '';
            let inCinemaBox = false;
            let ytAppliedVideoId = '';
            let ytAppliedLevel = '';
            let ytManualOverrideVideoId = '';
            let vjsAppliedSig = new WeakMap();
            let vjsAnyModified = false;

            const hostLower = (window.location && window.location.hostname || '').toLowerCase();

            function patchHlsDefaultConfig() {
              if (!preferHighest) return;
              try {
                if (window.Hls && window.Hls.DefaultConfig) {
                  window.Hls.DefaultConfig.capLevelToPlayerSize = false;
                  if (!window.Hls.DefaultConfig.abrEwmaDefaultEstimate || window.Hls.DefaultConfig.abrEwmaDefaultEstimate < 50000000) {
                    window.Hls.DefaultConfig.abrEwmaDefaultEstimate = 50000000;
                  }
                }
              } catch {}
            }

            function seedTwitchHighestQuality(force) {
              if (hostLower.indexOf('twitch.tv') === -1) return { changed: false, alreadyChunked: false };
              try {
                const raw = window.localStorage.getItem('video-quality');
                let currentDefault = '';
                if (raw) {
                  try { currentDefault = (JSON.parse(raw) || {}).default || ''; } catch {}
                }
                if (currentDefault === 'chunked') {
                  return { changed: false, alreadyChunked: true };
                }
                const shouldWrite = Boolean(force) || !currentDefault || currentDefault === 'auto';
                if (shouldWrite) {
                  window.localStorage.setItem('video-quality', JSON.stringify({ default: 'chunked' }));
                  return { changed: true, alreadyChunked: false };
                }
              } catch {}
              return { changed: false, alreadyChunked: false };
            }

            // Pre-seed Twitch to Source ("chunked") & patch HLS defaults BEFORE players initialize
            if (preferHighest) {
              seedTwitchHighestQuality(false);
              patchHlsDefaultConfig();
              document.addEventListener('DOMContentLoaded', patchHlsDefaultConfig, { once: true });
            }

            // Respect manual user quality picks strictly inside YouTube's quality menu (NOT captions/speed/audio!)
            if (hostLower.indexOf('youtube.com') !== -1) {
              document.addEventListener('click', function(ev) {
                try {
                  const target = ev && ev.target;
                  if (target && target.closest && target.closest('.ytp-quality-menu')) {
                    const p = document.getElementById('movie_player') || document.querySelector('.html5-video-player');
                    const vid = (p && typeof p.getVideoData === 'function' && p.getVideoData() && p.getVideoData().video_id) || window.location.href;
                    ytManualOverrideVideoId = vid;
                  }
                } catch {}
              }, true);
              window.addEventListener('yt-navigate-finish', function() {
                ytAppliedVideoId = '';
                ytAppliedLevel = '';
                ytManualOverrideVideoId = '';
                if (preferHighest) {
                  window.setTimeout(function() { maximizePlayerQuality(false); }, 650);
                }
              });
            }

            function formatYoutubeLabel(level) {
              const map = {
                highres: '4K+ Original',
                hd2160: '2160p (4K UHD)',
                hd1440: '1440p QHD',
                hd1080: '1080p HD',
                hd720: '720p HD',
                large: '480p',
                medium: '360p'
              };
              return map[level] || level;
            }

            function getBestDecodedVideo(list) {
              const vw = Math.max(window.innerWidth || 1, 1);
              const vh = Math.max(window.innerHeight || 1, 1);
              let best = null;
              let bestScore = -1;
              let fullViewportPlaying = false;
              let cinemaEnterCandidate = false;
              let cinemaKeepCandidate = false;

              for (let i = 0; i < list.length; i++) {
                const m = list[i];
                if (m.tagName !== 'VIDEO') continue;
                const r = m.getBoundingClientRect();
                // Clip strictly to the visible viewport so scrolled-off hero trailers never count!
                const visW = Math.max(0, Math.min(r.right, vw) - Math.max(r.left, 0));
                const visH = Math.max(0, Math.min(r.bottom, vh) - Math.max(r.top, 0));
                const hasLoaded = m.readyState >= 1 || m.videoWidth >= 320;

                // Cinema full-viewport zoom mode with wide hysteresis (enter >= 84%w x 76%h unmuted; exit < 52%w || < 45%h)
                // Mathematically prevents 1.4x -> 1.0x zoom oscillation and ignores muted browse-menu hero trailers!
                if (hasLoaded) {
                  if (!m.muted && visW >= vw * 0.84 && visH >= vh * 0.76) {
                    cinemaEnterCandidate = true;
                  }
                  if (visW >= vw * 0.52 && visH >= vh * 0.45) {
                    cinemaKeepCandidate = true;
                  }
                }

                // Hide TopHoverZone escape pill only during unmuted active full-viewport playback (not muted browse trailers!)
                if (!m.muted && !m.paused && !m.ended && m.readyState >= 2 && visW >= vw * 0.62 && visH >= vh * 0.56) {
                  fullViewportPlaying = true;
                }

                if (visW >= vw * 0.38 && visH >= vh * 0.32 && m.videoWidth >= 320 && m.videoHeight >= 180) {
                  const score = (m.paused ? 0 : 10000000) + (m.muted ? 0 : 2000000) + (visW * visH) + (m.videoWidth * m.videoHeight * 0.1);
                  if (score > bestScore) {
                    bestScore = score;
                    best = m;
                  }
                }
              }

              if (!inCinemaBox && cinemaEnterCandidate) {
                inCinemaBox = true;
              } else if (inCinemaBox && !cinemaKeepCandidate) {
                inCinemaBox = false;
              }

              return {
                fullViewportPlaying: fullViewportPlaying,
                hasFullViewportVideo: inCinemaBox,
                width: best ? (best.videoWidth || 0) : 0,
                height: best ? (best.videoHeight || 0) : 0,
                hasVideo: Boolean(best)
              };
            }

            function maximizePlayerQuality(forceManual) {
              const list = [];
              collectFastMedia(list, new Set());
              const info = getBestDecodedVideo(list);
              if (!preferHighest && !forceManual) {
                return { applied: false, detail: '', width: info.width, height: info.height };
              }

              // 1. YouTube (#movie_player & Leanback TV player): lock range to top available resolution (skip during ads!)
              if (hostLower.indexOf('youtube.com') !== -1) {
                try {
                  const p = document.getElementById('movie_player') || document.querySelector('.html5-video-player');
                  const isAd = Boolean(p && p.classList && (p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting')));
                  if (p && !isAd && typeof p.getAvailableQualityLevels === 'function') {
                    const vid = (typeof p.getVideoData === 'function' && p.getVideoData() && p.getVideoData().video_id) || window.location.href;
                    if (forceManual) {
                      ytManualOverrideVideoId = '';
                      ytAppliedVideoId = '';
                      ytAppliedLevel = '';
                    }
                    if (!forceManual && ytManualOverrideVideoId === vid) {
                      return { applied: false, detail: '', width: info.width, height: info.height };
                    }
                    const rawLevels = p.getAvailableQualityLevels() || [];
                    const levels = rawLevels.filter(function(q) { return q && q !== 'auto' && q !== 'unknown'; });
                    if (levels.length > 0) {
                      const best = levels[0];
                      if (forceManual || ytAppliedVideoId !== vid || ytAppliedLevel !== best) {
                        if (typeof p.setPlaybackQualityRange === 'function') p.setPlaybackQualityRange(best, best);
                        if (typeof p.setPlaybackQuality === 'function') p.setPlaybackQuality(best);
                        ytAppliedVideoId = vid;
                        ytAppliedLevel = best;
                        return {
                          applied: true,
                          detail: 'YouTube locked to ' + formatYoutubeLabel(best),
                          width: info.width,
                          height: info.height
                        };
                      }
                    }
                  }
                } catch {}
              }

              // 2. Twitch: prefer Source ("chunked") quality
              if (hostLower.indexOf('twitch.tv') !== -1) {
                const res = seedTwitchHighestQuality(forceManual);
                if (forceManual) {
                  return {
                    applied: res.changed || res.alreadyChunked,
                    detail: res.changed && info.hasVideo
                      ? 'Twitch Source saved — press Reload (↻) if current stream is below Source'
                      : 'Twitch Source (Highest) active',
                    width: info.width,
                    height: info.height
                  };
                }
              }

              // 3. Global HLS.js default config
              patchHlsDefaultConfig();

              // 4. Video.js / VHS exposed players: apply ONCE per (player, source, level-set) so manual picks & ABR failover are respected!
              try {
                if (window.videojs && typeof window.videojs.getAllPlayers === 'function') {
                  const players = window.videojs.getAllPlayers() || [];
                  let appliedLabel = '';
                  for (let i = 0; i < players.length; i++) {
                    const vp = players[i];
                    if (!vp || typeof vp.qualityLevels !== 'function') continue;
                    const ql = vp.qualityLevels();
                    if (!ql || ql.length <= 1) continue;

                    let maxH = 0;
                    let maxB = 0;
                    for (let j = 0; j < ql.length; j++) {
                      if ((ql[j].height || 0) > maxH) maxH = ql[j].height;
                      if ((ql[j].bitrate || 0) > maxB) maxB = ql[j].bitrate;
                    }
                    if (maxH <= 0 && maxB <= 0) continue;

                    const srcStr = typeof vp.currentSrc === 'function' ? (vp.currentSrc() || '') : '';
                    const sig = srcStr + '|' + ql.length + '|' + maxH + '|' + maxB;
                    if (!forceManual && vjsAppliedSig.get(vp) === sig) continue;

                    for (let j = 0; j < ql.length; j++) {
                      const want = maxH > 0 ? (ql[j].height >= maxH) : (ql[j].bitrate >= maxB);
                      if (ql[j].enabled !== want) ql[j].enabled = want;
                    }
                    vjsAppliedSig.set(vp, sig);
                    vjsAnyModified = true;
                    appliedLabel = maxH > 0 ? ('Player locked to ' + maxH + 'p') : 'Player locked to max bitrate';
                  }
                  if (appliedLabel) {
                    return { applied: true, detail: appliedLabel, width: info.width, height: info.height };
                  }
                }
              } catch {}

              return { applied: false, detail: '', width: info.width, height: info.height };
            }

            window.__auraSetPreferHighestQuality = function(enabled) {
              preferHighest = Boolean(enabled);
              window.__auraPreferHighestQuality = preferHighest;
              if (preferHighest) {
                ytAppliedVideoId = '';
                ytAppliedLevel = '';
                vjsAppliedSig = new WeakMap();
                seedTwitchHighestQuality(false);
                patchHlsDefaultConfig();
                maximizePlayerQuality(false);
              } else {
                // Release YouTube quality lock back to Auto ABR
                if (hostLower.indexOf('youtube.com') !== -1) {
                  try {
                    const p = document.getElementById('movie_player') || document.querySelector('.html5-video-player');
                    if (p && typeof p.getAvailableQualityLevels === 'function') {
                      const levels = (p.getAvailableQualityLevels() || []).filter(function(q) { return q && q !== 'auto'; });
                      if (levels.length > 0 && typeof p.setPlaybackQualityRange === 'function') {
                        p.setPlaybackQualityRange(levels[levels.length - 1], levels[0]);
                      }
                      if (typeof p.setPlaybackQuality === 'function') p.setPlaybackQuality('auto');
                    }
                  } catch {}
                }
                // Release Twitch forced chunked key back to Auto
                if (hostLower.indexOf('twitch.tv') !== -1) {
                  try {
                    const raw = window.localStorage.getItem('video-quality');
                    if (raw && raw.indexOf('chunked') !== -1) {
                      window.localStorage.setItem('video-quality', JSON.stringify({ default: 'auto' }));
                    }
                  } catch {}
                }
                // Re-enable all Video.js quality levels cleanly
                if (vjsAnyModified) {
                  vjsAnyModified = false;
                  vjsAppliedSig = new WeakMap();
                  try {
                    if (window.videojs && typeof window.videojs.getAllPlayers === 'function') {
                      const players = window.videojs.getAllPlayers() || [];
                      for (let i = 0; i < players.length; i++) {
                        const ql = players[i] && typeof players[i].qualityLevels === 'function' ? players[i].qualityLevels() : null;
                        if (ql) {
                          for (let j = 0; j < ql.length; j++) {
                            if (!ql[j].enabled) ql[j].enabled = true;
                          }
                        }
                      }
                    }
                  } catch {}
                }
              }
            };

            window.__auraMaximizeQuality = function(forceManual) {
              return maximizePlayerQuality(Boolean(forceManual));
            };

            function postPlaying(val) {
              if (val === lastPostedPlaying) return;
              lastPostedPlaying = val;
              if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {
                window.chrome.webview.postMessage({ type: 'auraVideoPlayback', playing: val });
              }
            }

            function postQuality(info) {
              const key = (info.hasVideo ? '1' : '0') + ':' + (info.hasFullViewportVideo ? '1' : '0') + ':' + info.width + 'x' + info.height;
              if (key === lastQualityKey) return;
              lastQualityKey = key;
              if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {
                window.chrome.webview.postMessage({
                  type: 'auraVideoQuality',
                  hasVideo: info.hasVideo,
                  hasFullViewportVideo: info.hasFullViewportVideo,
                  width: info.width,
                  height: info.height
                });
              }
            }

            function reportPlaybackState() {
              try {
                const list = [];
                collectFastMedia(list, new Set());
                const info = getBestDecodedVideo(list);
                postQuality(info);

                if (preferHighest && info.hasVideo) {
                  maximizePlayerQuality(false);
                }

                if (info.fullViewportPlaying) {
                  if (pauseDebounceTimer) {
                    window.clearTimeout(pauseDebounceTimer);
                    pauseDebounceTimer = null;
                  }
                  postPlaying(true);
                } else if (lastPostedPlaying === true) {
                  if (!pauseDebounceTimer) {
                    pauseDebounceTimer = window.setTimeout(function() {
                      pauseDebounceTimer = null;
                      const reList = [];
                      collectFastMedia(reList, new Set());
                      const reInfo = getBestDecodedVideo(reList);
                      postQuality(reInfo);
                      if (!reInfo.fullViewportPlaying) postPlaying(false);
                    }, 1500);
                  }
                } else if (lastPostedPlaying === null) {
                  postPlaying(false);
                }
              } catch {}
            }

            playbackReporterFn = reportPlaybackState;
            window.setInterval(reportPlaybackState, 1200);
          }
        })();
        """;
}
