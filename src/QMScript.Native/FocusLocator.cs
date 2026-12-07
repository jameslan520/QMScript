using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Interop.UIAutomationClient;
using QMScript.Core;

namespace QMScript.Native;

/// <summary>
/// 通过 Windows UI Automation 获取键盘焦点所在元素的屏幕位置。
/// 典型场景：表格单元格获得焦点时，把鼠标移到该单元格的中心再执行点击。
/// </summary>
public sealed class FocusLocator : IFocusLocator
{
    public bool TryGetFocusPoint(FocusMoveMode mode, int timeoutMs, out int x, out int y)
    {
        x = y = 0;
        var automation = new CUIAutomation();
        var sw = Stopwatch.StartNew();
        int limit = Math.Max(0, timeoutMs);

        do
        {
            try
            {
                // 电子表格（WPS/Excel）的单元格是自绘的，UIA 只能看到整个表格视图。
                // 优先用 COM 读取当前选中单元格的精确屏幕坐标。
                // 进程名优先取 UIA 焦点元素的 PID（即使运行状态窗口显示，焦点仍指向目标应用），
                // 其次取前台窗口进程。
                string focusProcess = GetFocusedProcessName(automation);
                if (string.IsNullOrEmpty(focusProcess))
                {
                    var foreground = GetForegroundWindow();
                    focusProcess = foreground == IntPtr.Zero ? "" : GetProcessName(foreground);
                }
                if (SpreadsheetFocusLocator.TryGetActiveCellCenter(focusProcess, out x, out y)) return true;

                if (TryOnce(automation, mode, out x, out y)) return true;
            }
            catch
            {
                // 焦点切换过程中 COM 调用可能暂时失败，等待后重试
            }

            if (sw.ElapsedMilliseconds >= limit) break;
            Thread.Sleep(40);
        } while (true);

        x = y = 0;
        return false;
    }

    private static bool TryOnce(IUIAutomation automation, FocusMoveMode mode, out int x, out int y)
    {
        x = y = 0;
        var element = automation.GetFocusedElement();
        if (element == null) return false;

        // 某些元素（如文档、虚拟化容器）矩形为空，向上找最近的有边界的祖先
        for (int level = 0; level < 8 && element != null; level++)
        {
            var rect = element.CurrentBoundingRectangle;
            if (rect.right > rect.left && rect.bottom > rect.top)
            {
                x = (rect.left + rect.right) / 2;
                y = (rect.top + rect.bottom) / 2;

                if (mode == FocusMoveMode.ClickablePoint &&
                    element.GetClickablePoint(out var point) != 0 &&
                    (point.x != 0 || point.y != 0))
                {
                    x = point.x;
                    y = point.y;
                }
                return true;
            }
            element = automation.ControlViewWalker?.GetParentElement(element);
        }
        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    private static string GetProcessName(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return ""; }
    }

    private static string GetFocusedProcessName(IUIAutomation automation)
    {
        try
        {
            var el = automation.GetFocusedElement();
            return el == null ? "" : Process.GetProcessById(el.CurrentProcessId).ProcessName;
        }
        catch { return ""; }
    }
}
