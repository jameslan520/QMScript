using System.Windows;
using System.Windows.Threading;
using QMScript.Native;

namespace QMScript.App;

/// <summary>
/// 脚本运行期间弹窗（输入框等）前后的窗口与焦点管理。
///
/// 依据 Go 重写版 v1.2.5/v1.2.6 的真机验证结论：
///  - STEP 7 的「全局变量表」是主框架里的停靠面板子窗口，只恢复顶层窗口不够，
///    必须把键盘焦点还回面板内的数据视图，否则选中框不重绘、后续表格定位失败；
///  - 弹窗期间隐藏运行状态窗，避免遮挡输入框或抢焦点；
///  - 弹窗关闭后同步恢复前台与焦点，再放脚本继续执行下一条命令；
///  - 150ms 后再复查一次，避开关闭时在途的窗口消息把前台改回去。
/// </summary>
public static class ScriptDialogFocus
{
    private static IntPtr _runTarget;
    private static RunStatusWindow? _statusWindow;
    private static Window? _mainWindow;
    private static volatile bool _running;
    private static int _dialogDepth;

    /// <summary>脚本开始运行时锁定目标窗口；弹窗期间以它为准，而不是实时前台。</summary>
    public static void BeginRun(IntPtr target, Window mainWindow, RunStatusWindow? statusWindow)
    {
        _runTarget = target;
        _mainWindow = mainWindow;
        _statusWindow = statusWindow;
        _dialogDepth = 0;
        _running = true;
    }

    public static void EndRun()
    {
        _running = false;
        _runTarget = IntPtr.Zero;
        _statusWindow = null;
        _mainWindow = null;
        _dialogDepth = 0;
    }

    /// <summary>在 UI 线程同步弹出一个模态窗口，并在关闭后把前台与焦点还原给运行目标。</summary>
    public static T Show<T>(Func<T> showDialog)
    {
        // 必须在弹窗前抓取：目标顶层窗口，以及它所在线程当前的键盘焦点控件。
        IntPtr target = _runTarget;
        if (!WinFocus.IsWindow(target)) target = WinFocus.GetForegroundWindow();
        IntPtr focus = target != IntPtr.Zero
            ? WinFocus.FocusWindowOfThread(WinFocus.WindowThreadID(target))
            : IntPtr.Zero;

        // 运行状态窗是 Topmost 窗口：弹窗期间先隐藏，避免遮挡或抢焦点。
        // 隐藏后不再重新显示（脚本结束时统一关闭），避免重新显示时再次激活抢走焦点。
        try { _statusWindow?.Hide(); } catch { }

        Interlocked.Increment(ref _dialogDepth);
        T result;
        try
        {
            result = showDialog();
        }
        finally
        {
            Interlocked.Decrement(ref _dialogDepth);
        }

        // 运行中的主窗口应保持隐藏：模态弹窗关闭时 WPF 可能把 Owner 重新显示或置前。
        if (_running && _mainWindow != null)
        {
            try { if (_mainWindow.IsVisible) _mainWindow.Hide(); } catch { }
        }

        // 同步恢复：脚本要等弹窗结果才继续，必须先把前台与焦点还原再放行，
        // 否则紧跟其后的“表格焦点点击”截屏时焦点还没落定。
        if (_running && WinFocus.IsWindow(target))
        {
            if (WinFocus.GetForegroundWindow() != target) WinFocus.ForceForeground(target);
            if (WinFocus.IsWindow(focus)) WinFocus.RestoreFocus(focus);
        }

        // 兜底复查：延迟 150ms 再确认一次；若期间又开了新弹窗（连续输入），
        // 绝不能把前台抢回目标窗口，否则会把焦点从输入框上抢走。
        if (_running && target != IntPtr.Zero)
        {
            IntPtr t = target, f = focus;
            System.Threading.Tasks.Task.Delay(150).ContinueWith(_ =>
            {
                if (!_running || Volatile.Read(ref _dialogDepth) > 0) return;
                if (!WinFocus.IsWindow(t)) return;
                if (WinFocus.GetForegroundWindow() == t) return;
                WinFocus.ForceForeground(t);
                if (WinFocus.IsWindow(f)) WinFocus.RestoreFocus(f);
            });
        }

        return result;
    }
}
