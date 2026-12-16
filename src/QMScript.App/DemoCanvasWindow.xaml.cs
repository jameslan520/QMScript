using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;
using Cursors = System.Windows.Input.Cursors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace QMScript.App;

/// <summary>
/// 演示画布：全屏透明置顶，用鼠标在屏幕上标注。
/// 采用透明 Canvas + Polyline 自绘（而非 InkCanvas），规避 InkCanvas 在
/// AllowsTransparency=True 分层窗口上笔画不渲染的问题。
/// 参考 SnowAir requestExitDemoCanvas：Esc 或 canvasExitKey 退出。
/// </summary>
public partial class DemoCanvasWindow : Window
{
    private readonly AppSettings _settings;
    private string _mode = "pen";

    private Polyline? _activeStroke;
    private bool _drawing;

    private readonly DispatcherTimer _laserTimer;
    private DateTime _laserLast;

    public DemoCanvasWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        ApplyMode();

        _laserTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _laserTimer.Tick += LaserTimer_Tick;
        _laserTimer.Start();

        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left; Top = area.Top;
            Width = area.Width; Height = area.Height;
            Focus();
            Activate();
        };
        // 同时监听 Window 与 Canvas 的 PreviewKeyDown，避免标注层吞掉退出键
        PreviewKeyDown += ExitKeyHandler;
        DrawCanvas.PreviewKeyDown += ExitKeyHandler;
    }

    private void ExitKeyHandler(object sender, KeyEventArgs e)
    {
        var exitKey = ParseComboKey(_settings.CanvasExitKey);
        if (e.Key == Key.Escape || (exitKey != Key.None && e.Key == exitKey))
        { e.Handled = true; Close(); }
    }

    private void ApplyMode()
    {
        Root.Cursor = Cursors.Cross;
        if (_mode != "laser") Laser.Opacity = 0;
        // 结束可能未收尾的笔画
        FinishStroke();
    }

    private Color ParseColor()
    {
        if (InkColor.SelectedItem is ComboBoxItem item && item.Tag is string name)
        {
            try { return (Color)ColorConverter.ConvertFromString(name); } catch { }
        }
        return Colors.Red;
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton tb && tb.Tag is string tag)
        {
            _mode = tag;
            foreach (var b in new[] { ModePen, ModeHighlighter, ModeLaser, ModeEraser })
                b.IsChecked = b == tb;
            ApplyMode();
        }
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode == "laser")
        {
            ShowLaser(e.GetPosition(this));
            e.Handled = true;
            return;
        }
        if (_mode == "eraser")
        {
            EraseAt(e.GetPosition(DrawCanvas));
            e.Handled = true;
            return;
        }
        // pen / highlighter：新建一条笔迹
        var color = ParseColor();
        bool hi = _mode == "highlighter";
        var brush = new SolidColorBrush(color);
        if (hi) brush.Opacity = 0.35;
        _activeStroke = new Polyline
        {
            Stroke = brush,
            StrokeThickness = hi ? 22 : 3,
            IsHitTestVisible = false
        };
        _activeStroke.Points.Add(e.GetPosition(DrawCanvas));
        DrawCanvas.Children.Add(_activeStroke);
        _drawing = true;
        DrawCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_mode == "laser")
        {
            ShowLaser(e.GetPosition(this));
            return;
        }
        if (_drawing && _activeStroke != null)
        {
            _activeStroke.Points.Add(e.GetPosition(DrawCanvas));
        }
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        FinishStroke();
        e.Handled = true;
    }

    private void Canvas_RightDown(object sender, MouseButtonEventArgs e)
    {
        // 右键：无论当前模式都擦除命中的笔迹，便于快速修正
        EraseAt(e.GetPosition(DrawCanvas));
        e.Handled = true;
    }

    private void FinishStroke()
    {
        if (_drawing)
        {
            if (DrawCanvas.IsMouseCaptured) DrawCanvas.ReleaseMouseCapture();
            // 只有一个点的笔迹视觉上不可见，直接移除
            if (_activeStroke != null && _activeStroke.Points.Count < 2)
                DrawCanvas.Children.Remove(_activeStroke);
        }
        _drawing = false;
        _activeStroke = null;
    }

    private void EraseAt(Point p)
    {
        const double tol = 10;
        // 后画的在上面，从后往前删
        for (int i = DrawCanvas.Children.Count - 1; i >= 0; i--)
        {
            if (DrawCanvas.Children[i] is not Polyline pl) continue;
            double half = pl.StrokeThickness / 2 + tol;
            for (int j = 0; j < pl.Points.Count; j++)
            {
                if (Distance(p, pl.Points[j]) <= half)
                {
                    DrawCanvas.Children.RemoveAt(i);
                    return;
                }
            }
        }
    }

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private void ShowLaser(Point p)
    {
        Laser.Margin = new Thickness(p.X - Laser.Width / 2, p.Y - Laser.Height / 2, 0, 0);
        Laser.Opacity = 1;
        _laserLast = DateTime.Now;
    }

    private void LaserTimer_Tick(object? sender, EventArgs e)
    {
        if (Laser.Opacity <= 0) return;
        if ((DateTime.Now - _laserLast).TotalMilliseconds > 220)
            Laser.Opacity = Math.Max(0, Laser.Opacity - 0.25);
    }

    private void Toolbar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // 只点在工具条空白背景上才允许拖动窗口。
        // 若点击源是按钮 / 开关 / 下拉框等交互控件，必须放行，否则 DragMove 会吞掉它们的 Click。
        if (e.ButtonState == MouseButtonState.Pressed && ReferenceEquals(e.OriginalSource, sender))
            DragMove();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        FinishStroke();
        DrawCanvas.Children.Clear();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>从组合键文本解析出主键（返回对应 WPF Key），用于窗口内退出键判断。</summary>
    private static Key ParseComboKey(string combo)
    {
        if (string.IsNullOrWhiteSpace(combo)) return Key.None;
        string key = combo.Split('+')[^1].Trim();
        int vk = key.Length == 1 && char.IsLetter(key[0])
            ? char.ToUpper(key[0])
            : key.ToUpperInvariant() switch
            {
                "ESC" or "ESCAPE" => 0x1B,
                "ENTER" or "RETURN" => 0x0D,
                "SPACE" => 0x20,
                _ => 0
            };
        return vk > 0 ? KeyInterop.KeyFromVirtualKey(vk) : Key.None;
    }
}
