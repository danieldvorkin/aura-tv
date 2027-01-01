using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AuraTV.Services;

public sealed class MonitorDescriptor
{
    public string Id { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string MonitorDevicePath { get; set; } = "";
    public bool IsHdmi { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int WorkX { get; set; }
    public int WorkY { get; set; }
    public int WorkWidth { get; set; }
    public int WorkHeight { get; set; }
    public int RefreshRateHz { get; set; } = 60;
    public bool IsPrimary { get; set; }
    public double DpiScale { get; set; } = 1.0;
    public int Index { get; set; }
}

public static class DisplayService
{
    private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
    private const int ERROR_SUCCESS = 0;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;
    private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI = 5;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;
    private const int ENUM_CURRENT_SETTINGS = -1;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;

    private readonly record struct TargetDisplayMeta(string FriendlyName, string DevicePath, bool IsHdmi);

    public static List<MonitorDescriptor> GetMonitors()
    {
        var metaMap = GetGdiToTargetMetaMap();
        var results = new List<MonitorDescriptor>();
        int idx = 0;

        MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                idx++;
                string devName = mi.szDevice?.TrimEnd('\0') ?? $"DISPLAY{idx}";
                bool hasMeta = metaMap.TryGetValue(devName, out var meta);
                string friendly = hasMeta && !string.IsNullOrWhiteSpace(meta.FriendlyName)
                    ? meta.FriendlyName
                    : $"Display {idx}";

                int width = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int height = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                int hz = 60;

                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (EnumDisplaySettings(devName, ENUM_CURRENT_SETTINGS, ref dm))
                {
                    if (dm.dmDisplayFrequency > 0) hz = dm.dmDisplayFrequency;
                }

                double dpiScale = 1.0;
                try
                {
                    if (GetDpiForMonitor(hMonitor, 0, out uint dpiX, out _) == 0 && dpiX > 0)
                        dpiScale = Math.Round(dpiX / 96.0, 2);
                }
                catch { }

                results.Add(new MonitorDescriptor
                {
                    Id = !string.IsNullOrWhiteSpace(meta.DevicePath) ? meta.DevicePath : devName,
                    DeviceName = devName,
                    FriendlyName = friendly,
                    MonitorDevicePath = hasMeta ? meta.DevicePath : "",
                    IsHdmi = hasMeta && meta.IsHdmi,
                    X = mi.rcMonitor.Left,
                    Y = mi.rcMonitor.Top,
                    Width = width,
                    Height = height,
                    WorkX = mi.rcWork.Left,
                    WorkY = mi.rcWork.Top,
                    WorkWidth = mi.rcWork.Right - mi.rcWork.Left,
                    WorkHeight = mi.rcWork.Bottom - mi.rcWork.Top,
                    RefreshRateHz = hz,
                    IsPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0,
                    DpiScale = dpiScale,
                    Index = idx
                });
            }
            return true;
        };

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        return results;
    }

    public static MonitorDescriptor? FindPreferredMonitor(List<MonitorDescriptor> monitors, string? devicePath, string? friendlyName, string? deviceName)
    {
        if (monitors.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(devicePath))
        {
            var byPath = monitors.FirstOrDefault(m => string.Equals(m.MonitorDevicePath, devicePath, StringComparison.OrdinalIgnoreCase));
            if (byPath != null) return byPath;
        }
        if (!string.IsNullOrWhiteSpace(friendlyName))
        {
            var byFriendly = monitors.FirstOrDefault(m => string.Equals(m.FriendlyName, friendlyName, StringComparison.OrdinalIgnoreCase));
            if (byFriendly != null) return byFriendly;
        }
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var byDev = monitors.FirstOrDefault(m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (byDev != null) return byDev;
        }
        return null;
    }

    public static MonitorDescriptor? GetCurrentWindowMonitor(Window window) =>
        GetCurrentWindowMonitor(window, GetMonitors());

    public static MonitorDescriptor? GetCurrentWindowMonitor(Window window, List<MonitorDescriptor> monitors)
    {
        if (monitors.Count == 0) return null;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (GetMonitorInfo(hMon, ref mi))
        {
            string dev = mi.szDevice?.TrimEnd('\0') ?? "";
            var match = monitors.FirstOrDefault(m => string.Equals(m.DeviceName, dev, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    public static MonitorDescriptor? MoveWindowToDisplay(
        Window window,
        string? deviceName,
        bool fullscreen,
        string? devicePath = null,
        string? friendlyName = null)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) return null;

        var target = FindPreferredMonitor(monitors, devicePath, friendlyName, deviceName)
            ?? GetCurrentWindowMonitor(window)
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors[0];

        var hwnd = new WindowInteropHelper(window).Handle;

        if (fullscreen)
        {
            window.WindowState = WindowState.Normal;
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;

            if (hwnd != IntPtr.Zero)
            {
                uint showFlag = window.IsVisible ? SWP_SHOWWINDOW : 0;
                // HWND_TOP + SetForegroundWindow ensures Windows 11 demotes the taskbar behind borderless fullscreen
                SetWindowPos(hwnd, HWND_TOP, target.X, target.Y, target.Width, target.Height,
                    SWP_FRAMECHANGED | showFlag);
                SetWindowPos(hwnd, HWND_TOP, target.X, target.Y, target.Width, target.Height,
                    SWP_FRAMECHANGED | showFlag);
                if (window.IsVisible) SetForegroundWindow(hwnd);
            }
            else
            {
                window.Left = target.X / target.DpiScale;
                window.Top = target.Y / target.DpiScale;
                window.Width = target.Width / target.DpiScale;
                window.Height = target.Height / target.DpiScale;
            }
        }
        else
        {
            window.WindowState = WindowState.Normal;
            window.WindowStyle = WindowStyle.SingleBorderWindow;
            window.ResizeMode = ResizeMode.CanResize;

            // Scale windowed dimensions by monitor DPI so MinWidth/MinHeight never clash on 4K 200% displays
            int maxW = (int)Math.Round(1600 * target.DpiScale);
            int maxH = (int)Math.Round(920 * target.DpiScale);
            int w = Math.Min((int)(target.WorkWidth * 0.86), maxW);
            int h = Math.Min((int)(target.WorkHeight * 0.86), maxH);
            int x = target.WorkX + (target.WorkWidth - w) / 2;
            int y = target.WorkY + (target.WorkHeight - h) / 2;

            if (hwnd != IntPtr.Zero)
            {
                uint showFlag = window.IsVisible ? SWP_SHOWWINDOW : 0;
                SetWindowPos(hwnd, HWND_TOP, x, y, w, h, SWP_FRAMECHANGED | showFlag);
                SetWindowPos(hwnd, HWND_TOP, x, y, w, h, SWP_FRAMECHANGED | showFlag);
            }
        }

        return target;
    }

    /// <summary>
    /// Synchronizes an owned transparent overlay window to the exact physical client rect of its owner
    /// using Win32 SetWindowPos — completely immune to WPF mixed-DPI coordinate skew.
    /// </summary>
    public static void SyncOverlayPhysicalBounds(Window owner, Window overlay)
    {
        var ownerHwnd = new WindowInteropHelper(owner).Handle;
        var overlayHwnd = new WindowInteropHelper(overlay).EnsureHandle();
        if (ownerHwnd == IntPtr.Zero || overlayHwnd == IntPtr.Zero) return;

        if (!GetClientRect(ownerHwnd, out var clientRect)) return;
        var topLeft = new POINT { X = clientRect.Left, Y = clientRect.Top };
        if (!ClientToScreen(ownerHwnd, ref topLeft)) return;

        int width = Math.Max(1, clientRect.Right - clientRect.Left);
        int height = Math.Max(1, clientRect.Bottom - clientRect.Top);

        // Two-pass SetWindowPos handles PerMonitorV2 WM_DPICHANGED size adjustments cleanly across mixed-DPI monitors
        SetWindowPos(overlayHwnd, IntPtr.Zero, topLeft.X, topLeft.Y, width, height,
            SWP_NOZORDER | SWP_NOACTIVATE);
        SetWindowPos(overlayHwnd, IntPtr.Zero, topLeft.X, topLeft.Y, width, height,
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static void CenterOwnedWindowOnMonitor(Window owner, Window child, int logicalWidth, int logicalHeight)
    {
        var mon = GetCurrentWindowMonitor(owner);
        var childHwnd = new WindowInteropHelper(child).Handle;
        if (mon == null || childHwnd == IntPtr.Zero) return;

        int physW = Math.Min((int)Math.Round(logicalWidth * mon.DpiScale), (int)(mon.WorkWidth * 0.88));
        int physH = Math.Min((int)Math.Round(logicalHeight * mon.DpiScale), (int)(mon.WorkHeight * 0.88));
        int x = mon.WorkX + (mon.WorkWidth - physW) / 2;
        int y = mon.WorkY + (mon.WorkHeight - physH) / 2;

        SetWindowPos(childHwnd, HWND_TOP, x, y, physW, physH, SWP_FRAMECHANGED | SWP_NOACTIVATE);
        SetWindowPos(childHwnd, HWND_TOP, x, y, physW, physH, SWP_FRAMECHANGED | SWP_NOACTIVATE);
    }

    public static bool TryGetClientScreenRect(Window window, out int left, out int top, out int width, out int height)
    {
        left = top = width = height = 0;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return false;
        if (!GetClientRect(hwnd, out var rc)) return false;
        var pt = new POINT { X = rc.Left, Y = rc.Top };
        if (!ClientToScreen(hwnd, ref pt)) return false;
        left = pt.X;
        top = pt.Y;
        width = Math.Max(1, rc.Right - rc.Left);
        height = Math.Max(1, rc.Bottom - rc.Top);
        return true;
    }

    public static bool TryGetCursorPosition(out int x, out int y)
    {
        x = y = 0;
        if (!GetCursorPos(out var pt)) return false;
        x = pt.X;
        y = pt.Y;
        return true;
    }

    public static bool HasMonitorAbove(MonitorDescriptor? current, List<MonitorDescriptor> all)
    {
        if (current == null || all.Count <= 1) return false;
        return all.Any(m =>
            !string.Equals(m.DeviceName, current.DeviceName, StringComparison.OrdinalIgnoreCase) &&
            Math.Abs((m.Y + m.Height) - current.Y) <= 8 &&
            m.X < current.X + current.Width &&
            m.X + m.Width > current.X);
    }

    public static void BringToFront(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (IsIconic(hwnd))
            ShowWindow(hwnd, 9); // SW_RESTORE only if minimized (preserves maximized windowed state)
        SetForegroundWindow(hwnd);
    }

    /// <summary>
    /// Fail-safe off-screen rescue: verifies that a non-minimized window intersects at least one live monitor
    /// by >= 120x80 physical pixels (picking the monitor with the largest overlap area); if stranded after
    /// an HDMI disconnect/topology change, snaps it cleanly onto a visible display.
    /// </summary>
    public static MonitorDescriptor? EnsureWindowOnVisibleMonitor(Window window, bool isFullscreen)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) return null;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        // Never treat a minimized window (-32000, -32000) as stranded off-screen!
        if (IsIconic(hwnd) || window.WindowState == WindowState.Minimized)
            return GetCurrentWindowMonitor(window, monitors);

        if (!GetWindowRect(hwnd, out var rc))
            return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        MonitorDescriptor? bestMonitor = null;
        long bestOverlapArea = 0;
        foreach (var m in monitors)
        {
            int overlapW = Math.Min(rc.Right, m.X + m.Width) - Math.Max(rc.Left, m.X);
            int overlapH = Math.Min(rc.Bottom, m.Y + m.Height) - Math.Max(rc.Top, m.Y);
            if (overlapW >= 120 && overlapH >= 80)
            {
                long area = (long)overlapW * overlapH;
                if (area > bestOverlapArea)
                {
                    bestOverlapArea = area;
                    bestMonitor = m;
                }
            }
        }

        if (bestMonitor != null)
            return bestMonitor;

        var safeMon = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return MoveWindowToDisplay(window, safeMon.DeviceName, isFullscreen, safeMon.MonitorDevicePath, safeMon.FriendlyName);
    }

    /// <summary>
    /// Toggles Win32 WS_EX_NOACTIVATE on a transparent overlay window so showing or clicking
    /// non-modal stream bars and escape pills can NEVER steal keyboard focus from WebView2 video players.
    /// </summary>
    public static void SetWindowNoActivate(Window window, bool noActivate)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        long exStyle = GetWindowLongAuto(hwnd, GWL_EXSTYLE).ToInt64();
        long updated = noActivate ? (exStyle | WS_EX_NOACTIVATE) : (exStyle & ~WS_EX_NOACTIVATE);
        if (updated != exStyle)
        {
            SetWindowLongAuto(hwnd, GWL_EXSTYLE, new IntPtr(updated));
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
    }

    private static IntPtr GetWindowLongAuto(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongAuto(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    private static Dictionary<string, TargetDisplayMeta> GetGdiToTargetMetaMap()
    {
        var map = new Dictionary<string, TargetDisplayMeta>(StringComparer.OrdinalIgnoreCase);
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != ERROR_SUCCESS)
                    return map;

                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                int rc = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (rc == ERROR_INSUFFICIENT_BUFFER) continue;
                if (rc != ERROR_SUCCESS) return map;

                for (int i = 0; i < pathCount; i++)
                {
                    var src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                    {
                        header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = 1,
                            size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                            adapterId = paths[i].sourceInfo.adapterId,
                            id = paths[i].sourceInfo.id
                        }
                    };
                    var tgt = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                    {
                        header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = 2,
                            size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                            adapterId = paths[i].targetInfo.adapterId,
                            id = paths[i].targetInfo.id
                        }
                    };

                    if (DisplayConfigGetDeviceInfo(ref src) == ERROR_SUCCESS &&
                        DisplayConfigGetDeviceInfo(ref tgt) == ERROR_SUCCESS &&
                        !string.IsNullOrWhiteSpace(src.viewGdiDeviceName))
                    {
                        string friendly = !string.IsNullOrWhiteSpace(tgt.monitorFriendlyDeviceName)
                            ? tgt.monitorFriendlyDeviceName
                            : src.viewGdiDeviceName;
                        string devPath = tgt.monitorDevicePath ?? "";
                        bool isHdmi = tgt.outputTechnology == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI ||
                                      paths[i].targetInfo.outputTechnology == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI;
                        map[src.viewGdiDeviceName] = new TargetDisplayMeta(friendly, devPath, isHdmi);
                    }
                }
                break;
            }
        }
        catch { }
        return map;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion; public short dmDriverVersion; public short dmSize; public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX; public int dmPositionY; public int dmDisplayOrientation; public int dmDisplayFixedOutput;
        public short dmColor; public short dmDuplex; public short dmYResolution; public short dmTTOption; public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel; public int dmPelsWidth; public int dmPelsHeight;
        public int dmDisplayFlags; public int dmDisplayFrequency;
        public int dmICMMethod; public int dmICMIntent; public int dmMediaType; public int dmDitherType;
        public int dmReserved1; public int dmReserved2; public int dmPanningWidth; public int dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)] private struct LUID { public uint LowPart; public int HighPart; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_PATH_TARGET_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation; public uint scaling; public DISPLAYCONFIG_RATIONAL refreshRate; public uint scanLineOrdering; [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable; public uint statusFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_PATH_INFO { public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo; public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo; public uint flags; }
    [StructLayout(LayoutKind.Explicit, Size = 64)] private struct DISPLAYCONFIG_MODE_INFO { [FieldOffset(0)] public uint infoType; [FieldOffset(4)] public uint id; [FieldOffset(8)] public LUID adapterId; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_DEVICE_INFO_HEADER { public uint type; public uint size; public LUID adapterId; public uint id; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct DISPLAYCONFIG_TARGET_DEVICE_NAME { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint flags; public uint outputTechnology; public ushort edidManufactureId; public ushort edidProductCodeId; public uint connectorInstance; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath; }

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint numModes, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr currentTopologyId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME req);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME req);
}
