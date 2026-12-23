using System.Runtime.InteropServices;
using System.Text;

namespace QMScript.Native;

public static class Win32
{
    public const int WH_KEYBOARD_LL = 13;
    public const int WH_MOUSE_LL = 14;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_MBUTTONUP = 0x0208;
    public const int WM_MOUSEWHEEL = 0x020A;
    public const int WM_HOTKEY = 0x0312;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint MAPVK_VK_TO_VSC = 0;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION U;
    }

    private static readonly HashSet<string> ExtendedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Up", "Down", "Left", "Right", "Insert", "Delete", "Home", "End", "PageUp", "PageDown",
        "RightCtrl", "RightAlt", "NumEnter"
    };

    private static readonly Dictionary<string, ushort> KeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = 0x11, ["Alt"] = 0x12, ["Shift"] = 0x10, ["Win"] = 0x5B,
        ["Enter"] = 0x0D, ["NumEnter"] = 0x0D, ["Tab"] = 0x09, ["Esc"] = 0x1B, ["Escape"] = 0x1B,
        ["Space"] = 0x20, ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Insert"] = 0x2D,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27,
        ["PrintScreen"] = 0x2C, ["Pause"] = 0x13, ["Apps"] = 0x5D,
        ["RightCtrl"] = 0x11, ["RightAlt"] = 0x12,
        ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73, ["F5"] = 0x74, ["F6"] = 0x75,
        ["F7"] = 0x76, ["F8"] = 0x77, ["F9"] = 0x78, ["F10"] = 0x79, ["F11"] = 0x7A, ["F12"] = 0x7B
    };

    static Win32()
    {
        for (char c = 'A'; c <= 'Z'; c++) KeyMap[c.ToString()] = (ushort)c;
        for (char c = '0'; c <= '9'; c++) KeyMap[c.ToString()] = (ushort)c;
        KeyMap["-"] = 0xBD; KeyMap["="] = 0xBB; KeyMap["["] = 0xDB; KeyMap["]"] = 0xDD;
        KeyMap["\\"] = 0xDC; KeyMap[";"] = 0xBA; KeyMap["'"] = 0xDE; KeyMap[","] = 0xBC;
        KeyMap["."] = 0xBE; KeyMap["/"] = 0xBF; KeyMap["`"] = 0xC0;
    }

    public static ushort ToVk(string key)
    {
        if (KeyMap.TryGetValue(key, out var vk)) return vk;
        if (key.Length == 1)
        {
            int scanned = VkKeyScan(key[0]);
            if (scanned != -1) return (ushort)(scanned & 0xFF);
        }
        return 0;
    }

    public static string ToKeyName(ushort vk)
    {
        foreach (var pair in KeyMap)
        {
            if (pair.Value == vk && pair.Key.Length == 1) return pair.Key.ToUpperInvariant();
        }
        return vk switch
        {
            0x11 => "Ctrl", 0x12 => "Alt", 0x10 => "Shift", 0x5B => "Win", 0x0D => "Enter",
            0x09 => "Tab", 0x1B => "Esc", 0x20 => "Space", 0x08 => "Backspace", 0x2E => "Delete",
            0x2D => "Insert", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
            0x26 => "Up", 0x28 => "Down", 0x25 => "Left", 0x27 => "Right",
            >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
            _ => $"VK_{vk}"
        };
    }

    public static bool IsModifier(ushort vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B;

    public static void SendKey(string key, bool keyUp, bool useScanCode = true)
    {
        ushort vk = ToVk(key);
        if (vk == 0) return;
        var input = new INPUT { type = INPUT_KEYBOARD };
        if (useScanCode)
        {
            ushort scan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);
            input.U.ki.wVk = 0;
            input.U.ki.wScan = scan;
            input.U.ki.dwFlags = KEYEVENTF_SCANCODE | (keyUp ? KEYEVENTF_KEYUP : 0) |
                                 (ExtendedKeys.Contains(key) ? KEYEVENTF_EXTENDEDKEY : 0);
        }
        else
        {
            input.U.ki.wVk = vk;
            input.U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
        }
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    public static void SendUnicodeChar(char ch)
    {
        var down = new INPUT { type = INPUT_KEYBOARD };
        down.U.ki.wScan = ch;
        down.U.ki.dwFlags = KEYEVENTF_UNICODE;
        var up = new INPUT { type = INPUT_KEYBOARD };
        up.U.ki.wScan = ch;
        up.U.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
        SendInput(2, new[] { down, up }, Marshal.SizeOf<INPUT>());
    }

    public static void MoveMouse(int x, int y)
    {
        int width = GetSystemMetrics(SM_CXSCREEN);
        int height = GetSystemMetrics(SM_CYSCREEN);
        int dx = (int)(x * 65535.0 / Math.Max(1, width - 1));
        int dy = (int)(y * 65535.0 / Math.Max(1, height - 1));
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dx = dx;
        input.U.mi.dy = dy;
        input.U.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE;

        // SendInput 的绝对移动在部分系统/焦点状态下会被丢弃（约 1/4 概率），
        // 表现为调用成功但光标停在原地。校验落点，未到位则重试，最后用 SetCursorPos 兜底。
        for (int attempt = 0; attempt < 3; attempt++)
        {
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
            Thread.Sleep(15);
            var pos = GetCursorPosition();
            if (pos.X == x && pos.Y == y) return;
        }

        // 兜底：SetCursorPos 不受输入注入过滤影响，保证最终落到目标
        SetCursorPos(x, y);
    }

    public static void MoveMouseRelative(int dx, int dy)
    {
        // 不能用 MOUSEEVENTF_MOVE 相对移动：它受 Windows「提高指针精确度」（鼠标加速）影响，
        // 发送 23 个单位实际可能移动 40+ 像素，导致按网格行距逐行点击时严重错位。
        // 改为读取当前光标位置 + 偏移 → 走绝对移动（MOUSEEVENTF_ABSOLUTE + SetCursorPos 兜底），
        // 绝对移动不受鼠标加速影响，能保证「相对移动 N 像素」精确等于 N。
        var pos = GetCursorPosition();
        MoveMouse(pos.X + dx, pos.Y + dy);
    }

    public static void MouseButton(bool down, string button)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dwFlags = button switch
        {
            "Right" => down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP,
            "Middle" => down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP,
            _ => down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    public static void MouseWheel(int amount)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dwFlags = MOUSEEVENTF_WHEEL;
        input.U.mi.mouseData = (uint)(amount * 120);
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    public static IntPtr InstallHook(int hookId, HookProc proc)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return SetWindowsHookEx(hookId, proc, process.MainModule!.BaseAddress, 0);
    }

    public static string GetWindowTitle(IntPtr hwnd)
    {
        var builder = new StringBuilder(512);
        GetWindowText(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    public static string GetProcessName(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        try { return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch { return ""; }
    }

    public static POINT GetCursorPosition()
    {
        GetCursorPos(out POINT point);
        return point;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern int VkKeyScan(char ch);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ---- 原生剪贴板（供无 WPF 窗口的子进程使用，替代 System.Windows.Clipboard）----
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    /// <summary>读取剪贴板 Unicode 文本；失败返回空串。</summary>
    public static string GetClipboardText()
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero)) { System.Threading.Thread.Sleep(30); continue; }
            try
            {
                IntPtr hMem = GetClipboardData(CF_UNICODETEXT);
                if (hMem == IntPtr.Zero) return "";
                IntPtr ptr = GlobalLock(hMem);
                if (ptr == IntPtr.Zero) return "";
                try { return Marshal.PtrToStringUni(ptr) ?? ""; }
                finally { GlobalUnlock(hMem); }
            }
            finally { CloseClipboard(); }
        }
        return "";
    }

    /// <summary>写入剪贴板 Unicode 文本；失败返回 false。</summary>
    public static bool SetClipboardText(string text)
    {
        text ??= "";
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero)) { System.Threading.Thread.Sleep(30); continue; }
            try
            {
                if (!EmptyClipboard()) return false;
                int chars = text.Length + 1;
                IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(chars * 2));
                if (hMem == IntPtr.Zero) return false;
                IntPtr ptr = GlobalLock(hMem);
                if (ptr == IntPtr.Zero) return false;
                try { Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length); Marshal.WriteInt16(ptr, text.Length * 2, 0); }
                finally { GlobalUnlock(hMem); }
                return SetClipboardData(CF_UNICODETEXT, hMem) != IntPtr.Zero;
            }
            finally { CloseClipboard(); }
        }
        return false;
    }
}
