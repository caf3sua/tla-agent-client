using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace MonitorAgent.UI.Helpers;

public sealed class NativeInputHelper : IDisposable
{
    // ---------------- GetLastInputInfo (Idle Detection in User Session) ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    public static int GetUserIdleSeconds()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii))
            return 0;

        uint tickCount = unchecked((uint)Environment.TickCount);
        uint idleMs = unchecked(tickCount - lii.dwTime);
        return (int)(idleMs / 1000);
    }

    // ---------------- Global Low-Level Keyboard Hook (WH_KEYBOARD_LL) ----------------

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int LLKHF_ALTDOWN = 0x20;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;     // Alt
    private const int VK_SHIFT = 0x10;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_TAB = 0x09;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_F4 = 0x73;

    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;

    public bool BlockSystemKeys { get; set; }
    public string SecretHotkeySpec { get; set; } = "Ctrl+Alt+Shift+U";
    public event Action? SecretHotkeyPressed;

    private DateTime _lastHotkeyTriggerUtc = DateTime.MinValue;

    public NativeInputHelper()
    {
        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(curModule?.ModuleName), 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)kb.vkCode;

            bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0 || (kb.flags & LLKHF_ALTDOWN) != 0;
            bool shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

            // 1. Always check Secret Parent Hotkey first (works both on Desktop and on Fullscreen Lock Screen!)
            if (MatchesSecretHotkey(vk, ctrl, alt, shift))
            {
                if ((DateTime.UtcNow - _lastHotkeyTriggerUtc).TotalMilliseconds > 800)
                {
                    _lastHotkeyTriggerUtc = DateTime.UtcNow;
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => SecretHotkeyPressed?.Invoke());
                }
                return (IntPtr)1;
            }

            // 2. Block escape shortcuts while Fullscreen Lock Screen is active
            if (BlockSystemKeys)
            {
                bool isWinKey = vk == VK_LWIN || vk == VK_RWIN;
                bool isAltTab = alt && vk == VK_TAB;
                bool isAltF4 = alt && vk == VK_F4;
                bool isAltEsc = alt && vk == VK_ESCAPE;
                bool isCtrlEsc = ctrl && vk == VK_ESCAPE;

                if (isWinKey || isAltTab || isAltF4 || isAltEsc || isCtrlEsc)
                {
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private bool MatchesSecretHotkey(int vkCode, bool ctrlDown, bool altDown, bool shiftDown)
    {
        if (string.IsNullOrWhiteSpace(SecretHotkeySpec))
            return false;

        bool reqCtrl = false, reqAlt = false, reqShift = false;
        Key? targetKey = null;

        var tokens = SecretHotkeySpec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                reqCtrl = true;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                reqAlt = true;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                reqShift = true;
            }
            else if (Enum.TryParse<Key>(token, ignoreCase: true, out var parsedKey))
            {
                targetKey = parsedKey;
            }
        }

        if (targetKey == null)
            return false;

        int expectedVk = KeyInterop.VirtualKeyFromKey(targetKey.Value);
        return vkCode == expectedVk && ctrlDown == reqCtrl && altDown == reqAlt && shiftDown == reqShift;
    }

    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
