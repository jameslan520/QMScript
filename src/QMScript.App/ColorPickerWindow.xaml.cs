using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QMScript.Core;
using QMScript.Native;
using Clipboard = System.Windows.Clipboard;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingSize = System.Drawing.Size;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class ColorPickerWindow : Window
{
    private readonly ScreenColorProbe _probe = new();
    private (int R, int G, int B) _color = (0, 0, 0);
    private (int X, int Y) _position;
    private (int X, int Y)? _lastLivePosition;
    private bool _capturing;
    private DispatcherTimer? _liveTimer;
    private const int ZoomSize = 9;

    /// <summary>选中颜色后请求插入取色命令（由主界面处理）。</summary>
    public event Action<GetColorCommand>? InsertRequested;

    public ColorPickerWindow(string hotkey)
    {
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        MaxHeight = Math.Max(260, area.Height - 80);
        MaxWidth = Math.Max(360, area.Width - 40);
        // XAML 中绑定事件会在字段赋值前触发，改在此处绑定。
        LiveCheck.Checked += LiveCheck_Changed;
        LiveCheck.Unchecked += LiveCheck_Changed;
        Closed += (_, _) => StopLive();
        HotkeyText.Text = $"默认实时跟随鼠标显示光标下像素放大图；移到本窗口上会锁定当前颜色。按热键 {hotkey} 或点“重新取色”可在 0.7 秒后重新取样。";
        Loaded += (_, _) =>
        {
            if (LiveCheck.IsChecked == true) StartLive();
            else Capture();
        };
    }

    private void LiveCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (LiveCheck.IsChecked == true) StartLive();
        else StopLive();
    }

    private void StartLive()
    {
        if (_liveTimer != null) return;
        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _liveTimer.Tick += LiveTick;
        _liveTimer.Start();
    }

    private void StopLive()
    {
        _liveTimer?.Stop();
        _liveTimer = null;
    }

    private void LiveTick(object? sender, EventArgs e)
    {
        // 取色时窗口会短暂隐藏；鼠标移到本窗口上则冻结颜色，方便复制数值。
        if (_capturing || IsMouseOver) return;
        var pos = Win32.GetCursorPosition();
        var current = (pos.X, pos.Y);
        if (_lastLivePosition == current) return;
        _lastLivePosition = current;
        _position = current;
        _color = _probe.GetPixel(pos.X, pos.Y);
        UpdateDisplay();
    }

    public void Capture()
    {
        if (_capturing) return;
        _capturing = true;
        double oldLeft = Left, oldTop = Top;
        Hide();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var pos = Win32.GetCursorPosition();
            var pixel = _probe.GetPixel(pos.X, pos.Y);
            Show();
            Left = oldLeft;
            Top = oldTop;
            _position = (pos.X, pos.Y);
            _color = pixel;
            _lastLivePosition = _position;
            UpdateDisplay();
            _capturing = false;
        };
        timer.Start();
    }

    private void UpdateDisplay()
    {
        var (r, g, b) = _color;
        PreviewBorder.Background = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb((byte)r, (byte)g, (byte)b));
        HexText.Text = $"HEX：#{r:X2}{g:X2}{b:X2}";
        RgbText.Text = $"RGB：R={r}，G={g}，B={b}";
        DecimalText.Text = $"十进制 RRGGBB：{r * 65536 + g * 256 + b}";
        BgrText.Text = $"BGR(COLORREF)：{b * 65536 + g * 256 + r}";
        PositionText.Text = $"取色位置：({_position.X}, {_position.Y})";

        try
        {
            using var bitmap = new DrawingBitmap(ZoomSize, ZoomSize, PixelFormat.Format32bppArgb);
            using var graphics = DrawingGraphics.FromImage(bitmap);
            graphics.CopyFromScreen(_position.X - ZoomSize / 2, _position.Y - ZoomSize / 2,
                0, 0, new DrawingSize(ZoomSize, ZoomSize));
            ZoomImage.Source = ToBitmapSource(bitmap);
        }
        catch
        {
            ZoomImage.Source = null;
        }
    }

    private static BitmapSource ToBitmapSource(DrawingBitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Capture_Click(object sender, RoutedEventArgs e) => Capture();

    private void CopyHex_Click(object sender, RoutedEventArgs e)
    {
        var (r, g, b) = _color;
        Clipboard.SetText($"#{r:X2}{g:X2}{b:X2}");
    }

    private void CopyRgb_Click(object sender, RoutedEventArgs e)
    {
        var (r, g, b) = _color;
        Clipboard.SetText($"{r},{g},{b}");
    }

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        InsertRequested?.Invoke(new GetColorCommand
        {
            UseCursor = true,
            Format = ColorValueFormat.Hex,
            OutputVar = "color",
            Label = "取色 → color"
        });
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
