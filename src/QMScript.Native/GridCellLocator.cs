using System.Runtime.InteropServices;
using System.Text;
using QMScript.Core;

namespace QMScript.Native;

/// <summary>
/// 定位自绘表格（如 STEP 7-Micro/WIN SMART 全局变量表）当前选中单元格的屏幕中心。
///
/// 背景：这类 MFC 自绘网格不向 UIA/MSAA 暴露"当前单元格"（UIA 树为空、MSAA accFocus 会崩溃），
/// 因此改为截图识别：选中格有一条深色实线边框，表现为"两条等长深色横线 + 左右深色竖线闭合"。
/// 定位锚点是窗口标题（如"全局变量表"），与窗口停靠方向（左/右/下）无关。
///
/// 与 Go 重写版对齐的关键点：
///  - 优先用 PrintWindow(PW_RENDERFULLCONTENT) 抓数据视图自身内容，被遮挡也能拿到画面；
///  - 识别前保证面板所在顶层窗口在前台、并把焦点还给数据视图；
///  - 最多 3 轮重试，避开关闭弹窗后前台短暂被抢的竞争；
///  - 深色阈值 150，兼容 V3 选中框底边约 114 的立体边。
/// </summary>
public sealed class GridCellLocator : IGridCellLocator
{
    private readonly object _lock = new();
    private IntPtr _lastPanel;
    private IntPtr _lastView;

    static GridCellLocator()
    {
        // 确保屏幕坐标与窗口矩形都用物理像素；若进程（如 WPF 主程序）已设置更高
        // 级别的 DPI 感知，此调用会失败但无副作用，可安全忽略。
        try { SetProcessDPIAware(); } catch { }
    }

    /// <summary>点击前复查：把面板所在顶层窗口恢复前台并把焦点还给数据视图。</summary>
    public void EnsureForeground()
    {
        IntPtr panel, view;
        lock (_lock) { panel = _lastPanel; view = _lastView; }
        if (panel != IntPtr.Zero) WinFocus.EnsurePanelFocus(panel, view);
    }

    public bool TryLocate(string titleKeyword, out int x, out int y, out string message, string viewClass = "AfxWnd")
    {
        x = y = 0;
        message = "";
        if (string.IsNullOrWhiteSpace(titleKeyword))
        {
            message = "表格标题为空";
            return false;
        }
        try
        {
            // 1) 按标题定位表格窗格（Afx:ControlBar），顶层找不到再到可见顶层窗口的后代里找
            IntPtr panel = FindPanel(titleKeyword);
            if (panel == IntPtr.Zero)
            {
                message = $"未找到标题包含“{titleKeyword}”的表格窗口";
                return false;
            }

            // 2) 在窗格里优先选最深的纯数据视图 AfxWnd*（排除含标签栏的外壳）
            IntPtr view;
            RectangleF rect;
            if (!TryGetDataView(panel, viewClass, out view, out rect))
            {
                view = IntPtr.Zero;
                rect = GetWindowRectF(panel);
            }
            lock (_lock) { _lastPanel = panel; _lastView = view; }

            int width = rect.Width, height = rect.Height;
            if (width <= 0 || height <= 0)
            {
                message = "表格窗口尺寸无效";
                return false;
            }

            // 3) 最多 3 轮：每轮先保证面板前台与数据视图焦点，再抓图识别选中框
            RectangleF? box = null;
            for (int attempt = 0; attempt < 3 && box == null; attempt++)
            {
                WinFocus.EnsurePanelFocus(panel, view);
                int stride = 0, rows = 0;
                byte[]? pixels = null;
                if (view != IntPtr.Zero && TryPrintWindow(view, out stride, out rows, out byte[] printed))
                {
                    pixels = printed;
                }
                else if (TryCaptureScreen(rect.X, rect.Y, width, height, out stride, out rows, out byte[] screen))
                {
                    pixels = screen;
                }
                if (pixels != null)
                    box = RecognizeSelectedBox(pixels, width, rows, stride);
                if (box == null && attempt < 2) Thread.Sleep(150);
            }
            if (box == null)
            {
                message = $"已在“{titleKeyword}”截图但未识别到深色选中框：请先用鼠标点一下表格里要操作的那一格（让它出现选中框）再运行，或确认表格未被其他窗口遮挡";
                return false;
            }

            x = rect.X + box.Value.X + box.Value.Width / 2;
            y = rect.Y + box.Value.Y + box.Value.Height / 2;
            message = $"选中框 {box.Value.Width}x{box.Value.Height} @ 视图{box.Value.X},{box.Value.Y}";
            return true;
        }
        catch (Exception ex)
        {
            message = "定位失败：" + ex.Message;
            return false;
        }
    }

    /// <summary>供窗口激活使用：取面板下类名含 AfxWnd 的最大可见子窗口句柄。</summary>
    internal static IntPtr FindDataViewHandle(IntPtr panel)
    {
        if (!TryGetDataView(panel, "AfxWnd", out IntPtr view, out _)) return IntPtr.Zero;
        return view;
    }

    private static IntPtr FindPanel(string keyword)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (GetTitle(h).Contains(keyword, StringComparison.Ordinal)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        if (found != IntPtr.Zero) return found;

        var tops = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h)) tops.Add(h);
            return true;
        }, IntPtr.Zero);
        foreach (var top in tops)
        {
            EnumChildWindows(top, (h, _) =>
            {
                if (found != IntPtr.Zero || !IsWindowVisible(h)) return true;
                if (GetTitle(h).Contains(keyword, StringComparison.Ordinal)) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            if (found != IntPtr.Zero) return found;
        }
        return IntPtr.Zero;
    }

    private static bool TryGetDataView(IntPtr panel, string viewClass, out IntPtr view, out RectangleF rect)
    {
        view = IntPtr.Zero;
        rect = default;
        var panelRect = GetWindowRectF(panel);

        var views = new List<(IntPtr h, RectangleF r, string cls)>();
        EnumChildWindows(panel, (h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var r = GetWindowRectF(h);
            if (r.Width > 200 && r.Height > 150 &&
                r.Width <= panelRect.Width + 4 && r.Height <= panelRect.Height + 4)
            {
                var sb = new StringBuilder(128);
                GetClassName(h, sb, sb.Capacity);
                views.Add((h, r, sb.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        if (views.Count == 0) return false;

        string vc = string.IsNullOrWhiteSpace(viewClass) ? "AfxWnd" : viewClass;
        var dataViews = views.Where(v => v.cls.Contains(vc, StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = dataViews.Count > 0 ? dataViews : views;
        var best = pool.OrderByDescending(v => (double)v.r.Width * v.r.Height).First();
        view = best.h;
        rect = best.r;
        return true;
    }

    /// <summary>PrintWindow 抓取窗口自身内容（32bpp 顶向下 DIB）；被其它窗口遮挡也能拿到画面。</summary>
    private static bool TryPrintWindow(IntPtr hwnd, out int stride, out int rows, out byte[] pixels)
    {
        stride = 0; rows = 0; pixels = Array.Empty<byte>();
        if (!WinFocus.IsWindow(hwnd)) return false;
        var rc = GetWindowRectF(hwnd);
        int w = rc.Width, h = rc.Height;
        if (w <= 0 || h <= 0 || w > 8192 || h > 8192) return false;
        stride = w * 4;
        rows = h;
        bool printed = CaptureInto(w, h, dc =>
        {
            if (PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT)) return true;
            return PrintWindow(hwnd, dc, 0);
        }, out byte[] buf);
        if (!printed) { stride = 0; rows = 0; return false; }
        pixels = buf;
        return true;
    }

    /// <summary>用 GDI 把屏幕区域抓成 32bpp 顶向下 DIB。</summary>
    private static bool TryCaptureScreen(int left, int top, int w, int h, out int stride, out int rows, out byte[] pixels)
    {
        stride = 0; rows = 0; pixels = Array.Empty<byte>();
        if (w <= 0 || h <= 0) return false;
        IntPtr screenDC = GetDC(IntPtr.Zero);
        if (screenDC == IntPtr.Zero) return false;
        try
        {
            stride = w * 4;
            rows = h;
            bool ok = CaptureInto(w, h, dc =>
                BitBlt(dc, 0, 0, w, h, screenDC, left, top, SRCCOPY), out byte[] buf);
            if (!ok) { stride = 0; rows = 0; return false; }
            pixels = buf;
            return true;
        }
        finally { ReleaseDC(IntPtr.Zero, screenDC); }
    }

    private static bool CaptureInto(int w, int h, Func<IntPtr, bool> draw, out byte[] pixels)
    {
        pixels = Array.Empty<byte>();
        IntPtr memDC = CreateCompatibleDC(IntPtr.Zero);
        if (memDC == IntPtr.Zero) return false;
        IntPtr section = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // 顶向下 DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };
            section = CreateDIBSection(memDC, ref bi, DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
            if (section == IntPtr.Zero || bits == IntPtr.Zero) return false;
            old = SelectObject(memDC, section);
            if (!draw(memDC)) return false;
            int stride = w * 4;
            var buf = new byte[stride * h];
            Marshal.Copy(bits, buf, 0, buf.Length);
            pixels = buf;
            return true;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memDC, old);
            if (section != IntPtr.Zero) DeleteObject(section);
            DeleteDC(memDC);
        }
    }

    /// <summary>
    /// 识别选中框：找两条等长深色横线（>=20px）配左右深色竖线闭合。
    /// 只扫描视图上方 95%（尾部若有状态栏可排除）；高度 16~30 排除标签栏文字假框。
    /// 像素为 32bpp BGRA；深色阈值 150 兼容 V3 选中框底边约 114 的立体边。
    /// </summary>
    private static RectangleF? RecognizeSelectedBox(byte[] pixels, int w, int h, int stride)
    {
        int dataBottom = (int)(h * 0.95);
        if (dataBottom <= 0) return null;
        var dark = new byte[w * dataBottom];
        for (int y = 0; y < dataBottom; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * stride + x * 4;
                dark[y * w + x] = (byte)((pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3 < 150 ? 1 : 0);
            }

        var hLines = new List<(int y, int x1, int x2)>();
        for (int y = 0; y < dataBottom; y++)
        {
            int run = 0;
            for (int x = 0; x <= w; x++)
            {
                bool d = x < w && dark[y * w + x] == 1;
                if (d) run++;
                else
                {
                    if (run >= 20) hLines.Add((y, x - run, x - 1));
                    run = 0;
                }
            }
        }
        var vLines = new List<(int x, int y1, int y2)>();
        for (int x = 0; x < w; x++)
        {
            int run = 0;
            for (int y = 0; y <= dataBottom; y++)
            {
                bool d = y < dataBottom && dark[y * w + x] == 1;
                if (d) run++;
                else
                {
                    if (run >= 12) vLines.Add((x, y - run, y - 1));
                    run = 0;
                }
            }
        }

        var boxes = new List<RectangleF>();
        for (int i = 0; i < hLines.Count; i++)
            for (int j = i + 1; j < hLines.Count; j++)
            {
                var (y1, a1, a2) = hLines[i];
                var (y2, b1, b2) = hLines[j];
                if (y2 <= y1) continue;
                int hh = y2 - y1;
                if (hh < 16 || hh > 30) continue;
                int L = Math.Max(a1, b1), R = Math.Min(a2, b2), bw = R - L;
                if (bw < 20 || bw > 220) continue;
                if (Math.Abs((a2 - a1) - (b2 - b1)) > 12) continue;
                var left = vLines.FirstOrDefault(v => v.x >= L - 3 && v.x <= L + 3 && v.y1 <= y1 + 3 && v.y2 >= y2 - 3);
                var right = vLines.FirstOrDefault(v => v.x >= R - 3 && v.x <= R + 3 && v.y1 <= y1 + 3 && v.y2 >= y2 - 3);
                if (left.x == 0 || right.x == 0) continue;
                boxes.Add(new RectangleF(left.x, y1, right.x - left.x, hh));
            }
        var uniq = new List<RectangleF>();
        foreach (var b in boxes.OrderByDescending(b => b.Width * b.Height))
        {
            if (uniq.Any(u => Math.Abs(u.X - b.X) < 6 && Math.Abs(u.Y - b.Y) < 6)) continue;
            uniq.Add(b);
        }
        return uniq.Count > 0 ? uniq[0] : null;
    }

    private readonly struct RectangleF
    {
        public readonly int X, Y, Width, Height;
        public RectangleF(int x, int y, int w, int h) { X = x; Y = y; Width = w; Height = h; }
    }

    private static RectangleF GetWindowRectF(IntPtr h)
    {
        var rc = new RECT();
        GetWindowRect(h, out rc);
        return new RectangleF(rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top);
    }

    private static string GetTitle(IntPtr h)
    {
        var sb = new StringBuilder(512);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    private const uint SRCCOPY = 0x00CC0020;
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const uint DIB_RGB_COLORS = 0;

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int x, int y, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }
}
