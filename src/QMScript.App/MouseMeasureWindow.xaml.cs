using System.Windows;
using System.Windows.Threading;
using QMScript.Native;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class MouseMeasureWindow : Window
{
    /// <summary>测得起点到终点的偏移（像素），供主窗口插入相对移动命令。</summary>
    public event Action<int, int>? OffsetsReady;

    private Win32.POINT? _start;
    private Win32.POINT? _end;
    private readonly DispatcherTimer _timer;

    public MouseMeasureWindow(string hotkey)
    {
        InitializeComponent();
        // SystemParameters.WorkArea 已经是设备无关单位，直接用于高 DPI 限幅。
        var area = SystemParameters.WorkArea;
        MaxHeight = Math.Max(240, area.Height - 80);
        MaxWidth = Math.Max(360, area.Width - 40);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => RefreshCursor();
        _timer.Start();
        HintText.Text = $"提示：当前取点热键 {hotkey}；设置起点后把鼠标移到目标位置，再按一次热键即可测出偏移量。";
        RefreshCursor();
        Closed += (_, _) => _timer.Stop();
    }

    private void RefreshCursor()
    {
        var pos = Win32.GetCursorPosition();
        CursorText.Text = $"当前光标：({pos.X}, {pos.Y})";
    }

    /// <summary>由主窗口在全局取点热键触发时调用。</summary>
    public void CapturePoint()
    {
        var pos = Win32.GetCursorPosition();
        if (_start == null || _end != null)
        {
            _start = pos;
            _end = null;
        }
        else
        {
            _end = pos;
        }
        RefreshResult();
        Activate();
    }

    private void RefreshResult()
    {
        StartText.Text = _start == null ? "起点：未记录" : $"起点：({_start.Value.X}, {_start.Value.Y})";
        EndText.Text = _end == null ? "终点：未记录" : $"终点：({_end.Value.X}, {_end.Value.Y})";
        if (_start == null || _end == null)
        {
            DeltaText.Text = "偏移：ΔX = —，ΔY = —";
            DistanceText.Text = "直线距离：— 像素";
            HintText.Text = "再按一次取点热键记录终点。";
            return;
        }

        int dx = _end.Value.X - _start.Value.X;
        int dy = _end.Value.Y - _start.Value.Y;
        double distance = Math.Sqrt((double)dx * dx + (double)dy * dy);
        DeltaText.Text = $"偏移：ΔX = {dx}，ΔY = {dy}";
        DistanceText.Text = $"直线距离：{distance:F1} 像素";
        HintText.Text = "可复制偏移量，或直接插入一条“相对移动”命令。";
    }

    private (int dx, int dy, bool valid) GetOffsets()
    {
        if (_start == null || _end == null) return (0, 0, false);
        return (_end.Value.X - _start.Value.X, _end.Value.Y - _start.Value.Y, true);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var (dx, dy, valid) = GetOffsets();
        if (!valid)
        {
            MessageBox.Show("请先按取点热键记录起点和终点。", "鼠标测距", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        double distance = Math.Sqrt((double)dx * dx + (double)dy * dy);
        System.Windows.Clipboard.SetText($"OffsetX = {dx}\r\nOffsetY = {dy}\r\n直线距离 = {distance:F1} 像素");
        MessageBox.Show("偏移量已复制到剪贴板。", "鼠标测距", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        var (dx, dy, valid) = GetOffsets();
        if (!valid)
        {
            MessageBox.Show("请先按取点热键记录起点和终点。", "鼠标测距", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        OffsetsReady?.Invoke(dx, dy);
        Close();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _start = null;
        _end = null;
        RefreshResult();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
