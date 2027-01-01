using System.Runtime.InteropServices;

namespace AuraTV.Services;

/// <summary>
/// Zero-dependency Win32 System Tray icon using Shell_NotifyIconW (avoids pulling in System.Windows.Forms).
/// Survives explorer.exe restarts via TaskbarCreated window message.
/// </summary>
public sealed class TrayService : IDisposable
{
    public const int WM_TRAYICON = 0x0400 + 0x410;
    private const uint NIF_MESSAGE = 0x01;
    private const uint NIF_ICON = 0x02;
    private const uint NIF_TIP = 0x04;
    private const uint NIM_ADD = 0x00;
    private const uint NIM_MODIFY = 0x01;
    private const uint NIM_DELETE = 0x02;

    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;

    private const uint MF_STRING = 0x0000;
    private const uint MF_SEPARATOR = 0x0800;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;

    private const uint CMD_OPEN = 1001;
    private const uint CMD_NEXT_DISPLAY = 1002;
    private const uint CMD_BLACKOUT = 1003;
    private const uint CMD_EXIT = 1004;
    private const uint CMD_FREE_MEMORY = 1005;

    private readonly IntPtr _hwnd;
    private readonly uint _taskbarCreatedMsg;
    private IntPtr _hIcon;
    private bool _ownsIcon;
    private bool _added;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? CycleDisplayRequested;
    public event Action? BlackoutRequested;
    public event Action? FreeMemoryRequested;
    public event Action? ExitRequested;

    public TrayService(IntPtr ownerHwnd)
    {
        _hwnd = ownerHwnd;
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
        LoadAppIcon();
        AddIcon("Aura TV — Living-Room Streaming Hub");
    }

    private void LoadAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe))
            {
                IntPtr[] small = new IntPtr[1];
                if (ExtractIconEx(exe, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero)
                {
                    _hIcon = small[0];
                    _ownsIcon = true;
                }
            }
        }
        catch { }

        if (_hIcon == IntPtr.Zero)
        {
            _hIcon = LoadIcon(IntPtr.Zero, (IntPtr)32512); // Shared IDI_APPLICATION (must NOT be passed to DestroyIcon)
            _ownsIcon = false;
        }
    }

    private void AddIcon(string tooltip)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        var nid = CreateData(tooltip);
        if (Shell_NotifyIcon(NIM_ADD, ref nid))
            _added = true;
    }

    public void UpdateTooltip(string tooltip)
    {
        if (_disposed || !_added) return;
        var nid = CreateData(tooltip);
        Shell_NotifyIcon(NIM_MODIFY, ref nid);
    }

    public bool HandleWndProc(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (_disposed) return false;

        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            _added = false;
            AddIcon("Aura TV — Living-Room Streaming Hub");
            return false;
        }

        if (msg == WM_TRAYICON)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
            {
                OpenRequested?.Invoke();
                return true;
            }
            if (mouseMsg == WM_RBUTTONUP)
            {
                ShowContextMenu();
                return true;
            }
        }

        return false;
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            AppendMenu(menu, MF_STRING, CMD_OPEN, "Open Aura TV");
            AppendMenu(menu, MF_STRING, CMD_NEXT_DISPLAY, "Switch TV / Display");
            AppendMenu(menu, MF_STRING, CMD_BLACKOUT, "OLED TV Sleep");
            AppendMenu(menu, MF_STRING, CMD_FREE_MEMORY, "Free Memory Now");
            AppendMenu(menu, MF_SEPARATOR, 0, "");
            AppendMenu(menu, MF_STRING, CMD_EXIT, "Exit Aura TV");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            uint cmd = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero); // Ensures menu dismisses cleanly

            switch (cmd)
            {
                case CMD_OPEN: OpenRequested?.Invoke(); break;
                case CMD_NEXT_DISPLAY: CycleDisplayRequested?.Invoke(); break;
                case CMD_BLACKOUT: BlackoutRequested?.Invoke(); break;
                case CMD_FREE_MEMORY: FreeMemoryRequested?.Invoke(); break;
                case CMD_EXIT: ExitRequested?.Invoke(); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private NOTIFYICONDATA CreateData(string tip) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage = WM_TRAYICON,
        hIcon = _hIcon,
        szTip = tip.Length > 120 ? tip[..120] : tip
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_added)
        {
            var nid = new NOTIFYICONDATA { cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1 };
            try { Shell_NotifyIcon(NIM_DELETE, ref nid); } catch { }
            _added = false;
        }
        if (_hIcon != IntPtr.Zero)
        {
            if (_ownsIcon)
            {
                try { DestroyIcon(_hIcon); } catch { }
            }
            _hIcon = IntPtr.Zero;
            _ownsIcon = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
}
