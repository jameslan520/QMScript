using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QMScript.Core;
using QMScript.Native;
using MessageBox = System.Windows.MessageBox;
using Clipboard = System.Windows.Clipboard;

namespace QMScript.App;

public partial class WindowPickerWindow : Window
{
    private readonly WindowManager _manager = new();
    private List<WindowInfo> _allRoots = [];
    private List<WindowInfo> _displayRoots = [];
    private WindowInfo? _selected;

    /// <summary>选中窗口后请求插入窗口操作命令（由主界面处理）。</summary>
    public event Action<WindowCommand>? InsertRequested;

    /// <summary>当前枚举到的节点总数（诊断用）。</summary>
    public int GetGridRowCount() => CountAll(_displayRoots);

    public WindowPickerWindow()
    {
        InitializeComponent();
        // 事件在 XAML 中绑定会在 FilterBox 赋值前触发 Checked，导致空引用闪退，改为此处绑定。
        IncludeChildrenCheck.Checked += Refresh_Click;
        IncludeChildrenCheck.Unchecked += Refresh_Click;
        RefreshList();
    }

    private static int CountAll(List<WindowInfo> nodes)
    {
        int count = 0;
        foreach (var node in nodes) count += 1 + CountAll(node.Children);
        return count;
    }

    private void RefreshList()
    {
        if (FilterBox == null) return;
        _allRoots = _manager.EnumerateWindowTree(IncludeChildrenCheck.IsChecked == true);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string keyword = FilterBox.Text.Trim();
        _displayRoots = string.IsNullOrEmpty(keyword)
            ? CloneTree(_allRoots)
            : FilterTree(_allRoots, keyword);
        WindowTree.ItemsSource = _displayRoots;
        if (_selected != null)
        {
            var found = Find(_displayRoots, _selected.Handle);
            if (found != null) Select(found);
        }
    }

    private static List<WindowInfo> CloneTree(List<WindowInfo> nodes)
    {
        var result = new List<WindowInfo>();
        foreach (var node in nodes)
        {
            var clone = Clone(node);
            clone.Children = CloneTree(node.Children);
            result.Add(clone);
        }
        return result;
    }

    private static WindowInfo Clone(WindowInfo w) => new()
    {
        Handle = w.Handle,
        HandleDecimal = w.HandleDecimal,
        HandleHex = w.HandleHex,
        Title = w.Title,
        ClassName = w.ClassName,
        ProcessName = w.ProcessName,
        Bounds = w.Bounds,
        Children = []
    };

    private static List<WindowInfo> FilterTree(List<WindowInfo> nodes, string keyword)
    {
        var result = new List<WindowInfo>();
        foreach (var node in nodes)
        {
            var children = FilterTree(node.Children, keyword);
            bool match = Matches(node, keyword);
            if (match || children.Count > 0)
            {
                var clone = Clone(node);
                clone.Children = children;
                result.Add(clone);
            }
        }
        return result;
    }

    private static bool Matches(WindowInfo w, string keyword) =>
        w.HandleDecimal.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || w.HandleHex.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || w.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || w.ClassName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || w.ProcessName.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    private static WindowInfo? Find(List<WindowInfo> nodes, IntPtr handle)
    {
        foreach (var node in nodes)
        {
            if (node.Handle == handle) return node;
            var child = Find(node.Children, handle);
            if (child != null) return child;
        }
        return null;
    }

    private static bool FindPath(List<WindowInfo> nodes, IntPtr handle, List<WindowInfo> path)
    {
        foreach (var node in nodes)
        {
            path.Add(node);
            if (node.Handle == handle) return true;
            if (FindPath(node.Children, handle, path)) return true;
            path.RemoveAt(path.Count - 1);
        }
        return false;
    }

    private void Select(WindowInfo? info)
    {
        _selected = info;
        if (info == null)
        {
            SelectedText.Text = "已选窗口：无";
            ClassText.Text = "窗口类名：—";
            BoundsText.Text = "位置大小：—";
            return;
        }
        SelectedText.Text = $"已选：{info.Title}（句柄 {info.HandleDecimal} / {info.HandleHex}，进程 {info.ProcessName}）";
        ClassText.Text = $"窗口类名：{info.ClassName}";
        BoundsText.Text = $"位置大小：{info.Bounds}";
    }

    private void SelectByHandle(IntPtr handle)
    {
        var path = new List<WindowInfo>();
        if (!FindPath(_displayRoots, handle, path))
        {
            Select(_manager.GetInfo(handle));
            return;
        }
        foreach (var node in path)
        {
            if (WindowTree.ItemContainerGenerator.ContainerFromItem(node) is TreeViewItem item)
                item.IsExpanded = true;
            WindowTree.UpdateLayout();
        }
        var target = path[^1];
        if (WindowTree.ItemContainerGenerator.ContainerFromItem(target) is TreeViewItem targetItem)
            targetItem.IsSelected = true;
        Select(target);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void Filter_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        double oldLeft = Left, oldTop = Top;
        Hide();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            NativeMethods.GetCursorPos(out var pos);
            IntPtr handle = _manager.WindowFromPoint(pos.X, pos.Y);
            Show();
            Left = oldLeft;
            Top = oldTop;
            if (handle == IntPtr.Zero)
            {
                MessageBox.Show("未能获取鼠标下的窗口句柄。", "拾取失败", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SelectByHandle(handle);
        };
        timer.Start();
    }

    private void PickForeground_Click(object sender, RoutedEventArgs e)
    {
        IntPtr handle = _manager.Foreground();
        if (handle == IntPtr.Zero)
        {
            MessageBox.Show("未获取到前台窗口。", "拾取失败");
            return;
        }
        SelectByHandle(handle);
    }

    private void WindowTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is WindowInfo info) Select(info);
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e) => SetExpandedAll(true);

    private void CollapseAll_Click(object sender, RoutedEventArgs e) => SetExpandedAll(false);

    private void SetExpandedAll(bool expanded)
    {
        foreach (var item in WindowTree.ItemsSource as IEnumerable<WindowInfo> ?? [])
            SetExpanded(item, expanded);
    }

    private void SetExpanded(WindowInfo info, bool expanded)
    {
        if (WindowTree.ItemContainerGenerator.ContainerFromItem(info) is not TreeViewItem item) return;
        item.IsExpanded = expanded;
        WindowTree.UpdateLayout();
        foreach (var child in info.Children) SetExpanded(child, expanded);
    }

    private void CopyDecimal_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        Clipboard.SetText(_selected.HandleDecimal);
        MessageBox.Show("已复制句柄十进制值：" + _selected.HandleDecimal, "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyHex_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        Clipboard.SetText(_selected.HandleHex);
        MessageBox.Show("已复制句柄十六进制值：" + _selected.HandleHex, "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyClass_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        Clipboard.SetText(_selected.ClassName);
        MessageBox.Show("已复制类名：" + _selected.ClassName, "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { MessageBox.Show("请先选择一个窗口。", "提示"); return; }
        InsertRequested?.Invoke(new WindowCommand
        {
            TargetKind = WindowTargetKind.Handle,
            Handle = _selected.HandleDecimal,
            Label = $"窗口操作：{_selected.ClassName} {_selected.Title}".Trim()
        });
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

internal static class NativeMethods
{
    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out CursorPoint point);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorPoint { public int X, Y; }
}
