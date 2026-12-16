using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Image = System.Windows.Controls.Image;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

/// <summary>图片裁剪对话框：在图片上拖拽框选要保留的区域。</summary>
public partial class CropWindow : Window
{
    private System.Drawing.Bitmap _bmp;
    private Point _start;
    private bool _selecting;

    public Rect? CropRect { get; private set; }

    public CropWindow(System.Drawing.Bitmap bitmap)
    {
        InitializeComponent();
        _bmp = bitmap;
        Img.Source = ScreenCapture.ToBitmapSource(bitmap);
        Img.Width = bitmap.Width;
        Img.Height = bitmap.Height;
        Host.Width = Math.Min(bitmap.Width, 900);
        Host.Height = Math.Min(bitmap.Height, 560);
        Loaded += (_, _) => CropRect = new Rect(0, 0, bitmap.Width, bitmap.Height);
    }

    private void Host_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Host_DoubleClick(sender, e);
            return;
        }
        _start = e.GetPosition(Img);
        _selecting = true;
        Host.CaptureMouse();
        Box.Visibility = Visibility.Visible;
        UpdateBox(e.GetPosition(Img));
    }

    private void Host_MouseMove(object sender, MouseEventArgs e)
    {
        if (_selecting) UpdateBox(e.GetPosition(Img));
    }

    private void Host_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_selecting) return;
        _selecting = false;
        Host.ReleaseMouseCapture();
        UpdateBox(e.GetPosition(Img));
    }

    private void Host_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        CropRect = new Rect(0, 0, _bmp.Width, _bmp.Height);
        SizeText.Text = $"{_bmp.Width} × {_bmp.Height}";
    }

    private void UpdateBox(Point p)
    {
        p = new Point(Math.Max(0, Math.Min(p.X, Img.Width)), Math.Max(0, Math.Min(p.Y, Img.Height)));
        double x = Math.Min(p.X, _start.X), y = Math.Min(p.Y, _start.Y);
        double w = Math.Abs(p.X - _start.X), h = Math.Abs(p.Y - _start.Y);
        Box.Margin = new Thickness(x, y, 0, 0);
        Box.Width = w;
        Box.Height = h;
        CropRect = new Rect(x, y, w, h);
        SizeText.Text = $"{(int)w} × {(int)h}";
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (CropRect == null || CropRect.Value.Width < 2 || CropRect.Value.Height < 2)
        {
            MessageBox.Show("请先在图片上框选一个区域。", "裁剪", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
        Close();
    }
}
