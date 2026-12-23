using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using QMScript.Core;

namespace QMScript.Native;

/// <summary>
/// Windows 窗口操作实现：枚举/查找窗口、激活、关闭、最小化/最大化/还原、移动调整大小、隐藏/显示。
/// 同时供“获取窗口句柄”工具窗口枚举顶层窗口使用。
/// </summary>
public sealed class WindowManager : IWindowManager
{
    private const int SW_HIDE = 0;
    private const int SW_SHOWNORMAL = 1;
    private const int SW_SHOWMINIMIZED = 2;
    private const uint GA_ROOT = 2;
    private const int SW_MAXIMIZE = 3;
    private const int SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x0010;

    public bool Activate(IntPtr handle)
    {
        try
        {
            if (!IsWindow(handle)) return false;
            // 子窗口句柄不能直接置前台，先提升到根窗口；且不调用 SW_SHOWNORMAL，
            // 避免把用户最大化的窗口还原成普通窗口。
            IntPtr target = GetAncestor(handle, GA_ROOT);
            if (target == IntPtr.Zero) target = handle;
            if (IsIconic(target)) ShowWindow(target, SW_RESTORE);
            // 裸 SetForegroundWindow 常被前台锁拒绝，改用强前台（AttachThreadInput + 兜底）。
            WinFocus.ForceForeground(target);
            // 传入停靠面板子窗口（如 STEP 7「全局变量表」）时，还要把焦点还给面板内数据视图，
            // 否则主框架虽置前，活动窗格仍是主编辑区，表格选中框不会重绘。
            if (handle != target && WinFocus.IsWindow(handle))
            {
                IntPtr view = GridCellLocator.FindDataViewHandle(handle);
                if (view != IntPtr.Zero) WinFocus.RestoreFocus(view);
                else WinFocus.RestoreFocus(handle);
            }
            return WinFocus.GetForegroundWindow() == target;
        }
        catch { return false; }
    }

    public bool Close(IntPtr handle)
    {
        try { return PostMessage(handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
        catch { return false; }
    }

    public bool Minimize(IntPtr handle)
    {
        try { ShowWindow(handle, SW_SHOWMINIMIZED); return true; }
        catch { return false; }
    }

    public bool Maximize(IntPtr handle)
    {
        try { ShowWindow(handle, SW_MAXIMIZE); return true; }
        catch { return false; }
    }

    public bool Restore(IntPtr handle)
    {
        try { ShowWindow(handle, SW_RESTORE); return true; }
        catch { return false; }
    }

    public bool Move(IntPtr handle, int x, int y, int width, int height)
    {
        try
        {
            if (width <= 0 || height <= 0) return MoveWindow(handle, x, y, 800, 600, true);
            return MoveWindow(handle, x, y, width, height, true);
        }
        catch { return false; }
    }

    public bool Hide(IntPtr handle)
    {
        try { ShowWindow(handle, SW_HIDE); return true; }
        catch { return false; }
    }

    public bool Show(IntPtr handle)
    {
        try { ShowWindow(handle, SW_SHOWNORMAL); return true; }
        catch { return false; }
    }

    public IntPtr Foreground() => GetForegroundWindow();

    public IntPtr FindByHandle(string handleText)
    {
        string text = (handleText ?? "").Trim();
        if (text.Length == 0) return IntPtr.Zero;
        long value;
        try
        {
            value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? Convert.ToInt64(text[2..], 16)
                : long.Parse(text);
        }
        catch { return IntPtr.Zero; }
        IntPtr handle = new IntPtr(value);
        return IsWindow(handle) ? handle : IntPtr.Zero;
    }

    public IntPtr FindByTitle(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            string title = GetTitle(h);
            if (title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        if (found != IntPtr.Zero) return found;

        // 顶层找不到再遍历可见顶层窗口的可见子窗口：停靠面板（如 STEP 7「全局变量表」）
        // 是主框架下的 ControlBar 子窗口，标题不会出现在顶层窗口枚举里。
        EnumWindows((top, _) =>
        {
            if (!IsWindowVisible(top)) return true;
            EnumChildWindows(top, (h, _) =>
            {
                if (!IsWindowVisible(h)) return true;
                string title = GetTitle(h);
                if (title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    public IntPtr FindByProcess(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            string process = GetProcessName(h);
            if (process.Contains(keyword, StringComparison.OrdinalIgnoreCase)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>枚举可见的顶层窗口，供“获取窗口句柄”工具使用。</summary>
    public List<WindowInfo> EnumerateWindows()
    {
        var list = new List<WindowInfo>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            string title = GetTitle(h);
            if (string.IsNullOrWhiteSpace(title)) return true;
            list.Add(new WindowInfo
            {
                Handle = h,
                HandleDecimal = h.ToInt64().ToString(),
                HandleHex = "0x" + h.ToInt64().ToString("X"),
                Title = title,
                ClassName = GetClassName(h),
                ProcessName = GetProcessName(h)
            });
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// 枚举顶层窗口及其子控件树，供“获取窗口句柄”工具展示细粒度句柄。
    /// 每个根窗口最多展开 2000 个子窗口，防止异常程序导致界面卡死。
    /// </summary>
    public List<WindowInfo> EnumerateWindowTree(bool includeChildren = true)
    {
        var roots = new List<WindowInfo>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            string process = GetProcessName(h);
            var info = CreateInfo(h, process);
            if (includeChildren) info.Children = EnumerateChildren(h, process, 0);
            roots.Add(info);
            return true;
        }, IntPtr.Zero);
        return roots;
    }

    private static List<WindowInfo> EnumerateChildren(IntPtr root, string process, int depth)
    {
        if (depth > 12) return [];
        var all = new List<WindowInfo>();
        EnumChildWindows(root, (h, _) =>
        {
            if (all.Count < 2000) all.Add(CreateInfo(h, process));
            return true;
        }, IntPtr.Zero);

        var byHandle = new Dictionary<IntPtr, WindowInfo>();
        foreach (var info in all) byHandle.TryAdd(info.Handle, info);

        var result = new List<WindowInfo>();
        foreach (var info in all)
        {
            IntPtr parent = GetParent(info.Handle);
            if (parent == root || !byHandle.TryGetValue(parent, out var parentInfo))
                result.Add(info);
            else
                parentInfo.Children.Add(info);
        }
        return result;
    }

    private static WindowInfo CreateInfo(IntPtr h, string process)
    {
        if (string.IsNullOrEmpty(process)) process = GetProcessName(h);
        var rect = new RECT();
        GetWindowRect(h, ref rect);
        return new WindowInfo
        {
            Handle = h,
            HandleDecimal = h.ToInt64().ToString(),
            HandleHex = "0x" + h.ToInt64().ToString("X"),
            Title = GetTitle(h),
            ClassName = GetClassName(h),
            ProcessName = process,
            Bounds = $"{rect.Left},{rect.Top} {rect.Right - rect.Left}x{rect.Bottom - rect.Top}"
        };
    }

    /// <summary>获取指定屏幕坐标点下的窗口句柄（用于鼠标点选拾取）。</summary>
    public IntPtr WindowFromPoint(int x, int y) => WindowFromPointNative(new POINT { X = x, Y = y });

    public static string GetTitle(IntPtr handle)
    {
        var sb = new StringBuilder(1024);
        GetWindowText(handle, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>根据句柄构造完整的窗口信息（含类名、进程、矩形）。</summary>
    public WindowInfo GetInfo(IntPtr handle) => CreateInfo(handle, GetProcessName(handle));

    private static string GetClassName(IntPtr handle)
    {
        var sb = new StringBuilder(256);
        GetClassNameNative(handle, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string GetProcessName(IntPtr handle)
    {
        try
        {
            GetWindowThreadProcessId(handle, out uint pid);
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return ""; }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, ref RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr h, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder text, int count);
    [DllImport("user32.dll", EntryPoint = "GetClassName", CharSet = CharSet.Unicode)] private static extern int GetClassNameNative(IntPtr h, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", EntryPoint = "WindowFromPoint")] private static extern IntPtr WindowFromPointNative(POINT point);
}

public sealed class WindowInfo
{
    public IntPtr Handle { get; set; }
    public string HandleDecimal { get; set; } = "";
    public string HandleHex { get; set; } = "";
    public string Title { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string Bounds { get; set; } = "";
    public List<WindowInfo> Children { get; set; } = [];
}
