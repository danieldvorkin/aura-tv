using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace AuraTV.Services;

public sealed class MemorySnapshot
{
    public double HostWorkingSetMb { get; set; }
    public double WebViewTotalMb { get; set; }
    public double TotalMb { get; set; }
    public int WebViewProcessCount { get; set; }
    public int SystemMemoryLoadPercent { get; set; }
    public int WarmSessionCount { get; set; }
    public int SuspendedSessionCount { get; set; }
}

/// <summary>
/// Zero-dependency Win32 memory monitor & trimmer for Aura TV and its owned WebView2 process tree.
/// </summary>
public static class MemoryService
{
    private const uint QUOTA_LIMITS_HARDWS_MIN_DISABLE = 0x00000002;
    private const uint QUOTA_LIMITS_HARDWS_MAX_DISABLE = 0x00000008;

    public static MemorySnapshot GetSnapshot(
        IReadOnlyCollection<uint> ownedWebViewPids,
        int warmSessionCount,
        int suspendedSessionCount)
    {
        double hostMb = 0;
        try
        {
            using var self = Process.GetCurrentProcess();
            self.Refresh();
            hostMb = Math.Round(self.WorkingSet64 / (1024.0 * 1024.0), 1);
        }
        catch { }

        double wvBytes = 0;
        int wvCount = 0;
        foreach (uint pid in ownedWebViewPids)
        {
            if (pid == 0) continue;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                if (proc.HasExited) continue;
                wvBytes += proc.WorkingSet64;
                wvCount++;
            }
            catch { }
        }

        double wvMb = Math.Round(wvBytes / (1024.0 * 1024.0), 1);
        int sysLoad = GetSystemMemoryLoadPercent();

        return new MemorySnapshot
        {
            HostWorkingSetMb = hostMb,
            WebViewTotalMb = wvMb,
            TotalMb = Math.Round(hostMb + wvMb, 1),
            WebViewProcessCount = wvCount,
            SystemMemoryLoadPercent = sysLoad,
            WarmSessionCount = warmSessionCount,
            SuspendedSessionCount = suspendedSessionCount
        };
    }

    public static int GetSystemMemoryLoadPercent()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref status))
                return (int)Math.Clamp(status.dwMemoryLoad, 0, 100);
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// Gently compacts managed heaps and trims unused WPF startup working set pages back to Windows.
    /// Never blocks the UI thread when invoked from a background task.
    /// </summary>
    public static void TrimHostWorkingSet(bool aggressiveGc)
    {
        try
        {
            if (aggressiveGc)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: false, compacting: true);
            }
            else
            {
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            }
        }
        catch { }

        try
        {
            IntPtr hProc = GetCurrentProcess();
            SetProcessWorkingSetSizeEx(
                hProc,
                new IntPtr(-1),
                new IntPtr(-1),
                QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE);
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize,
        uint flags);
}
