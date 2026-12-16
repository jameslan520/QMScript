using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using MenuItem = System.Windows.Controls.MenuItem;
using Image = System.Windows.Controls.Image;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseWheelEventArgs = System.Windows.Input.MouseWheelEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace QMScript.App;

/// <summary>
/// 贴图 / 贴屏窗口：把图片或文本钉在屏幕上，置顶、可拖动、滚轮缩放、右键菜单。
/// 参考 SnowAir SnowAirPinImageFile / SnowAirPinText。
/// </summary>
public partial class PinWindow : Window
{
    private readonly ScaleTransform _scale = new(1, 1);
    private BitmapSource? _imageSource;
    private bool _isText;

    public PinWindow()
    {
        InitializeComponent();
        ContentHost.LayoutTransform = _scale;
        Loaded += (_, _) =>
        {
            // 初始放到屏幕中间偏右
            var area = SystemParameters.WorkArea;
            Left = area.Left + area.Width / 2 - ActualWidth / 2;
            Top = area.Top + area.Height / 2 - ActualHeight / 2;
        };
    }

    /// <summary>贴出位图。</summary>
    public void SetImage(Bitmap bitmap)
    {
        _imageSource = ScreenCapture.ToBitmapSource(bitmap);
        _isText = false;
        var img = new Image { Source = _imageSource, Stretch = Stretch.None };
        ContentHost.Children.Add(img);
        SizeToContent = SizeToContent.WidthAndHeight;
        double maxH = SystemParameters.WorkArea.Height * 0.8;
        if (img.Height > maxH)
        {
            double s = maxH / img.Height;
            _scale.ScaleX = _scale.ScaleY = s;
        }
    }

    /// <summary>贴出文本。</summary>
    public void SetText(string text)
    {
        _isText = true;
        var tb = new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            Background = new SolidColorBrush(Color.FromArgb(230, 30, 30, 30)),
            Padding = new Thickness(12)
        };
        ContentHost.Children.Add(tb);
        SizeToContent = SizeToContent.WidthAndHeight;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            if (e.ClickCount == 2) { Close(); return; }
            DragMove();
        }
    }

    private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        double delta = e.Delta > 0 ? 0.1 : -0.1;
        double next = Math.Clamp(_scale.ScaleX + delta, 0.2, 5.0);
        _scale.ScaleX = _scale.ScaleY = next;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.Clear();
            if (_isText)
            {
                var tb = ContentHost.Children.OfType<TextBlock>().FirstOrDefault();
                System.Windows.Clipboard.SetText(tb?.Text ?? "");
            }
            else if (_imageSource != null)
            {
                System.Windows.Clipboard.SetImage(_imageSource);
            }
        }
        catch { }
    }

    private void Topmost_Click(object sender, RoutedEventArgs e) => Topmost = !Topmost;

    private void Opacity_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.Tag is string s && double.TryParse(s, out double v)) Opacity = v;
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e)
        => _scale.ScaleX = _scale.ScaleY = Math.Clamp(_scale.ScaleX + 0.1, 0.2, 5.0);
    private void ZoomOut_Click(object sender, RoutedEventArgs e)
        => _scale.ScaleX = _scale.ScaleY = Math.Clamp(_scale.ScaleX - 0.1, 0.2, 5.0);
    private void ZoomReset_Click(object sender, RoutedEventArgs e)
        => _scale.ScaleX = _scale.ScaleY = 1.0;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
