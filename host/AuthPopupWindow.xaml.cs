using System.Windows;
using System.Windows.Input;
using AuraTV.Services;

namespace AuraTV;

public partial class AuthPopupWindow : Window
{
    private readonly int _targetLogicalWidth;
    private readonly int _targetLogicalHeight;

    public bool IsClosingOrClosed { get; private set; }

    public AuthPopupWindow(int logicalWidth = 580, int logicalHeight = 740, string initialTitle = "Secure Sign-In")
    {
        _targetLogicalWidth = Math.Clamp(logicalWidth, 460, 1180);
        _targetLogicalHeight = Math.Clamp(logicalHeight, 520, 920);
        InitializeComponent();
        PopupTitleText.Text = initialTitle;

        SourceInitialized += (_, _) =>
        {
            if (Owner != null)
                DisplayService.CenterOwnedWindowOnMonitor(Owner, this, _targetLogicalWidth, _targetLogicalHeight);
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
        Closing += (_, _) => IsClosingOrClosed = true;
        Closed += (_, _) =>
        {
            IsClosingOrClosed = true;
            try { PopupWebView.Dispose(); } catch { }
        };
    }

    public void UpdateHeader(string titleOrUrl)
    {
        if (IsClosingOrClosed) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (IsClosingOrClosed) return;
            PopupTitleText.Text = string.IsNullOrWhiteSpace(titleOrUrl) ? "Secure Sign-In" : titleOrUrl;
            Title = $"{PopupTitleText.Text} — Aura TV";
        });
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try { DragMove(); } catch { }
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWebView.CoreWebView2?.CanGoBack == true)
            PopupWebView.CoreWebView2.GoBack();
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e) => PopupWebView.CoreWebView2?.Reload();
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
