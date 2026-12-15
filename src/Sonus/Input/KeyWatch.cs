using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Sonus.Input;

/// Watches one key system-wide for Fade (push to talk): a low-level keyboard hook (WH_KEYBOARD_LL) on a thread of its
/// own sees the key go down and up without taking it from other programs. RegisterHotKey can't do that: it reports no
/// key-up, and only one program can have a key (the push-to-talk program may already have it as its hotkey). Raw input
/// can't either: Windows makes it after the hotkeys, so of a key another program has as its hotkey it only sees the
/// key-up. The hook only compares a number and posts to the UI thread: every keystroke on the PC waits for it. It never
/// swallows a key.
///
/// Windows drops a hook that keeps a keystroke waiting too long, silently (after a start with Windows no key press
/// reached Sonus all day). So the hook is compiled before the first keystroke, its thread runs at high priority, and
/// raw input watches it: every keystroke reaches raw input after the hooks have seen it, so one a second newer than
/// the last the hook saw means the hook is gone, and it is put back.
public sealed class KeyWatch : IDisposable
{
    public const int VkEscape = 0x1B;

    readonly Dispatcher _dispatcher;
    readonly HookProc _proc;            // kept in a field: the hook calls it for as long as it is installed
    readonly int _key;                  // -1: report the next key pressed (Capture)
    readonly Thread _thread;
    uint _threadId;
    volatile bool _down;
    bool _reported;                     // hook thread only
    volatile bool _disposed;
    IntPtr _hook;                       // hook thread only
    uint _lastKeyTime;                  // time of the last keystroke the hook saw (GetTickCount ms), hook thread only
    long _lastRehook = -RehookGapMs;
    int _rehooks;

    const int DroppedAfterMs = 1000, RehookGapMs = 5000;

    /// On the UI thread: the key went down (true) or up (false).
    public event Action<bool>? KeyChanged;
    event Action<int>? Captured;

    /// Times the hook was found dropped and put back (developer aids).
    public int Rehooks => Volatile.Read(ref _rehooks);

    public KeyWatch(int key, Dispatcher dispatcher)
    {
        _key = key;
        _dispatcher = dispatcher;
        _proc = OnKey;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Sonus key watch", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait(2000);
    }

    /// For choosing a key: done gets the next key pressed anywhere (on the UI thread), then the watch stops.
    public static KeyWatch Capture(Dispatcher dispatcher, Action<int> done)
    {
        var w = new KeyWatch(-1, dispatcher);
        w.Captured += vk => { w.Dispose(); done(vk); };
        return w;
    }

    /// After a key-up that never came: the next key-down counts again (not as the held key repeating).
    public void ForgetDown() => _down = false;

    /// Developer aid: takes the hook away without telling the watch, as Windows does.
    internal void DropHook()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_DROP_HOOK, IntPtr.Zero, IntPtr.Zero);
    }

    /// "F13", "Pause", ...
    public static string KeyName(int vk) => vk switch
    {
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        <= 0 => "None",
        _ => System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk).ToString(),
    };

    /// Keys used for typing or shortcuts: holding one would lower the sound all the time.
    public static bool IsTypingKey(int vk) =>
        vk is 0x08 or 0x09 or 0x0D or 0x20 or (>= 0x10 and <= 0x12) or (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A)
            or (>= 0x5B and <= 0x5C) or (>= 0xA0 and <= 0xA5) or (>= 0xBA and <= 0xE2);

    void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);            // gives this thread its message queue (for WM_QUIT)
        // Compiled now, not at the first keystroke: while Windows starts, that can take long enough to lose the hook
        RuntimeHelpers.PrepareMethod(typeof(KeyWatch).GetMethod(nameof(OnKey), BindingFlags.Instance | BindingFlags.NonPublic)!.MethodHandle);
        Marshal.Prelink(typeof(KeyWatch).GetMethod(nameof(CallNextHookEx), BindingFlags.Static | BindingFlags.NonPublic)!);
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Write($"keyboard hook failed: error {Marshal.GetLastWin32Error()}");
        _lastKeyTime = (uint)Environment.TickCount;
        IntPtr window = _hook != IntPtr.Zero && _key > 0 ? WatchHook() : IntPtr.Zero;
        ready.Set();
        if (_hook == IntPtr.Zero) return;
        // The hook is called from inside GetMessage on this thread
        while (!_disposed && GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_INPUT) CheckHook(msg.time);
            else if (msg.message == WM_DROP_HOOK) UnhookWindowsHookEx(_hook);
            DispatchMessage(ref msg);                        // WM_INPUT: the window's default handling frees it
        }
        UnhookWindowsHookEx(_hook);
        if (window != IntPtr.Zero) DestroyWindow(window);
    }

    /// Raw input of every keystroke, to a message-only window of this thread, also while Sonus is in the background.
    /// Only the watch of a chosen key does this (a process has one raw input window; Capture doesn't need it).
    IntPtr WatchHook()
    {
        IntPtr window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        var keyboard = new[] { new RawInputDevice { UsagePage = 1, Usage = 6, Flags = RIDEV_INPUTSINK, Target = window } };
        if (window == IntPtr.Zero || !RegisterRawInputDevices(keyboard, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            Log.Write($"fade: can't watch the keyboard hook: error {Marshal.GetLastWin32Error()}");
        return window;
    }

    /// A keystroke reached raw input: if the hook saw none in the second before it, Windows has dropped the hook.
    void CheckHook(uint keyTime)
    {
        if (unchecked((int)(keyTime - _lastKeyTime)) < DroppedAfterMs) return;
        long now = Environment.TickCount64;
        if (now - _lastRehook < RehookGapMs) return;           // a window whose keys the hook can't see (an elevated one)
        _lastRehook = now;
        _lastKeyTime = keyTime;
        IntPtr fresh = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (fresh == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);                            // Windows may have taken it already
        _hook = fresh;
        if (Interlocked.Increment(ref _rehooks) <= 20) Log.Write("fade: Windows had dropped the keyboard hook: put back");
    }

    IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int vk = Marshal.ReadInt32(lParam);              // KBDLLHOOKSTRUCT.vkCode
            _lastKeyTime = (uint)Marshal.ReadInt32(lParam, 12);   // .time
            int msg = (int)wParam;
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            if (_key < 0)
            {
                if (down && !_reported)
                {
                    _reported = true;
                    _dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => Captured?.Invoke(vk)));
                }
            }
            else if (vk == _key && down != _down)
            {
                _down = down;                                // a held key repeats its key-down: only changes go on
                _dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => { if (!_disposed) KeyChanged?.Invoke(down); }));
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    const uint WM_QUIT = 0x12, WM_INPUT = 0xFF, WM_DROP_HOOK = 0x8001, RIDEV_INPUTSINK = 0x100;
    static readonly IntPtr HWND_MESSAGE = new(-3);

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct Msg { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out Msg msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Msg msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(int exStyle, string className, string? name, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
