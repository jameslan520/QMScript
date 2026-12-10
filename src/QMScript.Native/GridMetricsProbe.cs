using System.Runtime.InteropServices;
using System.Text;

namespace QMScript.Native;

/// <summary>
/// 测量自绘表格（如 STEP 7-Micro/WIN SMART 全局变量表）的网格间距：
/// 通过截图 + 网格线周期检测算出相邻行的行距（行高）与相邻列的列宽（像素）。
/// 与 GridCellLocator 共用同一套 GDI 截图与按标题/类名定位视图的思路，但本类只关心网格线，
/// 不依赖选中框，因此即便没有选中单元格也能测量。
/// </summary>
public sealed class GridMetricsProbe
{
    static GridMetricsProbe()
    {
        try { SetProcessDPIAware(); } catch { }
    }

    /// <summary>结果：行距（相邻横线间距众数）、列宽（相邻竖线间距众数）、视图矩形与诊断信息。</summary>
    public sealed class Metrics
    {
        public bool Ok;
        public int RowPitch;
        public int ColPitch;
        public int ViewX, ViewY, ViewW, ViewH;
        public int PanelX, PanelY, PanelW, PanelH;
        public int RowLineCount, ColLineCount;
        public string Message = "";
    }

    public Metrics Measure(string titleKeyword, string viewClass = "AfxWnd")
    {
        var result = new Metrics();
        if (string.IsNullOrWhiteSpace(titleKeyword)) titleKeyword = "全局变量表";
        if (string.IsNullOrWhiteSpace(viewClass)) viewClass = "AfxWnd";
        try
        {
            IntPtr panel = FindPanel(titleKeyword);
            if (panel == IntPtr.Zero)
            {
                result.Message = $"未找到标题包含“{titleKeyword}”的表格窗口";
                return result;
            }
            var panelRect = GetWindowRectF(panel);
            result.PanelX = panelRect.X; result.PanelY = panelRect.Y;
            result.PanelW = panelRect.Width; result.PanelH = panelRect.Height;
            if (!TryGetDataView(panel, viewClass, out var rect, panelRect))
                rect = panelRect;
            result.ViewX = rect.X; result.ViewY = rect.Y;
            result.ViewW = rect.Width; result.ViewH = rect.Height;

            if (!TryCapture(rect.X, rect.Y, rect.Width, rect.Height,
                    out int w, out int h, out int stride, out byte[] pixels))
            {
                result.Message = "截屏失败（GDI BitBlt 未取到位图）";
                return result;
            }

            // 转成灰度（按 4 字节对齐的 stride 取像素）
            var gray = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * stride + x * 3;
                    gray[y * w + x] = (byte)((pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3);
                }

            // 网格线相对判据：比上下（或左右）3px 暗至少 8 且本身不亮（<245）。
            // 逐行统计满足条件的像素数，>=15% 宽度视为一条横线；逐列同理（>=15% 高度）。
            var rowScore = new int[h];
            var colScore = new int[w];
            for (int y = 3; y < h - 3; y++)
                for (int x = 3; x < w - 3; x++)
                {
                    int g = gray[y * w + x];
                    int up = gray[(y - 3) * w + x], dn = gray[(y + 3) * w + x];
                    int lf = gray[y * w + x - 3], rt = gray[y * w + x + 3];
                    bool darkH = g < 245 && g < (up + dn) / 2 - 8;
                    bool darkV = g < 245 && g < (lf + rt) / 2 - 8;
                    if (darkH) rowScore[y]++;
                    if (darkV) colScore[x]++;
                }

            int rowThr = Math.Max(12, (int)(w * 0.15));
            int colThr = Math.Max(12, (int)(h * 0.15));
            var rowLines = ClusterLines(rowScore, rowThr);
            var colLines = ClusterLines(colScore, colThr);
            result.RowLineCount = rowLines.Count;
            result.ColLineCount = colLines.Count;

            int rowPitch = ModeGap(rowLines, 10, 60);
            int colPitch = ModeGap(colLines, 20, 260);
            result.RowPitch = rowPitch;
            result.ColPitch = colPitch;
            result.Ok = rowPitch > 0 || colPitch > 0;
            result.Message = result.Ok
                ? $"行距(行高)≈{rowPitch}px（{rowLines.Count}条横线），列宽≈{colPitch}px（{colLines.Count}条竖线）"
                : "未检测到明显的网格线（请确认表格可见且为浅色网格样式）";
            return result;
        }
        catch (Exception ex)
        {
            result.Message = "测量失败：" + ex.Message;
            return result;
        }
    }

    /// <summary>把连续的高分行/列聚成一条线的中心位置。</summary>
    private static List<int> ClusterLines(int[] score, int threshold)
    {
        var centers = new List<int>();
        int runStart = -1;
        for (int i = 0; i < score.Length; i++)
        {
            if (score[i] >= threshold)
            {
                if (runStart < 0) runStart = i;
            }
            else if (runStart >= 0)
            {
                centers.Add((runStart + i - 1) / 2);
                runStart = -1;
            }
        }
        if (runStart >= 0) centers.Add((runStart + score.Length - 1) / 2);
        return centers;
    }

    /// <summary>求相邻线间距的众数，只统计落在 [min,max] 内的间距，过滤表头/边缘干扰。</summary>
    private static int ModeGap(List<int> lines, int min, int max)
    {
        if (lines.Count < 3) return 0;
        var counts = new Dictionary<int, int>();
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            int gap = lines[i + 1] - lines[i];
            if (gap < min || gap > max) continue;
            // 容差归并到 ±1，让 21/22/23 归到同一档
            int key = gap;
            counts.TryGetValue(key, out int c);
            counts[key] = c + 1;
            if (counts.TryGetValue(key - 1, out int cm))
            {
                counts[key] = counts[key] + cm;
                counts.Remove(key - 1);
            }
        }
        if (counts.Count == 0) return 0;
        return counts.OrderByDescending(p => p.Value).ThenByDescending(p => p.Key).First().Key;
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
        EnumWindows((h, _) => { if (IsWindowVisible(h)) tops.Add(h); return true; }, IntPtr.Zero);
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

    private static bool TryGetDataView(IntPtr panel, string viewClass, out RectangleF rect, RectangleF panelRect)
    {
        rect = default;
        var views = new List<RectangleF>();
        var exact = new List<RectangleF>();
        EnumChildWindows(panel, (h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var r = GetWindowRectF(h);
            if (r.Width > 200 && r.Height > 150 &&
                r.Width <= panelRect.Width + 4 && r.Height <= panelRect.Height + 4)
            {
                var sb = new StringBuilder(128);
                GetClassName(h, sb, sb.Capacity);
                views.Add(r);
                if (sb.ToString().Contains(viewClass, StringComparison.OrdinalIgnoreCase)) exact.Add(r);
            }
            return true;
        }, IntPtr.Zero);
        var pool = exact.Count > 0 ? exact : views;
        if (pool.Count == 0) return false;
        rect = pool.OrderByDescending(r => (double)r.Width * r.Height).First();
        return true;
    }

    private static bool TryCapture(int left, int top, int w, int h,
        out int outW, out int outH, out int stride, out byte[] pixels)
    {
        outW = w; outH = h; stride = ((w * 3 + 3) / 4) * 4; pixels = Array.Empty<byte>();
        if (w <= 0 || h <= 0) return false;
        IntPtr screenDC = GetDC(IntPtr.Zero);
        if (screenDC == IntPtr.Zero) return false;
        IntPtr memDC = CreateCompatibleDC(screenDC);
        IntPtr bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 24, biCompression = 0
            };
            IntPtr section = CreateDIBSection(IntPtr.Zero, ref bi, 0, out _, IntPtr.Zero, 0);
            if (section == IntPtr.Zero) return false;
            bitmap = SelectObject(memDC, section);
            old = bitmap;
            if (!BitBlt(memDC, 0, 0, w, h, screenDC, left, top, SRCCOPY)) return false;
            pixels = new byte[stride * h];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                if (GetDIBits(memDC, section, 0, (uint)h, handle.AddrOfPinnedObject(), ref bi, DIB_RGB_COLORS) == 0)
                    return false;
            }
            finally { handle.Free(); }
            return true;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memDC, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memDC != IntPtr.Zero) DeleteDC(memDC);
            ReleaseDC(IntPtr.Zero, screenDC);
        }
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
    private const ushort DIB_RGB_COLORS = 0;

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, ushort usage, out IntPtr bits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int x, int y, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint start, uint count, IntPtr lpvBits, ref BITMAPINFOHEADER lpbmi, ushort usage);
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
