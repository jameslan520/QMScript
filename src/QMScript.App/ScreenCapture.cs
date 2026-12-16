using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Size = System.Drawing.Size;

namespace QMScript.App;

/// <summary>
/// 屏幕捕获工具：全屏 / 区域截图（物理像素）、剪贴板、保存、DPI 换算。
/// 基于 System.Drawing.CopyFromScreen（Windows 本机可用，项目已启用 WinForms）。
/// </summary>
public static class ScreenCapture
{
    // SM_XVIRTUALSCREEN=76 SM_YVIRTUALSCREEN=77 SM_CXVIRTUALSCREEN=78 SM_CYVIRTUALSCREEN=79
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);

    /// <summary>获取虚拟桌面在物理像素下的边界（多显示器取并集）。</summary>
    public static Rect GetVirtualScreenPhysical()
    {
        int x = GetSystemMetrics(76);
        int y = GetSystemMetrics(77);
        int w = GetSystemMetrics(78);
        int h = GetSystemMetrics(79);
        if (w <= 0 || h <= 0)
        {
            w = GetSystemMetrics(0); // SM_CXSCREEN
            h = GetSystemMetrics(1); // SM_CYSCREEN
            x = y = 0;
        }
        return new Rect(x, y, w, h);
    }

    /// <summary>按物理像素矩形截取屏幕。失败返回 null。</summary>
    public static Bitmap? CapturePhysical(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        try
        {
            var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>CopyFromScreen 版本：从虚拟桌面原点按物理像素偏移截图。</summary>
    public static Bitmap? CapturePhysical(Rect physicalRect) =>
        CapturePhysical((int)physicalRect.X, (int)physicalRect.Y, (int)physicalRect.Width, (int)physicalRect.Height);

    /// <summary>把 System.Drawing.Bitmap 转成 WPF BitmapSource（物理像素，96 DPI 标记由调用方按需要处理）。</summary>
    public static BitmapSource ToBitmapSource(Bitmap bmp)
    {
        IntPtr hbmp = bmp.GetHbitmap();
        try
        {
            return Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DeleteObject(hbmp);
        }
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>复制到系统剪贴板（PNG + DIB 两种格式，兼容性最好）。必须在 STA 线程调用。</summary>
    public static bool CopyToClipboard(Bitmap bmp)
    {
        try
        {
            var image = ToBitmapSource(bmp);
            System.Windows.Clipboard.Clear();
            System.Windows.Clipboard.SetImage(image);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>保存为图片文件，格式按扩展名自动选择（png/jpg/bmp/gif）。</summary>
    public static bool SaveToFile(Bitmap bmp, string path)
    {
        try
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var fmt = ext switch
            {
                ".jpg" or ".jpeg" => ImageFormat.Jpeg,
                ".bmp" => ImageFormat.Bmp,
                ".gif" => ImageFormat.Gif,
                _ => ImageFormat.Png
            };
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            bmp.Save(path, fmt);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>生成带时间戳的默认截图文件名。</summary>
    public static string MakeScreenshotPath(string baseDir) =>
        System.IO.Path.Combine(baseDir, $"截图_{DateTime.Now:yyyyMMdd_HHmmss}.png");

    /// <summary>把 WPF DIP 坐标（相对某元素）换算为物理像素。scale = 物理像素 / DIP。</summary>
    public static (int x, int y) DipToPhysical(double x, double y, double scale) =>
        ((int)Math.Round(x * scale), (int)Math.Round(y * scale));

    /// <summary>读取当前进程的 DPI 缩放比（物理像素 / DIP），基于主窗口视觉。</summary>
    public static double GetScale(Visual visual)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(visual);
            if (dpi.DpiScaleX > 0) return dpi.DpiScaleX;
        }
        catch { }
        return 1.0;
    }
}
