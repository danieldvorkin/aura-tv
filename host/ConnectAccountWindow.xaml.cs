using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AuraTV.Services;
using Microsoft.Web.WebView2.Core;

namespace AuraTV;

public partial class ConnectAccountWindow : Window
{
    private readonly string _appId;
    private readonly string _serviceName;
    private readonly string _loginUrl;
    private readonly bool _isReconnect;
    private readonly CoreWebView2Environment _env;
    private readonly Action<object?, CoreWebView2NewWindowRequestedEventArgs> _newWindowHandler;
    private readonly DispatcherTimer _verifyTimer;
    private readonly DispatcherTimer _autoCloseTimer;

    private bool _hasFinishedInitialLoad;
    private bool _sawLoginWall;
    private bool _suppressImmediateAutoClose;
    private bool _verifying;
    private bool _verified;

    public bool IsClosingOrClosed { get; private set; }
    public bool ConnectionVerified => _verified;
    public string AppId => _appId;
    public string ServiceName => _serviceName;

    public event Action<string, string>? AccountConnected;

    public ConnectAccountWindow(
        string appId,
        string serviceName,
        string loginUrl,
        string accentHex,
        bool isReconnect,
        CoreWebView2Environment env,
        Action<object?, CoreWebView2NewWindowRequestedEventArgs> newWindowHandler)
    {
        _appId = appId;
        _serviceName = serviceName;
        _loginUrl = loginUrl;
        _isReconnect = isReconnect;
        _suppressImmediateAutoClose = isReconnect;
        _env = env;
        _newWindowHandler = newWindowHandler;

        InitializeComponent();
        Title = $"{(isReconnect ? "Reconnect" : "Connect")} {serviceName} — Aura TV";
        HeaderTitleText.Text = $"{(isReconnect ? "Reconnect" : "Connect")} {serviceName}";
        try
        {
            ServiceDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(accentHex)!;
        }
        catch
        {
            ServiceDot.Fill = new SolidColorBrush(Color.FromRgb(56, 189, 248));
        }

        _verifyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _verifyTimer.Tick += async (_, _) => await CheckAutoVerifiedAsync();

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1150) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            if (!IsClosingOrClosed) Close();
        };

        SourceInitialized += (_, _) =>
        {
            if (Owner != null)
                DisplayService.CenterOwnedWindowOnMonitor(Owner, this, 1040, 780);
        };

        Loaded += ConnectAccountWindow_Loaded;
        Closing += (_, _) =>
        {
            IsClosingOrClosed = true;
            _verifyTimer.Stop();
            _autoCloseTimer.Stop();
        };
        Closed += (_, _) =>
        {
            IsClosingOrClosed = true;
            _verifyTimer.Stop();
            _autoCloseTimer.Stop();
            try { ConnectWebView.Dispose(); } catch { }
        };
    }

    private async void ConnectAccountWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await ConnectWebView.EnsureCoreWebView2Async(_env);
            if (IsClosingOrClosed) return;

            var core = ConnectWebView.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;   // Allow right-click Paste & Password Managers
            core.Settings.AreBrowserAcceleratorKeysEnabled = true; // Allow Ctrl+C / Ctrl+V / Ctrl+A
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            try { core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark; } catch { }

            core.DownloadStarting += (_, args) => { args.Cancel = true; args.Handled = true; };
            await MainWindow.ApplyCleanDesktopEdgeIdentityAsync(core, core.Settings.UserAgent, _env.BrowserVersionString);
            if (IsClosingOrClosed) return;
            core.ScriptDialogOpening += (_, args) =>
            {
                if (args.Kind == CoreWebView2ScriptDialogKind.Beforeunload) args.Accept();
            };
            core.PermissionRequested += (_, args) =>
            {
                args.Handled = true;
                args.State = args.PermissionKind == CoreWebView2PermissionKind.Autoplay
                    ? CoreWebView2PermissionState.Allow
                    : CoreWebView2PermissionState.Default;
            };
            core.NewWindowRequested += (s, args) => _newWindowHandler(s, args);

            core.SourceChanged += (_, _) =>
            {
                if (IsClosingOrClosed) return;
                try
                {
                    string src = core.Source ?? "";
                    UpdateUrlDisplay(src);
                    if (AccountAuthVerifier.IsLoginWallUrl(_appId, src))
                        _sawLoginWall = true;
                }
                catch { }
            };

            core.HistoryChanged += async (_, _) =>
            {
                if (IsClosingOrClosed) return;
                try
                {
                    string src = core.Source ?? "";
                    UpdateUrlDisplay(src);
                    if (AccountAuthVerifier.IsLoginWallUrl(_appId, src))
                        _sawLoginWall = true;
                    await CheckAutoVerifiedAsync();
                }
                catch { }
            };

            core.NavigationCompleted += async (_, args) =>
            {
                if (IsClosingOrClosed) return;
                try
                {
                    string src = core.Source ?? "";
                    bool firstLoad = !_hasFinishedInitialLoad;
                    _hasFinishedInitialLoad = true;
                    DoneBtn.IsEnabled = true;
                    UpdateUrlDisplay(src);

                    if (AccountAuthVerifier.IsLoginWallUrl(_appId, src))
                        _sawLoginWall = true;

                    if (args.IsSuccess)
                    {
                        if (firstLoad && _isReconnect)
                        {
                            // In explicit Reconnect mode, let user sign out / switch accounts instead of auto-closing immediately
                            StatusPillText.Text = "Switch account or Save";
                            HelperText.Text = $"Sign out to switch accounts on {_serviceName}, or click \"I'm Signed In — Save\" when ready.";
                        }
                        await CheckAutoVerifiedAsync();
                    }
                }
                catch { }
            };

            UpdateUrlDisplay(_loginUrl);
            core.Navigate(_loginUrl);
            _verifyTimer.Start();
            ConnectWebView.Focus();
        }
        catch (Exception ex)
        {
            if (!IsClosingOrClosed)
                HelperText.Text = $"Could not initialize sign-in view: {ex.Message}";
        }
    }

    private void UpdateUrlDisplay(string? rawUrl)
    {
        if (IsClosingOrClosed || string.IsNullOrWhiteSpace(rawUrl)) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (IsClosingOrClosed) return;
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
                DomainText.Text = uri.Host + (uri.AbsolutePath.Length > 1 ? uri.AbsolutePath : "");
            else
                DomainText.Text = rawUrl;
        });
    }

    private async Task CheckAutoVerifiedAsync()
    {
        if (IsClosingOrClosed || _verified || _verifying || !_hasFinishedInitialLoad) return;
        var core = ConnectWebView.CoreWebView2;
        if (core == null) return;

        // In Reconnect mode, suppress auto-close until the user actually visits a login wall first
        if (_suppressImmediateAutoClose && !_sawLoginWall) return;

        _verifying = true;
        try
        {
            string url = core.Source ?? "";
            var cookies = await core.CookieManager.GetCookiesAsync("");
            if (IsClosingOrClosed || _verified) return;

            if (AccountAuthVerifier.IsPostLoginAuthenticated(_appId, url, cookies))
            {
                MarkVerifiedAndClose(autoDetected: true);
            }
        }
        catch { }
        finally
        {
            _verifying = false;
        }
    }

    private void MarkVerifiedAndClose(bool autoDetected)
    {
        if (_verified || IsClosingOrClosed) return;
        _verified = true;
        _verifyTimer.Stop();

        Dispatcher.BeginInvoke(() =>
        {
            if (IsClosingOrClosed) return;
            StatusPill.Background = new SolidColorBrush(Color.FromArgb(56, 34, 197, 94));
            StatusPill.BorderBrush = new SolidColorBrush(Color.FromArgb(145, 74, 222, 128));
            StatusPillText.Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172));
            StatusPillText.Text = "✓  Connected!";
            HelperText.Text = autoDetected
                ? $"Verified your {_serviceName} sign-in! Returning to Aura TV…"
                : $"Saved your {_serviceName} connection! Returning to Aura TV…";
            DoneBtn.IsEnabled = false;
            CancelBtn.IsEnabled = false;

            AccountConnected?.Invoke(_appId, _serviceName);
            _autoCloseTimer.Start();
        });
    }

    private async void DoneBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_verified || _verifying || IsClosingOrClosed || !_hasFinishedInitialLoad) return;
        var core = ConnectWebView.CoreWebView2;
        if (core == null) return;

        _verifying = true;
        try
        {
            string url = core.Source ?? "";
            var cookies = await core.CookieManager.GetCookiesAsync("");
            if (IsClosingOrClosed || _verified) return;

            bool onLoginWall = AccountAuthVerifier.IsLoginWallUrl(_appId, url);
            bool requiresStrict = AccountAuthVerifier.RequiresStrictCookie(_appId);
            bool hasStrict = AccountAuthVerifier.HasValidStrictCookie(_appId, cookies);

            if (onLoginWall)
            {
                StatusPillText.Text = "Still on login page";
                HelperText.Text = $"It looks like {_serviceName} is still on its sign-in screen. Complete sign-in first, or click Cancel.";
                return;
            }

            if (requiresStrict && !hasStrict)
            {
                StatusPillText.Text = "Not signed in yet";
                HelperText.Text = $"No active {_serviceName} sign-in session detected yet. Please sign in below first, or click Cancel.";
                return;
            }

            MarkVerifiedAndClose(autoDetected: false);
        }
        catch { }
        finally
        {
            _verifying = false;
        }
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ConnectWebView.CoreWebView2?.CanGoBack == true)
            ConnectWebView.CoreWebView2.GoBack();
    }

    private void ReloadBtn_Click(object sender, RoutedEventArgs e) => ConnectWebView.CoreWebView2?.Reload();
    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();
}
