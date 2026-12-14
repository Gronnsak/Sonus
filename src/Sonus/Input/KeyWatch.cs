using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Sonus.Input;

/// Watches one key system-wide for Fade (push to talk): a low-level keyboard hook (WH_KEYBOARD_LL) on a thread of its
/// own sees the key go down and up without taking it from other programs. RegisterHotKey can't do that: it reports no
/// key-up, and only one program can have a key (the push-to-talk program may already have it as its hotkey).
/// The hook only compares a number and posts to the UI thread: every keystroke on the PC waits for it, and Windows
/// drops a hook that keeps it waiting. It never swallows a key.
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

    /// On the UI thread: the key went down (true) or up (false).
    public event Action<bool>? KeyChanged;
    event Action<int>? Captured;

    public KeyWatch(int key, Dispatcher dispatcher)
    {
        _key = key;
        _dispatcher = dispatcher;
        _proc = OnKey;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Sonus key watch" };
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
        IntPtr hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) Log.Write($"keyboard hook failed: error {Marshal.GetLastWin32Error()}");
        ready.Set();
        if (hook == IntPtr.Zero) return;
        // The hook is called from inside GetMessage on this thread
        while (!_disposed && GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }

    IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int vk = Marshal.ReadInt32(lParam);              // KBDLLHOOKSTRUCT.vkCode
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
    const uint WM_QUIT = 0x12;

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct Msg { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out Msg msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
