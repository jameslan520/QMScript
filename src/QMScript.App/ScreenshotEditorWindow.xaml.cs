using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using QMScript.Native;
using PointF = System.Drawing.PointF;
using Cursors = System.Windows.Input.Cursors;
using MessageBox = System.Windows.MessageBox;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace QMScript.App;

/// <summary>
/// 截图标注编辑器：在 System.Drawing.Bitmap 上直接绘制标注，实时刷新预览。
/// 支持 矩形 / 椭圆 / 箭头 / 画笔 / 文字 / 马赛克，撤销，工具内按键保存/复制/退出。
/// 既用于截图，也复用为图片编辑器。
/// </summary>
public partial class ScreenshotEditorWindow : Window
{
    private Bitmap _bmp;
    private readonly AppSettings _settings;
    private readonly List<Bitmap> _undo = new();
    private string _tool = "select";
    private Color _color = Color.Red;
    private int _width = 3;
    private System.Windows.Point? _start;
    private Bitmap? _snapshot; // 拖拽开始时的快照，用于预览绘制
    private readonly List<System.Windows.Point> _penPoints = new();

    public bool SavedOrCopied { get; private set; }
    public string? LastSavedPath { get; private set; }

    public ScreenshotEditorWindow(Bitmap bitmap, AppSettings settings, string title = "截图标注")
    {
        InitializeComponent();
        _bmp = bitmap;
        _settings = settings;
        Title = title;
        HintText.Text = BuildHint();
        Loaded += (_, _) => RefreshImage();
        PreviewKeyDown += Editor_PreviewKeyDown;
    }

    private string BuildHint() =>
        $"{Desc(_settings.ShotSaveKey)} 保存 · {Desc(_settings.ShotCopyKey)} 复制 · {Desc(_settings.ShotExitKey)} 退出";
    private static string Desc(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

    private void RefreshImage()
    {
        var src = ScreenCapture.ToBitmapSource(_bmp);
        BaseImage.Source = src;
        BaseImage.Width = _bmp.Width;
        BaseImage.Height = _bmp.Height;
    }

    private void PushUndo()
    {
        if (_undo.Count >= 30) { var old = _undo[0]; _undo.RemoveAt(0); old.Dispose(); }
        _undo.Add((Bitmap)_bmp.Clone());
    }

    private void ToolButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton tb && tb.Tag is string tag)
        {
            _tool = tag;
            foreach (var btn in new[] { ToolSelect, ToolRect, ToolEllipse, ToolArrow, ToolPen, ToolText, ToolMosaic })
                btn.IsChecked = btn == tb;
            BaseImage.Cursor = tag == "select" ? Cursors.Arrow : Cursors.Cross;
        }
    }

    private Color ParseComboColor()
    {
        if (ColorCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is string hex)
        {
            try { return ColorTranslator.FromHtml(hex); } catch { }
        }
        return Color.Red;
    }

    private int ParseComboWidth()
    {
        if (WidthCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is string s)
            if (int.TryParse(s, out int w)) return w;
        return 3;
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_tool == "select") return;
        _color = ParseComboColor();
        _width = ParseComboWidth();
        var p = e.GetPosition(BaseImage);
        _start = new System.Windows.Point(
            Math.Max(0, Math.Min(p.X, _bmp.Width - 1)),
            Math.Max(0, Math.Min(p.Y, _bmp.Height - 1)));

        if (_tool == "text")
        {
            var text = PromptText();
            if (!string.IsNullOrEmpty(text))
            {
                PushUndo();
                using var g = Graphics.FromImage(_bmp);
                float fontSize = Math.Max(12, _width * 6);
                using var font = new System.Drawing.Font(new System.Drawing.FontFamily("Microsoft YaHei"), fontSize, System.Drawing.FontStyle.Bold);
                using var brush = new SolidBrush(_color);
                g.DrawString(text, font, brush, (float)_start.Value.X, (float)_start.Value.Y);
                RefreshImage();
            }
            _start = null;
            return;
        }

        PushUndo();
        _snapshot = (Bitmap)_bmp.Clone();
        _penPoints.Clear();
        if (_tool == "pen") _penPoints.Add(_start.Value);
        BaseImage.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_start == null || _snapshot == null) return;
        var p = e.GetPosition(BaseImage);
        var end = new System.Windows.Point(
            Math.Max(0, Math.Min(p.X, _bmp.Width - 1)),
            Math.Max(0, Math.Min(p.Y, _bmp.Height - 1)));
        if (_tool == "pen") _penPoints.Add(end);
        // 从快照恢复，再画预览
        using (var g = Graphics.FromImage(_bmp))
        {
            g.DrawImageUnscaled(_snapshot, 0, 0);
            DrawShape(g, _start.Value, end, preview: true);
        }
        RefreshImage();
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_start == null || _snapshot == null) return;
        var p = e.GetPosition(BaseImage);
        var end = new System.Windows.Point(
            Math.Max(0, Math.Min(p.X, _bmp.Width - 1)),
            Math.Max(0, Math.Min(p.Y, _bmp.Height - 1)));
        using (var g = Graphics.FromImage(_bmp))
        {
            g.DrawImageUnscaled(_snapshot, 0, 0);
            DrawShape(g, _start.Value, end, preview: false);
        }
        RefreshImage();
        _start = null;
        _snapshot?.Dispose();
        _snapshot = null;
        if (BaseImage.IsMouseCaptured) BaseImage.ReleaseMouseCapture();
    }

    private void DrawShape(Graphics g, System.Windows.Point a, System.Windows.Point b, bool preview)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(_color, _width);
        int x = (int)Math.Min(a.X, b.X), y = (int)Math.Min(a.Y, b.Y);
        int w = (int)Math.Max(1, Math.Abs(b.X - a.X)), h = (int)Math.Max(1, Math.Abs(b.Y - a.Y));
        switch (_tool)
        {
            case "rect":
                g.DrawRectangle(pen, x, y, w, h);
                break;
            case "ellipse":
                g.DrawEllipse(pen, x, y, w, h);
                break;
            case "arrow":
                DrawArrow(g, a, b, pen);
                break;
            case "pen":
                if (_penPoints.Count >= 2)
                {
                    var pts = _penPoints.Select(p => new PointF((float)p.X, (float)p.Y)).ToArray();
                    g.DrawLines(pen, pts);
                }
                else
                    g.DrawLine(pen, new PointF((float)a.X, (float)a.Y), new PointF((float)b.X, (float)b.Y));
                break;
            case "mosaic":
                DrawMosaic(g, x, y, w, h);
                break;
        }
    }

    private static void DrawArrow(Graphics g, System.Windows.Point a, System.Windows.Point b, Pen pen)
    {
        g.DrawLine(pen, new PointF((float)a.X, (float)a.Y), new PointF((float)b.X, (float)b.Y));
        double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
        double head = 12 + pen.Width * 2;
        var p1 = new PointF((float)(b.X - head * Math.Cos(ang - 0.5)), (float)(b.Y - head * Math.Sin(ang - 0.5)));
        var p2 = new PointF((float)(b.X - head * Math.Cos(ang + 0.5)), (float)(b.Y - head * Math.Sin(ang + 0.5)));
        using var brush = new SolidBrush(pen.Color);
        g.FillPolygon(brush, new[] { new PointF((float)b.X, (float)b.Y), p1, p2 });
    }

    private void DrawMosaic(Graphics g, int x, int y, int w, int h)
    {
        int block = 8;
        using var tmp = (Bitmap)_bmp.Clone();
        for (int yy = y; yy < y + h; yy += block)
            for (int xx = x; xx < x + w; xx += block)
            {
                int bw = Math.Min(block, x + w - xx), bh = Math.Min(block, y + h - yy);
                if (bw <= 0 || bh <= 0) continue;
                Color c;
                try { c = tmp.GetPixel(xx + bw / 2, yy + bh / 2); } catch { continue; }
                using var brush = new SolidBrush(c);
                g.FillRectangle(brush, xx, yy, bw, bh);
            }
    }

    private string? PromptText()
    {
        var dlg = new TextInputWindow("输入要标注的文字") { Owner = this };
        return dlg.ShowDialog() == true ? dlg.InputText : null;
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_undo.Count == 0) return;
        var last = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        using (var g = Graphics.FromImage(_bmp))
            g.DrawImageUnscaled(last, 0, 0);
        last.Dispose();
        RefreshImage();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        // 清空标注：恢复到最初截图（撤销栈最底一张），若没有则无操作
        if (_undo.Count == 0) return;
        var first = _undo[0];
        foreach (var b in _undo) b.Dispose();
        _undo.Clear();
        using (var g = Graphics.FromImage(_bmp))
            g.DrawImageUnscaled(first, 0, 0);
        first.Dispose();
        RefreshImage();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveImage();
    private void CopyButton_Click(object sender, RoutedEventArgs e) => CopyImage();
    private void ExitButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void RotateButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PushUndo();
            var rotated = new Bitmap(_bmp.Height, _bmp.Width, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(rotated))
            {
                g.TranslateTransform(_bmp.Height / 2f, _bmp.Width / 2f);
                g.RotateTransform(90);
                g.DrawImageUnscaled(_bmp, -_bmp.Width / 2, -_bmp.Height / 2);
            }
            _bmp.Dispose();
            _bmp = rotated;
            RefreshImage();
        }
        catch { }
    }

    private void CropButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new CropWindow(_bmp) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.CropRect is Rect r)
        {
            int x = Math.Max(0, (int)r.X), y = Math.Max(0, (int)r.Y);
            int w = Math.Min((int)r.Width, _bmp.Width - x);
            int h = Math.Min((int)r.Height, _bmp.Height - y);
            if (w <= 0 || h <= 0) return;
            PushUndo();
            var cropped = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(cropped))
                g.DrawImage(_bmp, new System.Drawing.Rectangle(0, 0, w, h),
                    new System.Drawing.Rectangle(x, y, w, h), GraphicsUnit.Pixel);
            _bmp.Dispose();
            _bmp = cropped;
            RefreshImage();
        }
    }

    private void SaveImage()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PNG 图片|*.png|JPEG 图片|*.jpg|BMP 图片|*.bmp",
            DefaultExt = ".png",
            FileName = $"截图_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            InitialDirectory = AppPaths.ScreenshotsDir
        };
        if (dlg.ShowDialog() == true)
        {
            bool ok = ScreenCapture.SaveToFile(_bmp, dlg.FileName);
            if (ok) { SavedOrCopied = true; LastSavedPath = dlg.FileName; DialogResult = true; }
            else MessageBox.Show("保存失败。", "截图", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyImage()
    {
        if (ScreenCapture.CopyToClipboard(_bmp))
        { SavedOrCopied = true; DialogResult = true; }
        else MessageBox.Show("复制到剪贴板失败。", "截图", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Editor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool IsMatch(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return false;
            var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string key = parts[^1];
            bool ctrl = parts.Any(p => p.Equals("ctrl", StringComparison.OrdinalIgnoreCase));
            bool alt = parts.Any(p => p.Equals("alt", StringComparison.OrdinalIgnoreCase));
            bool shift = parts.Any(p => p.Equals("shift", StringComparison.OrdinalIgnoreCase));
            var actual = KeyInterop.KeyFromVirtualKey((int)ConsoleKeyToVk(key));
            return e.Key == actual
                && (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)) == ctrl
                && (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt)) == alt
                && (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift)) == shift;
        }

        if (IsMatch(_settings.ShotSaveKey)) { e.Handled = true; SaveImage(); }
        else if (IsMatch(_settings.ShotCopyKey)) { e.Handled = true; CopyImage(); }
        else if (IsMatch(_settings.ShotExitKey)) { e.Handled = true; DialogResult = false; }
    }

    private static int ConsoleKeyToVk(string key)
    {
        if (key.Length == 1 && char.IsLetter(key[0])) return char.ToUpper(key[0]);
        return key.ToUpperInvariant() switch
        {
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "SPACE" => 0x20,
            "DELETE" => 0x2E,
            "TAB" => 0x09,
            _ => 0
        };
    }
}
