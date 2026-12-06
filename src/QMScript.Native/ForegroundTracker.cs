namespace QMScript.Native;

public sealed class ForegroundTracker
{
    private readonly IntPtr _selfHandle;
    private IntPtr _lastExternal;

    public ForegroundTracker(IntPtr selfHandle) => _selfHandle = selfHandle;

    public void Refresh()
    {
        var foreground = Win32.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return;
        if (foreground != _selfHandle) _lastExternal = foreground;
    }

    public IntPtr GetTarget()
    {
        var foreground = Win32.GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground != _selfHandle) return foreground;
        return _lastExternal;
    }

    public void EnsureTargetForeground()
    {
        var target = GetTarget();
        if (target != IntPtr.Zero && target != Win32.GetForegroundWindow()) Win32.SetForegroundWindow(target);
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
