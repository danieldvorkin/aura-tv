using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AuraTV.Services;

public sealed class AudioState
{
    /// <summary>Selected app-only MMDevice ID, or "" when Aura TV follows Windows Default.</summary>
    public string DefaultDeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "Windows Default";
    public string GlobalDefaultDeviceId { get; set; } = "";
    public string GlobalDefaultDeviceName { get; set; } = "System Audio";
    public bool IsAppRouted { get; set; }
    public int VolumePercent { get; set; } = 50;
    public bool Muted { get; set; }
    public List<AudioDeviceEntry> Devices { get; set; } = new();
}

public sealed class AudioDeviceEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
}

/// <summary>
/// Per-application Windows audio routing using Windows.Media.Internal.AudioPolicyConfig (IAudioPolicyConfigFactory)
/// on Aura TV's WebView2 audio processes. NEVER modifies Windows' global default sound output!
/// Supports both Windows 11 / 21H2+ (IID ab3d4648-...) and Windows 10 Downlevel (IID 2a59116d-...).
/// Uses manual raw HSTRING P/Invokes (100% .NET 8 safe — zero deprecated UnmanagedType.HString).
/// </summary>
public static class AudioService
{
    private static readonly Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly Guid IID_AudioPolicyConfig21H2 = new("ab3d4648-e242-459f-b02f-541c70306324");
    private static readonly Guid IID_AudioPolicyConfigDownlevel = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");
    private static readonly Guid AuraVolumeContext = new("A4C72F10-6398-4C3F-9E2E-6E3A7F9B1120");
    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    private const string AudioPolicyRuntimeClass = "Windows.Media.Internal.AudioPolicyConfig";
    private const string DevInterfaceAudioRender = "{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    private const int eRender = 0;
    private const int eConsole = 0;
    private const int eMultimedia = 1;
    private const int RO_INIT_MULTITHREADED = 1;
    private const uint DEVICE_STATE_ACTIVE = 0x1;
    private const uint STGM_READ = 0x0;
    private const uint CLSCTX_ALL = 23;

    private sealed record AudioSnapshot(
        string ActiveId,
        string ActiveName,
        string GlobalId,
        string GlobalName,
        bool IsAppRouted,
        IReadOnlyList<AudioDeviceEntry> Devices);

    private static readonly object _syncLock = new();
    private static IMMDeviceEnumerator? _watchEnumerator;
    private static IMMDevice? _watchedEndpoint;
    private static IAudioEndpointVolume? _watchedVolume;
    private static EndpointNotificationSink? _endpointSink;
    private static VolumeCallbackSink? _volumeSink;
    private static System.Threading.Timer? _deviceRefreshDebounce;
    private static bool _watchersStarted;

    // App-only selected output device (null/empty = Follow Windows Default)
    private static string? _selectedAppDeviceId;
    private static bool _hasActiveAppOverride;
    private static bool _capturedPriorWebViewRoute;
    private static string? _priorWebViewRouteSwd;

    private static volatile AudioSnapshot _snapshot = new(
        ActiveId: "",
        ActiveName: "Windows Default",
        GlobalId: "",
        GlobalName: "System Audio",
        IsAppRouted: false,
        Devices: Array.Empty<AudioDeviceEntry>());

    /// <summary>
    /// Fires on external/internal volume, mute, or audio-device topology changes:
    /// (AudioState state, bool isExternalVolumeEvent, bool devicesChanged)
    /// </summary>
    public static event Action<AudioState, bool, bool>? AudioChanged;

    public static string? SelectedAppDeviceId
    {
        get { lock (_syncLock) return _selectedAppDeviceId; }
    }

    private static IMMDeviceEnumerator CreateEnumerator() =>
        (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator)!)!;

    public static void StartWatching(string? initialAppDeviceId = null)
    {
        lock (_syncLock)
        {
            _selectedAppDeviceId = string.IsNullOrWhiteSpace(initialAppDeviceId) ? null : initialAppDeviceId.Trim();
            if (_watchersStarted) return;
            _watchersStarted = true;
            try
            {
                _deviceRefreshDebounce = new System.Threading.Timer(_ => HandleDevicesChanged(), null, Timeout.Infinite, Timeout.Infinite);
                _watchEnumerator = CreateEnumerator();
                _endpointSink = new EndpointNotificationSink();
                _watchEnumerator.RegisterEndpointNotificationCallback(_endpointSink);
                BindTargetEndpointVolumeLocked();
            }
            catch { }
        }
    }

    public static void Shutdown()
    {
        System.Threading.Timer? debounce;
        IAudioEndpointVolume? vol;
        VolumeCallbackSink? volSink;
        IMMDevice? ep;
        IMMDeviceEnumerator? enumerator;
        EndpointNotificationSink? epSink;

        lock (_syncLock)
        {
            if (!_watchersStarted) return;
            _watchersStarted = false;

            debounce = _deviceRefreshDebounce;
            _deviceRefreshDebounce = null;

            vol = _watchedVolume;
            _watchedVolume = null;
            volSink = _volumeSink;
            _volumeSink = null;
            ep = _watchedEndpoint;
            _watchedEndpoint = null;

            enumerator = _watchEnumerator;
            _watchEnumerator = null;
            epSink = _endpointSink;
            _endpointSink = null;
        }

        // Release and unregister COM callbacks OUTSIDE _syncLock to eliminate AB-BA deadlocks with MMDevApi threads
        try { debounce?.Dispose(); } catch { }
        ReleaseVolumeObjects(vol, volSink, ep);
        if (enumerator != null)
        {
            try
            {
                if (epSink != null)
                    enumerator.UnregisterEndpointNotificationCallback(epSink);
            }
            catch { }
            try { Marshal.ReleaseComObject(enumerator); } catch { }
        }
    }

    /// <summary>
    /// Routes ONLY Aura TV's WebView2 audio processes to <paramref name="deviceId"/> (or clears back to
    /// Windows Default when null/empty). NEVER alters Windows' global default audio device!
    /// Commits state & volume watcher ONLY after per-process routing succeeds.
    /// </summary>
    public static bool SetAppOutputDevice(string? deviceId, IReadOnlyCollection<uint> webViewProcessIds)
    {
        string? normalized = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();

        bool ok = webViewProcessIds == null || webViewProcessIds.Count == 0
            ? true
            : ApplyPerProcessAudioPolicy(webViewProcessIds, normalized, isRestoreCleanup: false);

        if (!ok)
            return false;

        lock (_syncLock)
        {
            _selectedAppDeviceId = normalized;
            _hasActiveAppOverride = normalized != null;
            if (_watchersStarted)
                BindTargetEndpointVolumeLocked();
        }

        // Refresh immutable snapshot immediately so HandleVolumeNotify reflects the new endpoint & IsAppRouted right away
        _ = GetState(includeDevices: true);
        return true;
    }

    /// <summary>Re-applies Aura TV's currently selected app-only device to any newly spawned WebView2 utility/media processes.</summary>
    public static bool SyncAppOutputToProcesses(IReadOnlyCollection<uint> webViewProcessIds)
    {
        string? target;
        lock (_syncLock) target = _selectedAppDeviceId;
        if (webViewProcessIds == null || webViewProcessIds.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(target)) return true;

        bool ok = ApplyPerProcessAudioPolicy(webViewProcessIds, target, isRestoreCleanup: false);
        if (ok)
        {
            lock (_syncLock) _hasActiveAppOverride = true;
        }
        return ok;
    }

    /// <summary>Restores msedgewebview2.exe's pre-existing per-app route on Aura TV exit or tray park.</summary>
    public static void RestoreWebViewDefaultRouting(IReadOnlyCollection<uint> webViewProcessIds)
    {
        bool shouldRestore;
        string? priorSwd;
        lock (_syncLock)
        {
            shouldRestore = _hasActiveAppOverride && _capturedPriorWebViewRoute;
            priorSwd = _priorWebViewRouteSwd;
            _hasActiveAppOverride = false;
        }
        if (!shouldRestore || webViewProcessIds == null || webViewProcessIds.Count == 0) return;
        ApplyPerProcessAudioPolicy(webViewProcessIds, priorSwd, isRestoreCleanup: true);
    }

    private static bool ApplyPerProcessAudioPolicy(
        IReadOnlyCollection<uint> processIds,
        string? targetDeviceIdOrRawSwd,
        bool isRestoreCleanup)
    {
        bool anySucceeded = false;

        RunOnMta(() =>
        {
            IntPtr hClass = IntPtr.Zero;
            IntPtr factoryUnk = IntPtr.Zero;
            object? cfgObj = null;
            IntPtr hTarget = IntPtr.Zero;

            try
            {
                if (WindowsCreateString(AudioPolicyRuntimeClass, (uint)AudioPolicyRuntimeClass.Length, out hClass) != 0)
                    return;

                bool is21H2 = false;
                Guid iid21 = IID_AudioPolicyConfig21H2;
                int hr = RoGetActivationFactory(hClass, ref iid21, out factoryUnk);
                if (hr == 0 && factoryUnk != IntPtr.Zero)
                {
                    is21H2 = true;
                }
                else
                {
                    Guid iidDown = IID_AudioPolicyConfigDownlevel;
                    hr = RoGetActivationFactory(hClass, ref iidDown, out factoryUnk);
                    if (hr != 0 || factoryUnk == IntPtr.Zero) return;
                }

                // Wrap factoryUnk into a single RCW and release explicitly in finally (no per-PID RCW leaks!)
                cfgObj = Marshal.GetObjectForIUnknown(factoryUnk);
                var cfg21 = is21H2 ? cfgObj as IAudioPolicyConfig21H2 : null;
                var cfgDown = !is21H2 ? cfgObj as IAudioPolicyConfigDownlevel : null;
                if (cfg21 == null && cfgDown == null) return;

                // Capture pre-existing route for msedgewebview2.exe OUTSIDE _syncLock (zero lock/RPC contention!)
                if (!isRestoreCleanup)
                {
                    bool needCapture;
                    lock (_syncLock) needCapture = !_capturedPriorWebViewRoute;

                    if (needCapture)
                    {
                        foreach (uint probePid in processIds)
                        {
                            if (probePid == 0) continue;
                            if (TryGetPersistedEndpoint(cfg21, cfgDown, probePid, out string? existing))
                            {
                                lock (_syncLock)
                                {
                                    if (!_capturedPriorWebViewRoute)
                                    {
                                        _priorWebViewRouteSwd = string.IsNullOrWhiteSpace(existing) ? null : existing;
                                        _capturedPriorWebViewRoute = true;
                                    }
                                }
                                break;
                            }
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(targetDeviceIdOrRawSwd))
                {
                    string swdString = targetDeviceIdOrRawSwd.StartsWith(@"\\?\SWD#MMDEVAPI#", StringComparison.OrdinalIgnoreCase)
                        ? targetDeviceIdOrRawSwd
                        : $@"\\?\SWD#MMDEVAPI#{targetDeviceIdOrRawSwd}#{DevInterfaceAudioRender}";

                    if (WindowsCreateString(swdString, (uint)swdString.Length, out hTarget) != 0 || hTarget == IntPtr.Zero)
                        return; // Abort cleanly rather than accidentally passing IntPtr.Zero (which would clear to Default!)
                }

                foreach (uint pid in processIds)
                {
                    if (pid == 0) continue;
                    int r1, r2;
                    if (cfg21 != null)
                    {
                        r1 = cfg21.SetPersistedDefaultAudioEndpoint(pid, eRender, eConsole, hTarget);
                        r2 = cfg21.SetPersistedDefaultAudioEndpoint(pid, eRender, eMultimedia, hTarget);
                    }
                    else
                    {
                        r1 = cfgDown!.SetPersistedDefaultAudioEndpoint(pid, eRender, eConsole, hTarget);
                        r2 = cfgDown.SetPersistedDefaultAudioEndpoint(pid, eRender, eMultimedia, hTarget);
                    }

                    if (r1 == 0 || r2 == 0)
                        anySucceeded = true;
                }
            }
            catch { }
            finally
            {
                if (hTarget != IntPtr.Zero) try { WindowsDeleteString(hTarget); } catch { }
                if (cfgObj != null) try { Marshal.ReleaseComObject(cfgObj); } catch { }
                if (factoryUnk != IntPtr.Zero) try { Marshal.Release(factoryUnk); } catch { }
                if (hClass != IntPtr.Zero) try { WindowsDeleteString(hClass); } catch { }
            }
        });

        return anySucceeded;
    }

    private static bool TryGetPersistedEndpoint(
        IAudioPolicyConfig21H2? cfg21,
        IAudioPolicyConfigDownlevel? cfgDown,
        uint pid,
        out string? value)
    {
        value = null;
        IntPtr hOut = IntPtr.Zero;
        try
        {
            int hr = cfg21 != null
                ? cfg21.GetPersistedDefaultAudioEndpoint(pid, eRender, eMultimedia, out hOut)
                : cfgDown!.GetPersistedDefaultAudioEndpoint(pid, eRender, eMultimedia, out hOut);
            if (hr != 0) return false;

            if (hOut != IntPtr.Zero)
            {
                IntPtr rawBuf = WindowsGetStringRawBuffer(hOut, out uint len);
                if (rawBuf != IntPtr.Zero && len > 0)
                    value = Marshal.PtrToStringUni(rawBuf, (int)len);
            }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (hOut != IntPtr.Zero) try { WindowsDeleteString(hOut); } catch { }
        }
    }

    private static void RunOnMta(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
        {
            int hrInit = RoInitialize(RO_INIT_MULTITHREADED);
            bool needUninit = hrInit == 0 || hrInit == 1; // S_OK or S_FALSE
            try { action(); }
            finally { if (needUninit) try { RoUninitialize(); } catch { } }
            return;
        }

        var thread = new Thread(() =>
        {
            int hrInit = RoInitialize(RO_INIT_MULTITHREADED);
            bool needUninit = hrInit == 0 || hrInit == 1;
            try { action(); }
            catch { }
            finally { if (needUninit) try { RoUninitialize(); } catch { } }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join(3000);
    }

    private static bool TryOpenTargetDevice(IMMDeviceEnumerator enumerator, string? selectedDeviceId, out IMMDevice? device, out bool usingAppRoute)
    {
        device = null;
        usingAppRoute = false;

        if (!string.IsNullOrWhiteSpace(selectedDeviceId))
        {
            try
            {
                if (enumerator.GetDevice(selectedDeviceId, out var specific) == 0 && specific != null)
                {
                    if (specific.GetState(out uint devState) == 0 && devState == DEVICE_STATE_ACTIVE)
                    {
                        device = specific;
                        usingAppRoute = true;
                        return true;
                    }
                    Marshal.ReleaseComObject(specific);
                }
            }
            catch { }
        }

        try
        {
            if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var def) == 0 && def != null)
            {
                device = def;
                return true;
            }
        }
        catch { }

        return false;
    }

    private static void BindTargetEndpointVolumeLocked()
    {
        DetachVolumeLocked(out var oldVol, out var oldSink, out var oldEp);
        if (oldVol != null || oldEp != null)
        {
            ThreadPool.QueueUserWorkItem(_ => ReleaseVolumeObjects(oldVol, oldSink, oldEp));
        }

        if (_watchEnumerator == null) return;
        try
        {
            if (TryOpenTargetDevice(_watchEnumerator, _selectedAppDeviceId, out var dev, out _) && dev != null)
            {
                _watchedEndpoint = dev;
                var iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 && obj is IAudioEndpointVolume vol)
                {
                    _watchedVolume = vol;
                    _volumeSink = new VolumeCallbackSink();
                    _watchedVolume.RegisterControlChangeNotify(_volumeSink);
                }
            }
        }
        catch { }
    }

    private static void DetachVolumeLocked(out IAudioEndpointVolume? vol, out VolumeCallbackSink? sink, out IMMDevice? ep)
    {
        vol = _watchedVolume;
        _watchedVolume = null;
        sink = _volumeSink;
        _volumeSink = null;
        ep = _watchedEndpoint;
        _watchedEndpoint = null;
    }

    private static void ReleaseVolumeObjects(IAudioEndpointVolume? vol, VolumeCallbackSink? sink, IMMDevice? ep)
    {
        if (vol != null)
        {
            try
            {
                if (sink != null)
                    vol.UnregisterControlChangeNotify(sink);
            }
            catch { }
            try { Marshal.ReleaseComObject(vol); } catch { }
        }
        if (ep != null)
        {
            try { Marshal.ReleaseComObject(ep); } catch { }
        }
    }

    private static void ScheduleDeviceRefresh()
    {
        lock (_syncLock)
        {
            try { _deviceRefreshDebounce?.Change(160, Timeout.Infinite); } catch { }
        }
    }

    private static void HandleDevicesChanged()
    {
        lock (_syncLock)
        {
            if (!_watchersStarted) return;
            BindTargetEndpointVolumeLocked();
        }
        var fresh = GetState(includeDevices: true);
        AudioChanged?.Invoke(fresh, false, true);
    }

    private static void HandleVolumeNotify(float masterVolume, bool muted, Guid eventContext)
    {
        bool isExternal = eventContext != AuraVolumeContext;
        var snap = _snapshot;
        var st = new AudioState
        {
            DefaultDeviceId = snap.ActiveId,
            DeviceName = snap.ActiveName,
            GlobalDefaultDeviceId = snap.GlobalId,
            GlobalDefaultDeviceName = snap.GlobalName,
            IsAppRouted = snap.IsAppRouted,
            VolumePercent = (int)Math.Round(Math.Clamp(masterVolume, 0f, 1f) * 100f),
            Muted = muted,
            Devices = new List<AudioDeviceEntry>(snap.Devices)
        };
        AudioChanged?.Invoke(st, isExternal, false);
    }

    public static AudioState GetState(bool includeDevices = true)
    {
        string? selectedId;
        lock (_syncLock) selectedId = _selectedAppDeviceId;

        var prevSnap = _snapshot;
        string globalId = prevSnap.GlobalId;
        string globalName = prevSnap.GlobalName;
        string activeId = prevSnap.ActiveId;
        string activeName = prevSnap.ActiveName;
        bool isAppRouted = prevSnap.IsAppRouted;
        IReadOnlyList<AudioDeviceEntry> devices = prevSnap.Devices;

        var state = new AudioState
        {
            DefaultDeviceId = activeId,
            DeviceName = activeName,
            GlobalDefaultDeviceId = globalId,
            GlobalDefaultDeviceName = globalName,
            IsAppRouted = isAppRouted,
            Devices = new List<AudioDeviceEntry>(devices)
        };

        try
        {
            var enumerator = CreateEnumerator();
            try
            {
                // Read true global Windows default (since AuraTV.exe itself is NOT overridden!)
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var globalDev) == 0 && globalDev != null)
                {
                    try
                    {
                        globalDev.GetId(out string gId);
                        globalId = gId ?? "";
                        globalName = ReadFriendlyName(globalDev);
                        state.GlobalDefaultDeviceId = globalId;
                        state.GlobalDefaultDeviceName = globalName;
                    }
                    finally { Marshal.ReleaseComObject(globalDev); }
                }

                // Read Aura TV's active target endpoint (selected HDMI TV or Windows Default fallback)
                if (TryOpenTargetDevice(enumerator, selectedId, out var targetDev, out bool usingAppRoute) && targetDev != null)
                {
                    try
                    {
                        targetDev.GetId(out string tId);
                        string tName = ReadFriendlyName(targetDev);
                        isAppRouted = usingAppRoute;
                        activeId = usingAppRoute ? (tId ?? "") : "";
                        activeName = usingAppRoute ? tName : $"Windows Default ({tName})";
                        state.IsAppRouted = isAppRouted;
                        state.DefaultDeviceId = activeId;
                        state.DeviceName = activeName;

                        var iid = IID_IAudioEndpointVolume;
                        if (targetDev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 && obj != null)
                        {
                            try
                            {
                                if (obj is IAudioEndpointVolume vol)
                                {
                                    vol.GetMasterVolumeLevelScalar(out float level);
                                    vol.GetMute(out bool muted);
                                    state.VolumePercent = (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100f);
                                    state.Muted = muted;
                                }
                            }
                            finally { Marshal.ReleaseComObject(obj); }
                        }
                    }
                    finally { Marshal.ReleaseComObject(targetDev); }
                }

                if (includeDevices && enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out var col) == 0 && col != null)
                {
                    try
                    {
                        var hwDevices = new List<AudioDeviceEntry>();
                        col.GetCount(out uint count);
                        for (uint i = 0; i < count; i++)
                        {
                            if (col.Item(i, out var item) == 0 && item != null)
                            {
                                try
                                {
                                    item.GetId(out string id);
                                    string name = ReadFriendlyName(item);
                                    bool isSelected = isAppRouted &&
                                                      string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase);
                                    hwDevices.Add(new AudioDeviceEntry
                                    {
                                        Id = id ?? "",
                                        Name = name,
                                        IsDefault = isSelected
                                    });
                                }
                                finally { Marshal.ReleaseComObject(item); }
                            }
                        }

                        var sorted = hwDevices
                            .OrderByDescending(d => d.IsDefault)
                            .ThenByDescending(d => IsLikelyTvAudio(d.Name))
                            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        var fullList = new List<AudioDeviceEntry>(sorted.Count + 1)
                        {
                            new AudioDeviceEntry
                            {
                                Id = "",
                                Name = string.IsNullOrWhiteSpace(globalName)
                                    ? "Windows Default"
                                    : $"Windows Default ({globalName})",
                                IsDefault = !isAppRouted
                            }
                        };
                        fullList.AddRange(sorted);

                        devices = fullList;
                        state.Devices = new List<AudioDeviceEntry>(fullList);
                    }
                    finally { Marshal.ReleaseComObject(col); }
                }

                // Publish immutable snapshot atomically for lock-free reads from HandleVolumeNotify / SetVolume / SetMuted
                _snapshot = new AudioSnapshot(activeId, activeName, globalId, globalName, isAppRouted, devices);
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch { }

        return state;
    }

    public static AudioState SetVolume(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        string? selectedId;
        lock (_syncLock) selectedId = _selectedAppDeviceId;

        try
        {
            var enumerator = CreateEnumerator();
            try
            {
                if (TryOpenTargetDevice(enumerator, selectedId, out var dev, out bool usingAppRoute) && dev != null)
                {
                    try
                    {
                        var iid = IID_IAudioEndpointVolume;
                        if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 && obj != null)
                        {
                            try
                            {
                                if (obj is IAudioEndpointVolume vol)
                                {
                                    var ctx = AuraVolumeContext;
                                    vol.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
                                    if (clamped > 0) vol.SetMute(false, ref ctx);
                                    vol.GetMasterVolumeLevelScalar(out float actual);
                                    vol.GetMute(out bool muted);
                                    var snap = _snapshot;
                                    return new AudioState
                                    {
                                        DefaultDeviceId = snap.ActiveId,
                                        DeviceName = snap.ActiveName,
                                        GlobalDefaultDeviceId = snap.GlobalId,
                                        GlobalDefaultDeviceName = snap.GlobalName,
                                        IsAppRouted = usingAppRoute,
                                        VolumePercent = (int)Math.Round(Math.Clamp(actual, 0f, 1f) * 100f),
                                        Muted = muted,
                                        Devices = new List<AudioDeviceEntry>(snap.Devices)
                                    };
                                }
                            }
                            finally { Marshal.ReleaseComObject(obj); }
                        }
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch { }

        return GetState(includeDevices: false);
    }

    public static AudioState StepVolume(int deltaPercent)
    {
        var current = GetState(includeDevices: false);
        return SetVolume(Math.Clamp(current.VolumePercent + deltaPercent, 0, 100));
    }

    public static AudioState SetMuted(bool muted)
    {
        string? selectedId;
        lock (_syncLock) selectedId = _selectedAppDeviceId;

        try
        {
            var enumerator = CreateEnumerator();
            try
            {
                if (TryOpenTargetDevice(enumerator, selectedId, out var dev, out bool usingAppRoute) && dev != null)
                {
                    try
                    {
                        var iid = IID_IAudioEndpointVolume;
                        if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 && obj != null)
                        {
                            try
                            {
                                if (obj is IAudioEndpointVolume vol)
                                {
                                    var ctx = AuraVolumeContext;
                                    vol.SetMute(muted, ref ctx);
                                    vol.GetMasterVolumeLevelScalar(out float level);
                                    vol.GetMute(out bool actualMute);
                                    var snap = _snapshot;
                                    return new AudioState
                                    {
                                        DefaultDeviceId = snap.ActiveId,
                                        DeviceName = snap.ActiveName,
                                        GlobalDefaultDeviceId = snap.GlobalId,
                                        GlobalDefaultDeviceName = snap.GlobalName,
                                        IsAppRouted = usingAppRoute,
                                        VolumePercent = (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100f),
                                        Muted = actualMute,
                                        Devices = new List<AudioDeviceEntry>(snap.Devices)
                                    };
                                }
                            }
                            finally { Marshal.ReleaseComObject(obj); }
                        }
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch { }

        return GetState(includeDevices: false);
    }

    public static void OpenWindowsSoundSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
            catch { }
        }
    }

    private static bool IsLikelyTvAudio(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Contains("HDMI", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("TV", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("AMD High Definition", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("LG ", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Samsung", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Sony", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Display Audio", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadFriendlyName(IMMDevice dev)
    {
        try
        {
            if (dev.OpenPropertyStore(STGM_READ, out var store) != 0 || store == null) return "Audio Output";
            try
            {
                var key = PKEY_Device_FriendlyName;
                if (store.GetValue(ref key, out var pv) != 0) return "Audio Output";
                try
                {
                    return pv.vt == 31 && pv.pwszVal != IntPtr.Zero
                        ? Marshal.PtrToStringUni(pv.pwszVal) ?? "Audio Output"
                        : "Audio Output";
                }
                finally { PropVariantClear(ref pv); }
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch { return "Audio Output"; }
    }

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int initType);
    [DllImport("combase.dll")]
    private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, uint length, out IntPtr hstring);
    [DllImport("combase.dll")]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY(Guid f, uint p) { public Guid fmtid = f; public uint pid = p; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr pwszVal; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;
        [MarshalAs(UnmanagedType.Bool)] public bool bMuted;
        public float fMasterVolume;
        public uint nChannels;
        public float afChannelVolumes;
    }

    // Windows 11 / 21H2+ AudioPolicyConfig (empirically verified on Windows 11 10.0.26320.0: slots 25/26/27)
    [ComImport, Guid("ab3d4648-e242-459f-b02f-541c70306324"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioPolicyConfig21H2
    {
        [PreserveSig] int GetIids(out uint count, out IntPtr iids);
        [PreserveSig] int GetRuntimeClassName(out IntPtr name);
        [PreserveSig] int GetTrustLevel(out int level);
        void M06(); void M07(); void M08(); void M09(); void M10();
        void M11(); void M12(); void M13(); void M14(); void M15();
        void M16(); void M17(); void M18(); void M19(); void M20();
        void M21(); void M22(); void M23(); void M24();
        [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, IntPtr deviceIdHString);
        [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, out IntPtr deviceIdHString);
        [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
    }

    // Windows 10 pre-21H2 Downlevel AudioPolicyConfig (slots 24/25/26)
    [ComImport, Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioPolicyConfigDownlevel
    {
        [PreserveSig] int GetIids(out uint count, out IntPtr iids);
        [PreserveSig] int GetRuntimeClassName(out IntPtr name);
        [PreserveSig] int GetTrustLevel(out int level);
        void M06(); void M07(); void M08(); void M09(); void M10();
        void M11(); void M12(); void M13(); void M14(); void M15();
        void M16(); void M17(); void M18(); void M19(); void M20();
        void M21(); void M22(); void M23();
        [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, IntPtr deviceIdHString);
        [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, out IntPtr deviceIdHString);
        [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr pNotify);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
    }

    private sealed class VolumeCallbackSink : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr pNotify)
        {
            if (pNotify != IntPtr.Zero)
            {
                try
                {
                    var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotify);
                    HandleVolumeNotify(data.fMasterVolume, data.bMuted, data.guidEventContext);
                }
                catch { }
            }
            return 0;
        }
    }

    private sealed class EndpointNotificationSink : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, uint newState) { ScheduleDeviceRefresh(); return 0; }
        public int OnDeviceAdded(string pwstrDeviceId) { ScheduleDeviceRefresh(); return 0; }
        public int OnDeviceRemoved(string deviceId) { ScheduleDeviceRefresh(); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, string defaultDeviceId)
        {
            if (flow == eRender && role == eMultimedia) ScheduleDeviceRefresh();
            return 0;
        }
        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => 0;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out uint pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        [PreserveSig] int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
        [PreserveSig] int VolumeStepUp(ref Guid pguidEventContext);
        [PreserveSig] int VolumeStepDown(ref Guid pguidEventContext);
        [PreserveSig] int QueryHardwareSupport(out uint pdwHardwareSupportMask);
        [PreserveSig] int GetVolumeRange(out float pfLevelMinDB, out float pfLevelMaxDB, out float pfVolumeIncrementDB);
    }
}
