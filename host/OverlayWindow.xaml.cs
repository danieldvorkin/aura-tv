using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AuraTV.Services;

namespace AuraTV;

public sealed class ActiveSessionSummary
{
    public string AppId { get; set; } = "";
    public string Name { get; set; } = "";
    public string PageTitle { get; set; } = "";
    public string Url { get; set; } = "";
    public string AccentColor { get; set; } = "#38BDF8";
    public bool IsCurrent { get; set; }
}

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _barHideTimer;
    private readonly DispatcherTimer _volumeHideTimer;
    private readonly DispatcherTimer _toastHideTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _blackoutHintTimer;
    private readonly DispatcherTimer _sliderThrottleTimer;

    private bool _inStreamMode;
    private bool _isVideoFullscreen;
    private bool _isFullViewportVideoPlaying;
    private bool _suppressVolumeEvent = true;
    private bool _isPointerOnBar;
    private bool _isPointerOnEscapePill;
    private bool _streamBarAutoHide = true;
    private int _pendingSliderVol = -1;
    private int _lastSentSliderVol = -1;

    public event Action? ReturnHomeRequested;
    public event Action? NavigateBackRequested;
    public event Action? ReloadRequested;
    public event Action? BookmarkUpNextRequested;
    public event Action? CloseCurrentStreamRequested;
    public event Action? OpenAppSwitcherRequested;
    public event Action? CycleDisplayRequested;
    public event Action? ToggleFullscreenRequested;
    public event Action? OpenControlCenterRequested;
    public event Action? BlackoutRequested;
    public event Action? WakeFromBlackoutRequested;
    public event Action? ParkInTrayRequested;
    public event Action? ExitAppRequested;
    public event Action<string>? SelectDisplayRequested;
    public event Action<string>? SelectAudioDeviceRequested;
    public event Action? OpenWindowsSoundRequested;
    public event Action<string>? SwitchSessionRequested;
    public event Action<string>? CloseSessionRequested;
    public event Action<int>? VolumeChangedRequested;
    public event Action? ToggleMuteRequested;
    public event Action<double>? ZoomDeltaRequested;
    public event Action? ZoomResetRequested;
    public event Action? MaximizeQualityRequested;
    public event Action<int>? SleepTimerMinutesRequested;
    public event Action? RestoreFocusRequested;
    public event Action<KeyEventArgs>? GlobalKeyForwarded;

    private bool SuppressIdleEscapePill => _isVideoFullscreen || _isFullViewportVideoPlaying;

    public bool IsControlCenterOpen => ControlCenterBackdrop.Visibility == Visibility.Visible;
    public bool IsBlackoutActive => BlackoutCurtain.Visibility == Visibility.Visible;
    public bool IsStreamBarVisible => StreamTopBar.Visibility == Visibility.Visible;
    public bool IsEscapePillVisible => TopHoverZone.Visibility == Visibility.Visible;
    public bool IsStreamBarAutoHide => _streamBarAutoHide;
    public bool IsPointerOnBar => _isPointerOnBar;
    public bool IsPointerOnEscapePill => _isPointerOnEscapePill;

    public OverlayWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) => SyncNoActivateStyle();
        PreviewKeyDown += OverlayWindow_PreviewKeyDown;
        Closed += (_, _) =>
        {
            _barHideTimer?.Stop();
            _volumeHideTimer?.Stop();
            _toastHideTimer?.Stop();
            _clockTimer?.Stop();
            _blackoutHintTimer?.Stop();
            _sliderThrottleTimer?.Stop();
        };

        _barHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _barHideTimer.Tick += (_, _) =>
        {
            _barHideTimer.Stop();
            if (!_isPointerOnBar && !IsControlCenterOpen)
            {
                bool wasActive = IsActive;
                StreamTopBar.Visibility = Visibility.Collapsed;
                SyncIdleEscapePill();
                UpdateOverlayWindowVisibility();
                if (wasActive) RestoreFocusRequested?.Invoke();
            }
        };

        _sliderThrottleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _sliderThrottleTimer.Tick += (_, _) =>
        {
            _sliderThrottleTimer.Stop();
            if (_pendingSliderVol >= 0 && _pendingSliderVol != _lastSentSliderVol)
            {
                _lastSentSliderVol = _pendingSliderVol;
                VolumeChangedRequested?.Invoke(_pendingSliderVol);
            }
        };

        _volumeHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.0) };
        _volumeHideTimer.Tick += (_, _) =>
        {
            _volumeHideTimer.Stop();
            VolumeHud.Visibility = Visibility.Collapsed;
            UpdateOverlayWindowVisibility();
        };

        _toastHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastHideTimer.Tick += (_, _) =>
        {
            _toastHideTimer.Stop();
            ToastBanner.Visibility = Visibility.Collapsed;
            UpdateOverlayWindowVisibility();
        };

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _clockTimer.Tick += (_, _) => UpdateClock();

        _blackoutHintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _blackoutHintTimer.Tick += (_, _) =>
        {
            _blackoutHintTimer.Stop();
            BlackoutHint.Visibility = Visibility.Collapsed;
        };

        _suppressVolumeEvent = false;
    }

    private void OverlayWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IsBlackoutActive)
        {
            e.Handled = true;
            SetBlackout(false);
            WakeFromBlackoutRequested?.Invoke();
            return;
        }

        if (IsControlCenterOpen && e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseControlCenter();
            return;
        }

        GlobalKeyForwarded?.Invoke(e);
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        DrawerClockText.Text = now.ToString("h:mm");
        DrawerDateText.Text = now.ToString("dddd, MMMM d");
    }

    private bool HasAnyVisibleUi() =>
        TopHoverZone.Visibility == Visibility.Visible ||
        StreamTopBar.Visibility == Visibility.Visible ||
        ControlCenterBackdrop.Visibility == Visibility.Visible ||
        BlackoutCurtain.Visibility == Visibility.Visible ||
        VolumeHud.Visibility == Visibility.Visible ||
        ToastBanner.Visibility == Visibility.Visible;

    private void SyncNoActivateStyle()
    {
        // Keep WS_EX_NOACTIVATE enabled unless a modal keyboard/gamepad overlay (Control Center or Blackout) is open
        bool interactiveModal = IsControlCenterOpen || IsBlackoutActive;
        DisplayService.SetWindowNoActivate(this, noActivate: !interactiveModal);
    }

    public void UpdateOverlayWindowVisibility()
    {
        if (Owner == null || Owner.WindowState == WindowState.Minimized || !Owner.IsVisible)
        {
            if (IsVisible) Hide();
            return;
        }

        bool needVisible = HasAnyVisibleUi();
        if (needVisible && !IsVisible)
        {
            // Sync physical bounds & WS_EX_NOACTIVATE before/after Show so OverlayWindow NEVER steals focus from WebView2
            DisplayService.SyncOverlayPhysicalBounds(Owner, this);
            SyncNoActivateStyle();
            Show();
            SyncNoActivateStyle();
            DisplayService.SyncOverlayPhysicalBounds(Owner, this);
        }
        else if (!needVisible && IsVisible)
        {
            Hide();
        }
        else if (needVisible)
        {
            SyncNoActivateStyle();
        }
    }

    private static void AnimateFadeIn(UIElement el, double durationMs = 170)
    {
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void SyncIdleEscapePill()
    {
        bool shouldShow = _inStreamMode &&
                          !SuppressIdleEscapePill &&
                          StreamTopBar.Visibility != Visibility.Visible &&
                          !IsControlCenterOpen &&
                          !IsBlackoutActive;
        TopHoverZone.Visibility = shouldShow ? Visibility.Visible : Visibility.Collapsed;
        if (!shouldShow)
        {
            _isPointerOnEscapePill = false;
            TopHoverZone.Opacity = 0.72;
        }
    }

    public void SetStreamMode(bool streaming, string? appName = null, string? pageTitle = null, string? accentHex = null, int openCount = 0, string? displayName = null)
    {
        Dispatcher.Invoke(() =>
        {
            _inStreamMode = streaming;
            _isPointerOnBar = false;
            _isPointerOnEscapePill = false;
            TopHoverZone.Opacity = 0.72;

            if (!streaming)
            {
                _isVideoFullscreen = false;
                _isFullViewportVideoPlaying = false;
                ActiveQualityBadge.Visibility = Visibility.Collapsed;
                TopHoverZone.Visibility = Visibility.Collapsed;
                StreamTopBar.Visibility = Visibility.Collapsed;
                CloseControlCenter(restoreFocus: false);
                _barHideTimer.Stop();
                UpdateOverlayWindowVisibility();
                return;
            }

            UpdateStreamBarMetadata(appName ?? "Streaming", pageTitle ?? "", accentHex ?? "#38BDF8", openCount, displayName);
            TopHoverZone.Visibility = Visibility.Collapsed;
            RevealStreamBar(autoHide: true);
        });
    }

    public void SetVideoFullscreen(bool isVideoFs)
    {
        Dispatcher.Invoke(() =>
        {
            _isVideoFullscreen = isVideoFs;
            if (!_inStreamMode || IsBlackoutActive) return;
            SyncIdleEscapePill();
            UpdateOverlayWindowVisibility();
        });
    }

    public void SetActiveVideoPlayback(bool playingFullViewport)
    {
        Dispatcher.Invoke(() =>
        {
            if (_isFullViewportVideoPlaying == playingFullViewport) return;
            _isFullViewportVideoPlaying = playingFullViewport;
            if (!_inStreamMode || IsBlackoutActive) return;
            SyncIdleEscapePill();
            UpdateOverlayWindowVisibility();
        });
    }

    public void NotifyStreamNavigationComplete()
    {
        Dispatcher.Invoke(() =>
        {
            if (!_inStreamMode || IsBlackoutActive || IsControlCenterOpen) return;
            if (StreamTopBar.Visibility == Visibility.Visible && _streamBarAutoHide && !_isPointerOnBar)
            {
                _barHideTimer.Stop();
                _barHideTimer.Start();
            }
        });
    }

    public void UpdateStreamBarMetadata(string appName, string pageTitle, string accentHex, int openCount, string? displayName)
    {
        Dispatcher.Invoke(() =>
        {
            ActiveServiceName.Text = appName;
            ActiveServicePageTitle.Text = string.IsNullOrWhiteSpace(pageTitle) || string.Equals(pageTitle, appName, StringComparison.OrdinalIgnoreCase)
                ? ""
                : $"·  {pageTitle}";
            SwitcherBtn.Content = openCount > 0 ? $"Apps ({openCount})" : "Apps";
            DisplayBtn.Content = string.IsNullOrWhiteSpace(displayName) ? "Display" : Truncate(displayName, 10);

            try
            {
                ActiveServiceDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(accentHex)!;
            }
            catch
            {
                ActiveServiceDot.Fill = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            }
        });
    }

    public void RevealStreamBar(bool autoHide = true)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_inStreamMode || IsBlackoutActive) return;
            _streamBarAutoHide = autoHide;
            bool wasHidden = StreamTopBar.Visibility != Visibility.Visible;
            TopHoverZone.Visibility = Visibility.Collapsed;
            _isPointerOnEscapePill = false;
            TopHoverZone.Opacity = 0.72;
            StreamTopBar.Visibility = Visibility.Visible;
            UpdateOverlayWindowVisibility();
            if (wasHidden) AnimateFadeIn(StreamTopBar, 150);
            _barHideTimer.Stop();
            if (autoHide && !IsControlCenterOpen)
                _barHideTimer.Start();
        });
    }

    public void HideStreamBarImmediately()
    {
        Dispatcher.Invoke(() =>
        {
            if (!_isPointerOnBar && !IsControlCenterOpen && (StreamTopBar.Visibility == Visibility.Visible || TopHoverZone.Visibility == Visibility.Visible))
            {
                bool wasActive = IsActive;
                _barHideTimer.Stop();
                StreamTopBar.Visibility = Visibility.Collapsed;
                SyncIdleEscapePill();
                UpdateOverlayWindowVisibility();
                if (wasActive) RestoreFocusRequested?.Invoke();
            }
        });
    }

    public void UpdateZoomLabel(double zoomFactor)
    {
        Dispatcher.Invoke(() =>
        {
            DrawerZoomResetBtn.Content = $"{Math.Round(zoomFactor * 100)}%";
        });
    }

    public static string FormatQualityTier(int width, int height)
    {
        int w = Math.Max(0, width);
        int h = Math.Max(0, height);
        if (w == 0 || h == 0) return "";
        // Use short edge so portrait 1080x1920 Shorts classify as 1080p HD (never 1440p QHD!)
        int shortEdge = Math.Min(w, h);
        int longEdge = Math.Max(w, h);
        if (shortEdge >= 2000 || longEdge >= 3600) return "4K UHD";
        if (shortEdge >= 1350 || longEdge >= 2400) return "1440p QHD";
        if (shortEdge >= 1000 || longEdge >= 1800) return "1080p HD";
        if (shortEdge >= 680 || longEdge >= 1200) return "720p HD";
        return $"{shortEdge}p";
    }

    public void UpdateVideoQuality(int width, int height, bool hasVideo, bool autoMaxEnabled = true)
    {
        Dispatcher.Invoke(() =>
        {
            if (!hasVideo || width <= 0 || height <= 0)
            {
                ActiveQualityBadge.Visibility = Visibility.Collapsed;
                DrawerQualityText.Text = autoMaxEnabled ? "Browsing · Auto Max Ready" : "Browsing · Manual Quality";
                DrawerQualityText.Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
                return;
            }

            string tier = FormatQualityTier(width, height);
            ActiveQualityText.Text = tier;
            ActiveQualityBadge.ToolTip = $"Decoded stream resolution: {width} × {height}";
            ActiveQualityBadge.Visibility = Visibility.Visible;

            int shortEdge = Math.Min(width, height);
            int longEdge = Math.Max(width, height);
            bool is4k = shortEdge >= 2000 || longEdge >= 3600;
            bool is1440Or1080 = shortEdge >= 1000 || longEdge >= 1800;

            if (is4k)
            {
                ActiveQualityBadge.Background = new SolidColorBrush(Color.FromArgb(62, 250, 204, 21));
                ActiveQualityBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(170, 250, 204, 21));
                ActiveQualityText.Foreground = new SolidColorBrush(Color.FromRgb(254, 240, 138));
                DrawerQualityText.Foreground = new SolidColorBrush(Color.FromRgb(254, 240, 138));
            }
            else if (is1440Or1080)
            {
                ActiveQualityBadge.Background = new SolidColorBrush(Color.FromArgb(52, 56, 189, 248));
                ActiveQualityBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 56, 189, 248));
                ActiveQualityText.Foreground = new SolidColorBrush(Color.FromRgb(224, 242, 254));
                DrawerQualityText.Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252));
            }
            else
            {
                ActiveQualityBadge.Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
                ActiveQualityBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
                ActiveQualityText.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                DrawerQualityText.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            }

            DrawerQualityText.Text = $"{tier}  ({width} × {height})";
        });
    }

    public void UpdateSleepTimerLabel(int remainingMinutes)
    {
        Dispatcher.Invoke(() =>
        {
            DrawerSleepStatusText.Text = remainingMinutes > 0 ? $"Sleep in {remainingMinutes}m" : "Off";
        });
    }

    public void UpdateNetworkStatus(NetworkStatus net)
    {
        Dispatcher.Invoke(() =>
        {
            if (net.IsOnline)
            {
                DrawerNetworkText.Text = net.Type == "wifi" ? "Wi-Fi" : "Ethernet";
                DrawerNetworkText.Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172));
                DrawerNetworkPill.Background = new SolidColorBrush(Color.FromArgb(36, 34, 197, 94));
                DrawerNetworkPill.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 34, 197, 94));
            }
            else
            {
                DrawerNetworkText.Text = "Offline";
                DrawerNetworkText.Foreground = new SolidColorBrush(Color.FromRgb(253, 224, 71));
                DrawerNetworkPill.Background = new SolidColorBrush(Color.FromArgb(44, 234, 179, 8));
                DrawerNetworkPill.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 234, 179, 8));
            }
        });
    }

    /// <summary>Updates audio controls inside an open Control Center in-place without blinking or resetting focus.</summary>
    public void UpdateControlCenterAudio(AudioState audio, bool rebuildDeviceList)
    {
        Dispatcher.Invoke(() =>
        {
            if (!IsControlCenterOpen) return;

            _suppressVolumeEvent = true;
            DrawerAudioDeviceText.Text = string.IsNullOrWhiteSpace(audio.DeviceName) ? "System Audio" : audio.DeviceName;
            DrawerVolumeSlider.Value = audio.VolumePercent;
            DrawerVolumePctText.Text = audio.Muted ? "Mute" : $"{audio.VolumePercent}%";
            DrawerMuteBtn.Content = audio.Muted ? "Unmute" : "Mute";
            _suppressVolumeEvent = false;

            if (rebuildDeviceList)
                PopulateAudioDevicesList(audio);
        });
    }

    private void PopulateAudioDevicesList(AudioState audio)
    {
        bool hadFocusInList = DrawerAudioDevicesList.IsKeyboardFocusWithin;
        Button? activeBtn = null;

        DrawerAudioDevicesList.Children.Clear();
        foreach (var dev in audio.Devices)
        {
            bool isDef = dev.IsDefault;
            var devBtn = new Button
            {
                Style = (Style)Application.Current.FindResource("GlassCardButtonStyle"),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 5, 0, 0),
                FontSize = 13,
                Background = isDef ? new SolidColorBrush(Color.FromArgb(62, 56, 189, 248)) : new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderBrush = isDef ? new SolidColorBrush(Color.FromArgb(165, 56, 189, 248)) : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Content = isDef ? $"●  {Truncate(dev.Name, 36)} (Active)" : Truncate(dev.Name, 40)
            };
            string devId = dev.Id;
            devBtn.Click += (_, _) => SelectAudioDeviceRequested?.Invoke(devId);
            DrawerAudioDevicesList.Children.Add(devBtn);
            if (isDef) activeBtn = devBtn;
        }

        if (hadFocusInList)
        {
            (activeBtn ?? DrawerAudioDevicesList.Children.OfType<Button>().FirstOrDefault())?.Focus();
        }
    }

    public void ShowVolumeHud(int percent, bool muted)
    {
        Dispatcher.Invoke(() =>
        {
            if (IsControlCenterOpen)
            {
                _suppressVolumeEvent = true;
                DrawerVolumeSlider.Value = percent;
                DrawerVolumePctText.Text = muted ? "Mute" : $"{percent}%";
                DrawerMuteBtn.Content = muted ? "Unmute" : "Mute";
                _suppressVolumeEvent = false;
                return;
            }

            VolumeHudIcon.Text = muted || percent == 0 ? "🔇" : (percent < 45 ? "🔉" : "🔊");
            VolumeHudLabel.Text = muted ? "Mute" : $"{percent}%";
            VolumeHudFill.Width = muted ? 0 : Math.Clamp(percent, 0, 100) * 1.4;
            bool wasHidden = VolumeHud.Visibility != Visibility.Visible;
            VolumeHud.Visibility = Visibility.Visible;
            UpdateOverlayWindowVisibility();
            if (wasHidden) AnimateFadeIn(VolumeHud, 140);
            _volumeHideTimer.Stop();
            _volumeHideTimer.Start();
        });
    }

    public void ShowToast(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        Dispatcher.Invoke(() =>
        {
            ToastText.Text = message;
            bool wasHidden = ToastBanner.Visibility != Visibility.Visible;
            ToastBanner.Visibility = Visibility.Visible;
            UpdateOverlayWindowVisibility();
            if (wasHidden) AnimateFadeIn(ToastBanner, 160);
            _toastHideTimer.Stop();
            _toastHideTimer.Start();
        });
    }

    public void SetBlackout(bool enabled)
    {
        Dispatcher.Invoke(() =>
        {
            if (enabled)
            {
                _isPointerOnBar = false;
                _isPointerOnEscapePill = false;
                TopHoverZone.Opacity = 0.72;
                CloseControlCenter(restoreFocus: false);
                StreamTopBar.Visibility = Visibility.Collapsed;
                TopHoverZone.Visibility = Visibility.Collapsed;
                BlackoutHint.Visibility = Visibility.Visible;
                BlackoutCurtain.Visibility = Visibility.Visible;
                UpdateOverlayWindowVisibility();
                SyncNoActivateStyle();
                AnimateFadeIn(BlackoutCurtain, 280);
                _blackoutHintTimer.Stop();
                _blackoutHintTimer.Start();
                Activate();
            }
            else
            {
                _blackoutHintTimer.Stop();
                BlackoutCurtain.Visibility = Visibility.Collapsed;
                SyncIdleEscapePill();
                SyncNoActivateStyle();
                UpdateOverlayWindowVisibility();
                RestoreFocusRequested?.Invoke();
            }
        });
    }

    public void OpenControlCenter(
        AudioState audio,
        List<MonitorDescriptor> monitors,
        string? currentDeviceName,
        List<ActiveSessionSummary> sessions,
        double currentZoom,
        int sleepRemainingMinutes,
        NetworkStatus network)
    {
        Dispatcher.Invoke(() =>
        {
            UpdateClock();
            UpdateNetworkStatus(network);
            UpdateSleepTimerLabel(sleepRemainingMinutes);
            _clockTimer.Start();
            VolumeHud.Visibility = Visibility.Collapsed;
            DrawerZoomResetBtn.Content = $"{Math.Round(currentZoom * 100)}%";

            _suppressVolumeEvent = true;
            DrawerAudioDeviceText.Text = string.IsNullOrWhiteSpace(audio.DeviceName) ? "System Audio" : audio.DeviceName;
            DrawerVolumeSlider.Value = audio.VolumePercent;
            DrawerVolumePctText.Text = audio.Muted ? "Mute" : $"{audio.VolumePercent}%";
            DrawerMuteBtn.Content = audio.Muted ? "Unmute" : "Mute";
            _suppressVolumeEvent = false;

            PopulateAudioDevicesList(audio);

            // Displays
            DrawerDisplaysList.Children.Clear();
            foreach (var mon in monitors)
            {
                bool active = string.Equals(mon.DeviceName, currentDeviceName, StringComparison.OrdinalIgnoreCase);
                var btn = new Button
                {
                    Style = (Style)Application.Current.FindResource("GlassCardButtonStyle"),
                    Margin = new Thickness(0, 0, 0, 8),
                    Background = active ? new SolidColorBrush(Color.FromArgb(62, 56, 189, 248)) : new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                    BorderBrush = active ? new SolidColorBrush(Color.FromArgb(165, 56, 189, 248)) : new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock
                            {
                                Text = active ? $"●  {mon.FriendlyName} (Active)" : mon.FriendlyName,
                                FontWeight = FontWeights.SemiBold,
                                FontSize = 14,
                                Foreground = Brushes.White
                            },
                            new TextBlock
                            {
                                Text = $"{mon.Width} × {mon.Height}  ·  {mon.RefreshRateHz}Hz" + (mon.IsHdmi ? "  ·  HDMI" : mon.IsPrimary ? "  ·  Primary" : "  ·  External"),
                                FontSize = 12,
                                Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                                Margin = new Thickness(0, 2, 0, 0)
                            }
                        }
                    }
                };
                string dev = mon.DeviceName;
                btn.Click += (_, _) =>
                {
                    SelectDisplayRequested?.Invoke(dev);
                    CloseControlCenter();
                };
                DrawerDisplaysList.Children.Add(btn);
            }

            // Sessions
            DrawerSessionsList.Children.Clear();
            if (sessions.Count == 0)
            {
                DrawerSessionsList.Children.Add(new TextBlock
                {
                    Text = "No streaming apps running",
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromArgb(145, 255, 255, 255)),
                    Margin = new Thickness(6, 2, 0, 6)
                });
            }
            else
            {
                foreach (var s in sessions)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                    var closeBtn = new Button
                    {
                        Style = (Style)Application.Current.FindResource("GlassButtonStyle"),
                        Content = "✕",
                        Padding = new Thickness(10, 6, 10, 6),
                        Margin = new Thickness(8, 0, 0, 0)
                    };
                    string appId = s.AppId;
                    closeBtn.Click += (_, _) =>
                    {
                        CloseSessionRequested?.Invoke(appId);
                        CloseControlCenter();
                    };
                    DockPanel.SetDock(closeBtn, Dock.Right);

                    var openBtn = new Button
                    {
                        Style = (Style)Application.Current.FindResource("GlassCardButtonStyle"),
                        Background = s.IsCurrent ? new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)) : new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                        Content = new StackPanel
                        {
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = s.IsCurrent ? $"{s.Name}  ·  Watching" : s.Name,
                                    FontWeight = FontWeights.SemiBold,
                                    FontSize = 14,
                                    Foreground = Brushes.White
                                },
                                new TextBlock
                                {
                                    Text = string.IsNullOrWhiteSpace(s.PageTitle) ? s.Url : s.PageTitle,
                                    FontSize = 12,
                                    Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
                                    TextTrimming = TextTrimming.CharacterEllipsis,
                                    MaxWidth = 240
                                }
                            }
                        }
                    };
                    openBtn.Click += (_, _) =>
                    {
                        SwitchSessionRequested?.Invoke(appId);
                        CloseControlCenter();
                    };

                    row.Children.Add(closeBtn);
                    row.Children.Add(openBtn);
                    DrawerSessionsList.Children.Add(row);
                }
            }

            ControlCenterBackdrop.Visibility = Visibility.Visible;
            UpdateOverlayWindowVisibility();
            SyncNoActivateStyle();
            AnimateFadeIn(ControlCenterBackdrop, 190);
            _barHideTimer.Stop();

            DisplayService.BringToFront(this);
            Activate();
            DrawerMuteBtn.Focus();
        });
    }

    public void CloseControlCenter(bool restoreFocus = true)
    {
        Dispatcher.Invoke(() =>
        {
            _clockTimer.Stop();
            ControlCenterBackdrop.Visibility = Visibility.Collapsed;
            if (_inStreamMode && StreamTopBar.Visibility == Visibility.Visible)
                _barHideTimer.Start();
            SyncIdleEscapePill();
            SyncNoActivateStyle();
            UpdateOverlayWindowVisibility();
            if (restoreFocus)
                RestoreFocusRequested?.Invoke();
        });
    }

    public void HandleControlCenterGamepad(GamepadAction action)
    {
        Dispatcher.Invoke(() =>
        {
            if (IsBlackoutActive)
            {
                SetBlackout(false);
                WakeFromBlackoutRequested?.Invoke();
                return;
            }
            if (!IsControlCenterOpen) return;

            var focused = Keyboard.FocusedElement as UIElement;
            if (focused == null)
            {
                DrawerMuteBtn.Focus();
                focused = DrawerMuteBtn;
            }

            // Use IsKeyboardFocusWithin so Slider adjustment works even when WPF focuses its inner Thumb!
            bool onVolumeSlider = DrawerVolumeSlider.IsKeyboardFocusWithin;

            switch (action)
            {
                case GamepadAction.Back:
                    CloseControlCenter();
                    break;
                case GamepadAction.Down:
                    focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    break;
                case GamepadAction.Up:
                    focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
                    break;
                case GamepadAction.Left:
                    if (onVolumeSlider)
                        DrawerVolumeSlider.Value = Math.Max(DrawerVolumeSlider.Minimum, DrawerVolumeSlider.Value - 5);
                    else
                        focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Left));
                    break;
                case GamepadAction.Right:
                    if (onVolumeSlider)
                        DrawerVolumeSlider.Value = Math.Min(DrawerVolumeSlider.Maximum, DrawerVolumeSlider.Value + 5);
                    else
                        focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Right));
                    break;
                case GamepadAction.Select:
                    if (focused is Button btn)
                    {
                        var peer = new ButtonAutomationPeer(btn);
                        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoker)
                            invoker.Invoke();
                    }
                    break;
            }
        });
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";

    private void TopHoverZone_MouseEnter(object sender, MouseEventArgs e)
    {
        _isPointerOnEscapePill = true;
        TopHoverZone.Opacity = 1.0;
    }

    private void TopHoverZone_MouseLeave(object sender, MouseEventArgs e)
    {
        _isPointerOnEscapePill = false;
        TopHoverZone.Opacity = 0.72;
    }

    private void TopPeekExpand_Click(object sender, RoutedEventArgs e) => RevealStreamBar(autoHide: true);

    private void StreamTopBar_MouseEnter(object sender, MouseEventArgs e)
    {
        _isPointerOnBar = true;
        _barHideTimer.Stop();
    }

    private void StreamTopBar_MouseLeave(object sender, MouseEventArgs e)
    {
        _isPointerOnBar = false;
        if (!IsControlCenterOpen)
            _barHideTimer.Start();
    }

    private void HomeBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseControlCenter(restoreFocus: false);
        ReturnHomeRequested?.Invoke();
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e)
    {
        NavigateBackRequested?.Invoke();
        RestoreFocusRequested?.Invoke();
    }

    private void ReloadBtn_Click(object sender, RoutedEventArgs e)
    {
        ReloadRequested?.Invoke();
        RestoreFocusRequested?.Invoke();
    }

    private void BookmarkBtn_Click(object sender, RoutedEventArgs e)
    {
        BookmarkUpNextRequested?.Invoke();
        if (!IsControlCenterOpen) RestoreFocusRequested?.Invoke();
    }

    private void SwitcherBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseControlCenter(restoreFocus: false);
        OpenAppSwitcherRequested?.Invoke();
    }

    private void DisplayBtn_Click(object sender, RoutedEventArgs e)
    {
        CycleDisplayRequested?.Invoke();
        RestoreFocusRequested?.Invoke();
    }

    private void FullscreenBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsControlCenterOpen)
            CloseControlCenter(restoreFocus: false);
        ToggleFullscreenRequested?.Invoke();
        RestoreFocusRequested?.Invoke();
    }

    private void ControlsBtn_Click(object sender, RoutedEventArgs e) => OpenControlCenterRequested?.Invoke();

    private void CloseStreamBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseControlCenter(restoreFocus: false);
        CloseCurrentStreamRequested?.Invoke();
    }

    private void ZoomOutBtn_Click(object sender, RoutedEventArgs e) => ZoomDeltaRequested?.Invoke(-0.10);
    private void ZoomInBtn_Click(object sender, RoutedEventArgs e) => ZoomDeltaRequested?.Invoke(+0.10);
    private void ZoomResetBtn_Click(object sender, RoutedEventArgs e) => ZoomResetRequested?.Invoke();
    private void MaxQualityBtn_Click(object sender, RoutedEventArgs e) => MaximizeQualityRequested?.Invoke();

    private void SleepPresetBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int mins))
            SleepTimerMinutesRequested?.Invoke(mins);
    }

    private void WindowsSoundBtn_Click(object sender, RoutedEventArgs e) => OpenWindowsSoundRequested?.Invoke();
    private void BlackoutBtn_Click(object sender, RoutedEventArgs e) => BlackoutRequested?.Invoke();
    private void ParkTrayBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseControlCenter(restoreFocus: false);
        ParkInTrayRequested?.Invoke();
    }

    private void BlackoutCurtain_Wake(object sender, MouseButtonEventArgs e)
    {
        SetBlackout(false);
        WakeFromBlackoutRequested?.Invoke();
    }

    private void ControlCenterBackdrop_Click(object sender, MouseButtonEventArgs e) => CloseControlCenter();
    private void ControlCenterPanel_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private void CloseControlCenter_Click(object sender, RoutedEventArgs e) => CloseControlCenter();

    private void DrawerVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressVolumeEvent || _sliderThrottleTimer == null || DrawerVolumePctText == null) return;
        int val = (int)Math.Round(e.NewValue);
        DrawerVolumePctText.Text = $"{val}%";
        if (val > 0 && DrawerMuteBtn != null) DrawerMuteBtn.Content = "Mute";
        _pendingSliderVol = val;
        if (!_sliderThrottleTimer.IsEnabled)
        {
            _lastSentSliderVol = val;
            VolumeChangedRequested?.Invoke(val);
            _sliderThrottleTimer.Start();
        }
    }

    private void DrawerMuteBtn_Click(object sender, RoutedEventArgs e) => ToggleMuteRequested?.Invoke();
    private void ExitAppBtn_Click(object sender, RoutedEventArgs e) => ExitAppRequested?.Invoke();
}
