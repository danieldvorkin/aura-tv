using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AuraTV.Services;

public enum GamepadAction
{
    Up,
    Down,
    Left,
    Right,
    Select,
    Back,
    Home,
    ControlCenter,
    AppSwitcher,
    VolumeUp,
    VolumeDown,
    PlayPause
}

public sealed class GamepadService : IDisposable
{
    private const uint ERROR_SUCCESS = 0;
    private const double STICK_ENGAGE_RADIUS = 16000.0;
    private const double STICK_RELEASE_RADIUS = 10000.0;

    private const ushort DPAD_UP = 0x0001;
    private const ushort DPAD_DOWN = 0x0002;
    private const ushort DPAD_LEFT = 0x0004;
    private const ushort DPAD_RIGHT = 0x0008;
    private const ushort START = 0x0010;
    private const ushort BACK = 0x0020;
    private const ushort LEFT_SHOULDER = 0x0100;
    private const ushort RIGHT_SHOULDER = 0x0200;
    private const ushort A = 0x1000;
    private const ushort B = 0x2000;
    private const ushort X = 0x4000;
    private const ushort Y = 0x8000;

    private readonly System.Threading.Timer _timer;
    private readonly int _ownPid = Environment.ProcessId;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _pollingFlag;
    private bool _useFallback;
    private bool _disposed;
    private int _currentIntervalMs = 500;

    private ushort _prevButtons;
    private uint _activeSlot;
    private readonly uint[] _lastPackets = new uint[4];
    private GamepadAction? _heldDir;
    private bool _stickEngaged;
    private long _dirNextRepeatMs;
    private long _bHeldStartMs;
    private bool _bLongFired;
    private long _pendingSingleBackTapDeadlineMs;

    public event Action<GamepadAction>? ActionTriggered;
    public event Action<bool>? ConnectionChanged;
    public bool IsConnected { get; private set; }

    public GamepadService()
    {
        _timer = new System.Threading.Timer(Poll, null, 400, 500);
    }

    private void SetInterval(int ms)
    {
        if (_disposed || _currentIntervalMs == ms) return;
        _currentIntervalMs = ms;
        try { _timer.Change(ms, ms); } catch { }
    }

    private void ResetInputState()
    {
        _prevButtons = 0;
        _heldDir = null;
        _stickEngaged = false;
        _bHeldStartMs = 0;
        _bLongFired = false;
        _pendingSingleBackTapDeadlineMs = 0;
    }

    private void Poll(object? _)
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _pollingFlag, 1, 0) != 0) return;

        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero)
            {
                ResetInputState();
                SetInterval(500);
                return;
            }
            GetWindowThreadProcessId(fg, out uint fgPid);
            if (fgPid != (uint)_ownPid)
            {
                ResetInputState();
                SetInterval(500);
                return;
            }

            // Track whichever controller slot (0..3) actually has live input so vJoy/wheels on slot 0 never shadow an Xbox pad on slot 1
            bool found = false;
            XINPUT_STATE state = default;
            int firstConnected = -1;
            int activeCandidate = -1;
            var states = new XINPUT_STATE[4];

            for (uint i = 0; i < 4; i++)
            {
                if (GetState(i, out states[i]) == ERROR_SUCCESS)
                {
                    if (firstConnected < 0) firstConnected = (int)i;
                    if (states[i].dwPacketNumber != _lastPackets[i])
                    {
                        _lastPackets[i] = states[i].dwPacketNumber;
                        activeCandidate = (int)i;
                    }
                }
            }

            if (activeCandidate >= 0)
            {
                _activeSlot = (uint)activeCandidate;
                state = states[_activeSlot];
                found = true;
            }
            else if (firstConnected >= 0)
            {
                if (GetState(_activeSlot, out var curSlotState) == ERROR_SUCCESS)
                {
                    state = curSlotState;
                }
                else
                {
                    _activeSlot = (uint)firstConnected;
                    state = states[_activeSlot];
                }
                found = true;
            }

            if (found != IsConnected)
            {
                IsConnected = found;
                ConnectionChanged?.Invoke(found);
            }
            SetInterval(found ? 16 : 500);

            if (!found)
            {
                ResetInputState();
                return;
            }

            long now = _clock.ElapsedMilliseconds;

            // Flush delayed single-tap BACK -> Home if second tap didn't arrive within 270ms
            if (_pendingSingleBackTapDeadlineMs > 0 && now >= _pendingSingleBackTapDeadlineMs)
            {
                _pendingSingleBackTapDeadlineMs = 0;
                ActionTriggered?.Invoke(GamepadAction.Home);
            }

            ushort buttons = state.Gamepad.wButtons;
            ushort pressed = (ushort)(buttons & ~_prevButtons);

            // Dominant-axis radial deadzone with hysteresis (eliminates diagonal vertical bias & stick jitter)
            GamepadAction? dir = null;
            if ((buttons & DPAD_UP) != 0) dir = GamepadAction.Up;
            else if ((buttons & DPAD_DOWN) != 0) dir = GamepadAction.Down;
            else if ((buttons & DPAD_LEFT) != 0) dir = GamepadAction.Left;
            else if ((buttons & DPAD_RIGHT) != 0) dir = GamepadAction.Right;
            else
            {
                double lx = state.Gamepad.sThumbLX;
                double ly = state.Gamepad.sThumbLY;
                double mag = Math.Sqrt(lx * lx + ly * ly);
                double threshold = _stickEngaged ? STICK_RELEASE_RADIUS : STICK_ENGAGE_RADIUS;

                if (mag >= threshold)
                {
                    _stickEngaged = true;
                    if (Math.Abs(lx) >= Math.Abs(ly))
                        dir = lx > 0 ? GamepadAction.Right : GamepadAction.Left;
                    else
                        dir = ly > 0 ? GamepadAction.Up : GamepadAction.Down;
                }
                else
                {
                    _stickEngaged = false;
                }
            }

            if (dir != null)
            {
                if (dir != _heldDir)
                {
                    _heldDir = dir;
                    _dirNextRepeatMs = now + 320;
                    ActionTriggered?.Invoke(dir.Value);
                }
                else if (now >= _dirNextRepeatMs)
                {
                    _dirNextRepeatMs = now + 115;
                    ActionTriggered?.Invoke(dir.Value);
                }
            }
            else
            {
                _heldDir = null;
            }

            // Long-press B (680ms) jumps Home from anywhere; short press triggers Back
            if ((buttons & B) != 0)
            {
                if (_bHeldStartMs == 0) { _bHeldStartMs = now; _bLongFired = false; }
                else if (!_bLongFired && now - _bHeldStartMs >= 680)
                {
                    _bLongFired = true;
                    ActionTriggered?.Invoke(GamepadAction.Home);
                }
            }
            else
            {
                if (_bHeldStartMs > 0 && !_bLongFired)
                    ActionTriggered?.Invoke(GamepadAction.Back);
                _bHeldStartMs = 0;
                _bLongFired = false;
            }

            if ((pressed & A) != 0) ActionTriggered?.Invoke(GamepadAction.Select);
            if ((pressed & Y) != 0) ActionTriggered?.Invoke(GamepadAction.ControlCenter);
            if ((pressed & X) != 0) ActionTriggered?.Invoke(GamepadAction.PlayPause);
            if ((pressed & LEFT_SHOULDER) != 0) ActionTriggered?.Invoke(GamepadAction.VolumeDown);
            if ((pressed & RIGHT_SHOULDER) != 0) ActionTriggered?.Invoke(GamepadAction.VolumeUp);
            if ((pressed & START) != 0) ActionTriggered?.Invoke(GamepadAction.ControlCenter);

            // Delayed single-tap BACK vs immediate double-tap AppSwitcher
            if ((pressed & BACK) != 0)
            {
                if (_pendingSingleBackTapDeadlineMs > 0 && now < _pendingSingleBackTapDeadlineMs)
                {
                    _pendingSingleBackTapDeadlineMs = 0;
                    ActionTriggered?.Invoke(GamepadAction.AppSwitcher);
                }
                else
                {
                    _pendingSingleBackTapDeadlineMs = now + 270;
                }
            }

            _prevButtons = buttons;
        }
        finally
        {
            Interlocked.Exchange(ref _pollingFlag, 0);
        }
    }

    private uint GetState(uint index, out XINPUT_STATE state)
    {
        if (_useFallback) return XInputGetState_910(index, out state);
        try { return XInputGetState_14(index, out state); }
        catch (DllNotFoundException)
        {
            _useFallback = true;
            return XInputGetState_910(index, out state);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons; public byte bLeftTrigger; public byte bRightTrigger;
        public short sThumbLX; public short sThumbLY; public short sThumbRX; public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState_14(uint dwUserIndex, out XINPUT_STATE pState);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState_910(uint dwUserIndex, out XINPUT_STATE pState);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
