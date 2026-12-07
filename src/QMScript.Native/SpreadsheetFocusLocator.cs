using System.Runtime.InteropServices;

namespace QMScript.Native;

/// <summary>
/// 通过 COM 自动化读取电子表格（WPS 表格 / Excel）当前选中单元格的精确屏幕位置。
/// WPS/Excel 的单元格是自绘的，不会通过 UI Automation 暴露独立矩形，
/// UIA 的焦点元素往往是整个表格视图，取中心会严重偏离实际选中的单元格。
/// 本类用运行中的表格应用 COM 接口（KET.Application / Excel.Application）读取 ActiveCell，
/// 再换算为屏幕像素坐标。仅使用运行时动态调用，不引用任何 Office 互操作程序集。
/// </summary>
/// <remarks>
/// 坐标换算要点：cell.Left/Top/Width/Height 的单位是"磅(point)"，1 point = DPI/72 像素。
/// PointsToScreenPixelsX/Y(0) 能给出工作表原点的正确屏幕像素位置，但 WPS 表格中该方法的
/// 斜率是 1.0（把 point 当 pixel 用），直接用 PointsToScreenPixelsX(center) 会偏左上约 1/4。
/// 因此这里做自校准：测出 P2S 的实际斜率，与真实 DPI/72 比较，若为 1.0 则手动补偿缩放。
/// Excel 的 P2S 斜率正常（=DPI/72），此时直接使用其返回值，避免二次缩放。
/// </remarks>
public static class SpreadsheetFocusLocator
{
    /// <summary>尝试获取表格当前选中单元格的屏幕中心。</summary>
    /// <param name="foregroundProcess">当前前台窗口进程名，用于确认表格是否为前台应用。</param>
    public static bool TryGetActiveCellCenter(string foregroundProcess, out int x, out int y)
    {
        x = y = 0;
        if (!IsSpreadsheetProcess(foregroundProcess)) return false;

        // WPS 表格注册为 KET.Application；Excel 为 Excel.Application（WPS 也兼容该 ProgID）
        foreach (var progId in new[] { "KET.Application", "Excel.Application" })
        {
            object? app = null;
            try
            {
                app = GetActiveComObject(progId);
                if (app == null) continue;

                dynamic dapp = app;
                dynamic cell = dapp.ActiveCell;
                if (cell == null) continue;

                // 跳过合并单元格/图形等非单元格对象：Left/Top/Width/Height 读取会失败
                double left = cell.Left, top = cell.Top;
                double width = cell.Width, height = cell.Height;
                if (width <= 0 || height <= 0) continue;

                dynamic window = dapp.ActiveWindow;
                if (window == null) continue;

                double cx = left + width / 2.0;
                double cy = top + height / 2.0;

                // 原点（工作表 A1 左上角）的屏幕像素位置 —— 这个值是准确的
                int originX = window.PointsToScreenPixelsX(0);
                int originY = window.PointsToScreenPixelsY(0);

                // 测量 P2S 的斜率：输入 100 point 时像素增量 / 100
                int probeX = window.PointsToScreenPixelsX(100);
                int probeY = window.PointsToScreenPixelsY(100);
                double slopeX = (probeX - originX) / 100.0;
                double slopeY = (probeY - originY) / 100.0;

                // 真实的 point→pixel 比例 = DPI / 72（96 DPI 下为 1.333）
                IntPtr hwnd = GetComWindowHandle(window);
                if (hwnd == IntPtr.Zero) hwnd = GetForegroundWindow();
                double trueScale = GetWindowDpi(hwnd) / 72.0;

                int sx, sy;
                if (Math.Abs(slopeX - trueScale) < 0.2 && Math.Abs(slopeY - trueScale) < 0.2)
                {
                    // P2S 斜率正常（Excel）：直接用它的换算结果
                    sx = window.PointsToScreenPixelsX(cx);
                    sy = window.PointsToScreenPixelsY(cy);
                }
                else
                {
                    // P2S 斜率异常（WPS 恒为 1.0）：原点 + point × 真实缩放
                    sx = (int)Math.Round(originX + cx * trueScale);
                    sy = (int)Math.Round(originY + cy * trueScale);
                }

                if (sx == 0 && sy == 0) continue;
                x = sx;
                y = sy;
                return true;
            }
            catch
            {
                // 该 ProgID 不可用或当前无选中单元格，尝试下一个
            }
            finally
            {
                if (app != null) Marshal.ReleaseComObject(app);
            }
        }
        return false;
    }

    private static IntPtr GetComWindowHandle(dynamic window)
    {
        try
        {
            object hwndObj = window.Hwnd;
            long h = Convert.ToInt64(hwndObj);
            return h > 0 && h <= int.MaxValue ? new IntPtr(h) : IntPtr.Zero;
        }
        catch { return IntPtr.Zero; }
    }

    private static uint GetWindowDpi(IntPtr hwnd)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi > 0) return dpi;
        }
        catch { }
        try
        {
            IntPtr dc = GetDC(hwnd);
            int dpi = GetDeviceCaps(dc, LOGPIXELSX);
            ReleaseDC(hwnd, dc);
            if (dpi > 0) return (uint)dpi;
        }
        catch { }
        return 96;
    }

    private static bool IsSpreadsheetProcess(string process)
    {
        if (string.IsNullOrWhiteSpace(process)) return false;
        return process.Equals("et", StringComparison.OrdinalIgnoreCase)       // WPS 表格
            || process.Equals("excel", StringComparison.OrdinalIgnoreCase)    // Microsoft Excel
            || process.Equals("wps", StringComparison.OrdinalIgnoreCase);     // WPS 集成窗口
    }

    private static object? GetActiveComObject(string progId)
    {
        int hr = CLSIDFromProgID(progId, out var clsid);
        if (hr != 0) return null;
        hr = GetActiveObject(ref clsid, IntPtr.Zero, out object obj);
        return hr == 0 ? obj : null;
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string progId, out Guid clsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppvObj);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr dc, int index);

    private const int LOGPIXELSX = 88;
}
