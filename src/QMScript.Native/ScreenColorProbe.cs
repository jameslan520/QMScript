using System.Runtime.InteropServices;
using QMScript.Core;

namespace QMScript.Native;

/// <summary>
/// 通过 GDI GetPixel 读取屏幕像素颜色。坐标为物理屏幕像素，与 Win32.GetCursorPosition 一致。
/// </summary>
public sealed class ScreenColorProbe : IColorProbe
{
    public (int R, int G, int B) GetPixel(int x, int y)
    {
        IntPtr hdc = GetDC(IntPtr.Zero);
        try
        {
            uint color = GetPixel(hdc, x, y);
            return ((int)(color & 0xFF), (int)((color >> 8) & 0xFF), (int)((color >> 16) & 0xFF));
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    public (int R, int G, int B) GetCursorPixel()
    {
        var pos = Win32.GetCursorPosition();
        return GetPixel(pos.X, pos.Y);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hDC, int x, int y);
}
