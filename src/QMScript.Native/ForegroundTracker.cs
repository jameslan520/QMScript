namespace QMScript.Native;

public sealed class ForegroundTracker
{
    private readonly IntPtr _selfHandle;
    private readonly uint _selfPid = (uint)Environment.ProcessId;
    private IntPtr _lastExternal;
    private IntPtr _lastFocus;

    public ForegroundTracker(IntPtr selfHandle) => _selfHandle = selfHandle;

    public void Refresh()
    {
        var foreground = WinFocus.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return;
        // 忽略本程序自己的主窗口与弹窗（输入框等），它们不是脚本要操作的目标窗口。
        if (foreground == _selfHandle) return;
        if (WinFocus.GetWindowProcessId(foreground) == _selfPid) return;
        _lastExternal = foreground;
        _lastFocus = WinFocus.FocusWindowOfThread(WinFocus.WindowThreadID(foreground));
    }

    public IntPtr GetTarget()
    {
        var foreground = WinFocus.GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground != _selfHandle &&
            WinFocus.GetWindowProcessId(foreground) != _selfPid)
            return foreground;
        return _lastExternal;
    }

    /// <summary>目标窗口所在线程当前的键盘焦点控件；缓存命中时用记录值，否则实时读取。</summary>
    public IntPtr GetTargetFocus()
    {
        var target = GetTarget();
        if (target == IntPtr.Zero) return IntPtr.Zero;
        if (target == _lastExternal && WinFocus.IsWindow(_lastFocus)) return _lastFocus;
        return WinFocus.FocusWindowOfThread(WinFocus.WindowThreadID(target));
    }

    public void EnsureTargetForeground()
    {
        var target = GetTarget();
        if (!WinFocus.IsWindow(target)) return;
        if (WinFocus.GetForegroundWindow() != target) WinFocus.ForceForeground(target);
        // 焦点还回目标窗口里的原控件：停靠面板类程序（如 STEP 7 全局变量表）只置前主框架不够。
        var focus = GetTargetFocus();
        if (WinFocus.IsWindow(focus)) WinFocus.RestoreFocus(focus);
    }

    public string TargetTitle
    {
        get
        {
            var target = GetTarget();
            return target == IntPtr.Zero ? "" : Win32.GetWindowTitle(target);
        }
    }

    public string TargetProcess
    {
        get
        {
            var target = GetTarget();
            return target == IntPtr.Zero ? "" : Win32.GetProcessName(target);
        }
    }
}
