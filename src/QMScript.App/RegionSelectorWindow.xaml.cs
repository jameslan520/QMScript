using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace QMScript.App;

/// <summary>
/// 全屏区域选择器：在所有显示器组成的虚拟桌面上拖拽框选。
/// 返回物理像素矩形（相对虚拟桌面原点）。Esc 取消返回 null。
/// </summary>
public partial class RegionSelectorWindow : Window
{
    private readonly Rect _virtual;
    private double _scale = 1.0;
    private Point _startDip;
    private bool _selecting;
    private Rect _selectedDip;

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>选中的物理像素矩形（相对虚拟桌面原点），取消为 null。</summary>
    public Rect? SelectedPhysical { get; private set; }

    public RegionSelectorWindow()
    {
        InitializeComponent();
        _virtual = ScreenCapture.GetVirtualScreenPhysical();
        Loaded += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            uint dpi = GetDpiForWindow(hwnd);
            _scale = dpi > 0 ? dpi / 96.0 : 1.0;
            // 把物理像素虚拟桌面换算为 DIP 定位窗口（96 DPI 基准）。
            Left = _virtual.X / _scale;
            Top = _virtual.Y / _scale;
            Width = _virtual.Width / _scale;
            Height = _virtual.Height / _scale;
            UpdateMasks();
        };
    }

    private void UpdateMasks()
    {
        double w = ActualWidth, h = ActualHeight;
        double selL = _selectedDip.Left, selT = _selectedDip.Top;
        double selR = _selectedDip.Right, selB = _selectedDip.Bottom;
        MaskTop.Height = Math.Max(0, selT);
        MaskBottom.Height = Math.Max(0, h - selB);
        MaskLeft.Width = Math.Max(0, selL);
        MaskLeft.Margin = new Thickness(0, selT, 0, 0);
        MaskLeft.Height = Math.Max(0, selB - selT);
        MaskRight.Width = Math.Max(0, w - selR);
        MaskRight.Margin = new Thickness(0, selT, 0, 0);
        MaskRight.Height = Math.Max(0, selB - selT);

        if (_selectedDip.Width > 0 && _selectedDip.Height > 0)
        {
            SelectionBorder.Visibility = Visibility.Visible;
            SelectionBorder.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            SelectionBorder.VerticalAlignment = System.Windows.VerticalAlignment.Top;
            SelectionBorder.Margin = new Thickness(selL, selT, 0, 0);
            SelectionBorder.Width = _selectedDip.Width;
            SelectionBorder.Height = _selectedDip.Height;
            SizeTip.Visibility = Visibility.Visible;
            int pw = (int)Math.Round(_selectedDip.Width * _scale);
            int ph = (int)Math.Round(_selectedDip.Height * _scale);
            SizeText.Text = $"{pw} × {ph}";
            SizeTip.Margin = new Thickness(Math.Max(0, Math.Min(selL, w - 90)),
                Math.Max(0, selT > 28 ? selT - 26 : selB + 4), 0, 0);
        }
        else
        {
            SelectionBorder.Visibility = Visibility.Collapsed;
            SizeTip.Visibility = Visibility.Collapsed;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _startDip = e.GetPosition(this);
        _selecting = true;
        _selectedDip = new Rect(_startDip, new Size(0, 0));
        CaptureMouse();
        UpdateMasks();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_selecting) return;
        var p = e.GetPosition(this);
        double x = Math.Min(p.X, _startDip.X), y = Math.Min(p.Y, _startDip.Y);
        double w = Math.Abs(p.X - _startDip.X), h = Math.Abs(p.Y - _startDip.Y);
        _selectedDip = new Rect(x, y, w, h);
        UpdateMasks();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_selecting) return;
        _selecting = false;
        ReleaseMouseCapture();
        if (_selectedDip.Width >= 3 && _selectedDip.Height >= 3)
        {
            SelectedPhysical = new Rect(
                _virtual.X + _selectedDip.Left * _scale,
                _virtual.Y + _selectedDip.Top * _scale,
                _selectedDip.Width * _scale,
                _selectedDip.Height * _scale);
            DialogResult = true;
            Close();
        }
        else
        {
            UpdateMasks();
        }
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        // 双击选全屏
        SelectedPhysical = new Rect(_virtual.X, _virtual.Y, _virtual.Width, _virtual.Height);
        DialogResult = true;
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            SelectedPhysical = null;
            DialogResult = false;
            Close();
        }
    }
}
