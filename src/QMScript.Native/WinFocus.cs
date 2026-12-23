using System.Runtime.InteropServices;

namespace QMScript.Native;

/// <summary>
/// 强制前台与键盘焦点恢复的 Win32 封装。
///
/// 背景：脚本运行时主窗口已隐藏，裸 SetForegroundWindow 常被 Windows 前台锁静默拒绝；
/// 对 STEP 7 这类带停靠面板（ControlBar 子窗口）的 MFC 程序，只恢复顶层窗口还不够，
/// 必须把键盘焦点还给面板内的数据视图，否则自绘表格的选中框不会重绘、后续定位失败。
/// 该方案已在 Go 重写版（v1.2.5/v1.2.6）真机验证。
/// </summary>
public static class WinFocus
{
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;
    private const uint GA_ROOT = 2;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    public static bool IsWindow(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindowNative(hwnd);

    public static IntPtr GetForegroundWindow() => GetForegroundWindowNative();

    public static uint WindowThreadID(IntPtr hwnd) =>
        hwnd == IntPtr.Zero ? 0 : GetWindowThreadProcessId(hwnd, out _);

    public static uint GetWindowProcessId(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    public static uint CurrentThreadID() => GetCurrentThreadId();

    /// <summary>
    /// 还原/显示窗口并强制切到前台。
    /// 标准路径是 AttachThreadInput + SetForegroundWindow；被前台锁拒绝时依次用
    /// BringWindowToTop/SetActiveWindow/SetFocus、SwitchToThisWindow、Topmost 闪现兜底。
    /// </summary>
    public static void ForceForeground(IntPtr hwnd)
    {
        if (!IsWindow(hwnd)) return;
        ShowWindow(hwnd, IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
        SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_SHOWWINDOW);
        if (GetForegroundWindowNative() == hwnd) return;

        IntPtr fore = GetForegroundWindowNative();
        uint fgThread = fore == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fore, out _);
        uint curThread = GetCurrentThreadId();
        bool attached = false;
        if (fore != IntPtr.Zero && fgThread != 0 && fgThread != curThread)
            attached = AttachThreadInput(fgThread, curThread, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            SetActiveWindow(hwnd);
            SetFocus(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(fgThread, curThread, false);
        }

        // 前台锁偶尔仍会拒绝（尤其是进程不是由用户激活时）。
        if (GetForegroundWindowNative() == hwnd) return;
        SwitchToThisWindow(hwnd, true);
        if (GetForegroundWindowNative() == hwnd) return;
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_SHOWWINDOW);
        SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE);
    }

    /// <summary>
    /// 读取指定 GUI 线程当前的键盘焦点窗口（threadID 传 0 表示前台线程）。
    /// GetGUIThreadInfo 是跨进程读取焦点控件的正确方式；拿不到 hwndFocus 时退回 hwndActive。
    /// </summary>
    public static IntPtr FocusWindowOfThread(uint threadId)
    {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(threadId, ref info)) return IntPtr.Zero;
        return info.hwndFocus != IntPtr.Zero ? info.hwndFocus : info.hwndActive;
    }

    /// <summary>把键盘焦点还回指定窗口；跨线程必须临时 AttachThreadInput，否则 SetFocus 无效。</summary>
    public static void RestoreFocus(IntPtr hwnd)
    {
        if (!IsWindow(hwnd)) return;
        uint tid = WindowThreadID(hwnd);
        uint cur = GetCurrentThreadId();
        bool attached = tid != 0 && tid != cur && AttachThreadInput(tid, cur, true);
        try { SetFocus(hwnd); }
        finally { if (attached) AttachThreadInput(tid, cur, false); }
    }

    /// <summary>
    /// 保证面板所在顶层窗口在前台，并把键盘焦点还给面板内的数据视图。
    /// 主框架已在前台时不改 Z 序（避免每轮循环抢焦点）；焦点已在数据视图内时不重复设置。
    /// </summary>
    public static void EnsurePanelFocus(IntPtr panel, IntPtr view)
    {
        if (panel != IntPtr.Zero)
        {
            IntPtr root = GetAncestor(panel, GA_ROOT);
            if (root == IntPtr.Zero) root = panel;
            if (IsWindow(root) && GetForegroundWindowNative() != root)
            {
                ForceForeground(root);
                Thread.Sleep(60);
            }
        }
        if (!IsWindow(view)) return;
        uint tid = WindowThreadID(view);
        if (tid == 0) return;
        IntPtr cur = FocusWindowOfThread(tid);
        // cur 是 view 自身或 view 的后代，说明焦点已经在数据视图里，无需再设置。
        if (cur == view || IsDescendantOf(view, cur)) return;
        RestoreFocus(view);
    }

    /// <summary>判断 child 是否为 ancestor 的后代（含自身）。</summary>
    public static bool IsDescendantOf(IntPtr ancestor, IntPtr child)
    {
        if (ancestor == IntPtr.Zero || child == IntPtr.Zero) return false;
        IntPtr h = child;
        for (int guard = 0; guard < 64 && h != IntPtr.Zero; guard++)
        {
            if (h == ancestor) return true;
            h = GetParent(h);
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "IsWindow")] private static extern bool IsWindowNative(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern IntPtr GetForegroundWindowNative();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
