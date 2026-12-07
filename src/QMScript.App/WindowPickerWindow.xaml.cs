using System.Runtime.InteropServices;
using System.Windows;
using QMScript.Core;
using QMScript.Native;

namespace QMScript.App;

public partial class WindowPickerWindow : Window
{
    private readonly WindowManager _manager = new();
    private WindowInfo? _selected;

    /// <summary>选中窗口后请求插入窗口操作命令（由主界面处理）。</summary>
    public event Action<WindowCommand>? InsertRequested;

    /// <summary>当前枚举到的窗口数量（诊断用）。</summary>
    public int GetGridRowCount() => WindowGrid.Items.Count;

    public WindowPickerWindow()
    {
        InitializeComponent();
        RefreshList();
    }

    private void RefreshList()
    {
        var list = _manager.EnumerateWindows();
        WindowGrid.ItemsSource = list;
        if (list.Count > 0) Select(list[0]);
        else Select(null);
    }

    private void Select(WindowInfo? info)
    {
        _selected = info;
        if (info == null)
        {
            SelectedText.Text = "已选窗口：无";
            ClassText.Text = "窗口类名：—";
            return;
        }
        SelectedText.Text = $"已选窗口：{info.Title}（句柄 {info.HandleDecimal} / {info.HandleHex}，进程 {info.ProcessName}）";
        ClassText.Text = $"窗口类名：{info.ClassName}";
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        // 先隐藏窗口（Topmost 会挡住目标），延迟后取鼠标下的窗口
        double oldLeft = Left, oldTop = Top;
        Hide();
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(700)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            NativeMethods.GetCursorPos(out var pos);
            IntPtr handle = _manager.WindowFromPoint(pos.X, pos.Y);
            // 取顶层窗口（子控件向上找父窗口）
            var topLevel = _manager.EnumerateWindows().Select(w => w.Handle).ToHashSet();
            while (handle != IntPtr.Zero && !topLevel.Contains(handle))
            {
                IntPtr parent = NativeMethods.GetParent(handle);
                if (parent == IntPtr.Zero) break;
                handle = parent;
            }
            Show();
            Left = oldLeft; Top = oldTop;
            if (handle == IntPtr.Zero)
            {
                System.Windows.MessageBox.Show("未能获取鼠标下的窗口句柄。", "拾取失败", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var info = new WindowInfo
            {
                Handle = handle,
                HandleDecimal = handle.ToInt64().ToString(),
                HandleHex = "0x" + handle.ToInt64().ToString("X"),
                Title = WindowManager.GetTitle(handle),
                ProcessName = "",
                ClassName = ""
            };
            Select(info);
            _selected = info;
        };
        timer.Start();
    }

    private void PickForeground_Click(object sender, RoutedEventArgs e)
    {
        IntPtr handle = _manager.Foreground();
        if (handle == IntPtr.Zero) { System.Windows.MessageBox.Show("未获取到前台窗口。", "拾取失败"); return; }
        var info = new WindowInfo
        {
            Handle = handle,
            HandleDecimal = handle.ToInt64().ToString(),
            HandleHex = "0x" + handle.ToInt64().ToString("X"),
            Title = WindowManager.GetTitle(handle)
        };
        Select(info);
    }

    private void WindowGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (WindowGrid.SelectedItem is WindowInfo info) Select(info);
    }

    private void CopyDecimal_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { System.Windows.MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        System.Windows.Clipboard.SetText(_selected.HandleDecimal);
        System.Windows.MessageBox.Show("已复制句柄十进制值：" + _selected.HandleDecimal, "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyHex_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { System.Windows.MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        System.Windows.Clipboard.SetText(_selected.HandleHex);
        System.Windows.MessageBox.Show("已复制句柄十六进制值：" + _selected.HandleHex, "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { System.Windows.MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        InsertRequested?.Invoke(new WindowCommand
        {
            TargetKind = WindowTargetKind.Handle,
            Handle = _selected.HandleDecimal,
            Label = $"窗口操作：{_selected.Title}"
        });
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

internal static class NativeMethods
{
    [DllImport("user32.dll")]
    internal static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out CursorPoint point);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorPoint { public int X, Y; }
}
