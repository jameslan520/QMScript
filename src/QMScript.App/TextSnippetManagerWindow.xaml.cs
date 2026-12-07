using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using MessageBox = System.Windows.MessageBox;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Key = System.Windows.Input.Key;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;

namespace QMScript.App;

public partial class TextSnippetManagerWindow : Window
{
    private readonly List<TextSnippet> _snippets;
    private readonly List<string> _categoryNames;
    private readonly List<CategoryItem> _categories = new();
    private readonly List<SnippetViewItem> _snippetViews = new();

    // 编辑区当前绑定的片段。切换分段时先把编辑区内容落到它上面，再换绑，避免串内容。
    private TextSnippet? _activeSnippet;
    private bool _dirty;                 // 编辑区内容是否被修改但未保存
    private bool _loading;               // 程序化刷新期间抑制事件
    private bool _suppressSelection;     // 取消切换、恢复选择期间抑制事件
    private string _currentCategory = "常用";

    public List<TextSnippet> Snippets { get; private set; } = new();
    public List<string> Categories { get; private set; } = new();

    public TextSnippetManagerWindow(IEnumerable<TextSnippet> snippets, IEnumerable<string> categories)
    {
        InitializeComponent();

        _snippets = snippets.Select(s => new TextSnippet
        {
            Id = string.IsNullOrWhiteSpace(s.Id) ? Guid.NewGuid().ToString("N") : s.Id,
            Category = NormalizeCategory(s.Category),
            Name = s.Name ?? "",
            Content = s.Content ?? ""
        }).ToList();

        _categoryNames = (categories ?? Enumerable.Empty<string>())
            .Select(NormalizeCategory)
            .Where(c => c.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var snippet in _snippets)
            if (!_categoryNames.Contains(snippet.Category, StringComparer.OrdinalIgnoreCase))
                _categoryNames.Add(snippet.Category);
        if (!_categoryNames.Contains("常用", StringComparer.OrdinalIgnoreCase))
            _categoryNames.Insert(0, "常用");

        CategoryList.SelectionChanged += CategoryList_SelectionChanged;
        SnippetList.SelectionChanged += SnippetList_SelectionChanged;
        SearchBox.TextChanged += (_, _) => RefreshSnippets();
        AllCategoriesCheck.Checked += (_, _) => RefreshSnippets();
        AllCategoriesCheck.Unchecked += (_, _) => RefreshSnippets();
        ContentBox.TextChanged += (_, _) =>
        {
            if (_loading) return;
            _dirty = true;
            UpdateCount();
            UpdateSaveHint();
        };

        StorageHint.Text = AppPaths.IsPortable
            ? $"保存位置：{AppPaths.TextSnippetsPath}（绿色版，随程序目录一起迁移）"
            : $"保存位置：{AppPaths.TextSnippetsPath}（本机用户目录）";

        RefreshCategories("常用");
        RefreshSnippets();
    }

    private CategoryItem? CurrentCategory => CategoryList.SelectedItem as CategoryItem;
    private TextSnippet? SelectedSnippet => (SnippetList.SelectedItem as SnippetViewItem)?.Snippet;
    private List<TextSnippet> SelectedSnippets => SnippetList.SelectedItems
        .OfType<SnippetViewItem>().Select(v => v.Snippet).ToList();
    private bool ShowAllCategories => AllCategoriesCheck.IsChecked == true;
    private string SearchText => (SearchBox.Text ?? "").Trim();

    private static string NormalizeCategory(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "常用" : value.Trim();

    private void UpdateCount()
    {
        string text = ContentBox.Text ?? "";
        CountText.Text = $"{text.Length} 字符 · {text.Split('\n').Length} 行";
    }

    private void UpdateSaveHint()
    {
        if (_activeSnippet == null) SaveHint.Text = "未选择片段";
        else if (_dirty) SaveHint.Text = "● 有未保存的修改（点击“保存内容”写入文件）";
        else SaveHint.Text = "✓ 已保存到文件";
        SaveHint.Foreground = _dirty ? new SolidColorBrush(Colors.OrangeRed)
                                     : new SolidColorBrush(Colors.Gray);
    }

    // ---------- 刷新：分组 / 片段 / 编辑区保持同步 ----------

    private void RefreshCategories(string? select = null)
    {
        _loading = true;
        string target = select ?? _currentCategory;
        _categories.Clear();
        foreach (string name in _categoryNames.OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            _categories.Add(new CategoryItem(name, _snippets.Count(s =>
                string.Equals(s.Category, name, StringComparison.OrdinalIgnoreCase))));

        CategoryList.ItemsSource = null;
        CategoryList.ItemsSource = _categories;
        CategoryList.SelectedItem = _categories.FirstOrDefault(c =>
            string.Equals(c.Name, target, StringComparison.OrdinalIgnoreCase)) ?? _categories.FirstOrDefault();
        _currentCategory = CurrentCategory?.Name ?? "常用";
        _loading = false;

        RefreshSnippets();
    }

    /// <summary>刷新片段列表；编辑区始终绑定到左侧当前选中的片段。</summary>
    private void RefreshSnippets(TextSnippet? select = null)
    {
        _loading = true;
        string query = SearchText;
        bool all = ShowAllCategories;
        IEnumerable<TextSnippet> source = all
            ? _snippets
            : _snippets.Where(s => string.Equals(s.Category, _currentCategory, StringComparison.OrdinalIgnoreCase));
        if (query.Length > 0)
            source = source.Where(s =>
                (s.Name ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (s.Content ?? "").Contains(query, StringComparison.OrdinalIgnoreCase));

        _snippetViews.Clear();
        foreach (var snippet in source)
            _snippetViews.Add(new SnippetViewItem(snippet, all));

        SnippetList.ItemsSource = null;
        SnippetList.ItemsSource = _snippetViews;

        var view = _snippetViews.FirstOrDefault(v => ReferenceEquals(v.Snippet, select))
                   ?? _snippetViews.FirstOrDefault(v => ReferenceEquals(v.Snippet, _activeSnippet))
                   ?? _snippetViews.FirstOrDefault();
        SnippetList.SelectedItem = view;

        // 搜索状态下顺序与分组内顺序不一致，禁用上移/下移避免误操作
        bool filtered = query.Length > 0;
        MoveUpButton.IsEnabled = !filtered;
        MoveDownButton.IsEnabled = !filtered;
        _loading = false;

        LoadActive(view?.Snippet);
    }

    /// <summary>把编辑区重新绑定到指定片段。这里绝不会把旧内容写到新片段上。</summary>
    private void LoadActive(TextSnippet? snippet)
    {
        _loading = true;
        _activeSnippet = snippet;
        ContentBox.Text = snippet?.Content ?? "";
        ActiveNameText.Text = snippet == null
            ? "（未选择片段）"
            : $"片段：{snippet.Name}    分组：{snippet.Category}";
        _dirty = false;
        _loading = false;
        UpdateCount();
        UpdateSaveHint();
    }

    /// <summary>把当前工作副本写入独立文件，立即生效，供脚本引擎和管理窗口共用。</summary>
    private bool Persist()
    {
        try
        {
            UserLibrary.SaveSnippets(SnippetBundle.Create(AllCategories(), _snippets));
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("保存片段库到文件失败：" + ex.Message + "\n\n文件：" + AppPaths.TextSnippetsPath,
                "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    /// <summary>保存编辑区内容到当前绑定片段，并立即写入文件。</summary>
    private void SaveActive(TextSnippet? target = null)
    {
        var item = target ?? _activeSnippet;
        if (item == null) return;
        item.Content = ContentBox.Text ?? "";
        bool ok = Persist();
        _dirty = !ok;
        UpdateSaveHint();
    }

    /// <summary>
    /// 切换前的脏检查：返回 false 表示用户取消切换，调用方必须放弃本次切换。
    /// </summary>
    private bool ConfirmUnsaved()
    {
        if (!_dirty) return true;
        var answer = MessageBox.Show(
            "当前片段内容有未保存的修改。\n\n" +
            "“是” = 保存后继续；\n“否” = 放弃修改继续；\n“取消” = 返回继续编辑。",
            "未保存的修改", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes) SaveActive();
        else _dirty = false;
        UpdateSaveHint();
        return true;
    }

    // ---------- 选择联动 ----------

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _suppressSelection) return;
        string next = CurrentCategory?.Name ?? "常用";
        if (string.Equals(next, _currentCategory, StringComparison.OrdinalIgnoreCase)) return;

        if (!ConfirmUnsaved())
        {
            _suppressSelection = true;
            CategoryList.SelectedItem = _categories.FirstOrDefault(c =>
                string.Equals(c.Name, _currentCategory, StringComparison.OrdinalIgnoreCase));
            _suppressSelection = false;
            return;
        }

        _currentCategory = next;
        RefreshSnippets();
    }

    private void SnippetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _suppressSelection) return;
        var snippet = SelectedSnippet;
        if (ReferenceEquals(snippet, _activeSnippet)) return;

        if (!ConfirmUnsaved())
        {
            _suppressSelection = true;
            SnippetList.SelectedItems.Clear();
            var old = _snippetViews.FirstOrDefault(v => ReferenceEquals(v.Snippet, _activeSnippet));
            if (old != null) SnippetList.SelectedItem = old;
            _suppressSelection = false;
            return;
        }

        LoadActive(snippet);
    }

    // ---------- 内联编辑（分组 / 片段通用） ----------

    private static T? FindAncestor<T>(DependencyObject? obj) where T : DependencyObject
    {
        while (obj != null)
        {
            if (obj is T t) return t;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent == null) return null;
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var found = FindVisualChild<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    private void BeginInlineEdit(INotifyPropertyChanged item, ListBox list)
    {
        switch (item)
        {
            case CategoryItem category: category.IsEditing = true; break;
            case SnippetViewItem snippet: snippet.EditName = snippet.Snippet.Name; snippet.IsEditing = true; break;
        }
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var container = list.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
            var box = FindVisualChild<TextBox>(container);
            box?.Focus();
            box?.SelectAll();
        }));
    }

    private void InlineEdit_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitInlineEdit(sender);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelInlineEdit(sender);
            e.Handled = true;
        }
    }

    private void InlineEdit_LostFocus(object sender, RoutedEventArgs e) => CommitInlineEdit(sender);

    private void CancelInlineEdit(object sender)
    {
        if (sender is TextBox box)
        {
            if (box.DataContext is CategoryItem category)
            {
                category.EditName = category.Name;
                category.IsEditing = false;
            }
            else if (box.DataContext is SnippetViewItem view)
            {
                view.EditName = view.Snippet.Name;
                view.IsEditing = false;
            }
        }
    }

    private void CommitInlineEdit(object sender)
    {
        if (sender is not TextBox box) return;
        string text = (box.Text ?? "").Trim();

        if (box.DataContext is CategoryItem category)
        {
            if (!category.IsEditing) return;
            category.IsEditing = false;
            string oldName = category.Name;
            if (text.Length == 0 || string.Equals(text, oldName, StringComparison.OrdinalIgnoreCase))
            {
                category.EditName = oldName;
                RefreshCategories(_currentCategory);
                return;
            }
            if (string.Equals(text, "常用", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("“常用”是默认分组名称，不能重命名。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                category.EditName = oldName;
                RefreshCategories(_currentCategory);
                return;
            }
            if (_categoryNames.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                MessageBox.Show("该分组已存在。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                category.EditName = oldName;
                RefreshCategories(_currentCategory);
                return;
            }
            int index = _categoryNames.FindIndex(c => string.Equals(c, oldName, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) _categoryNames[index] = text; else _categoryNames.Add(text);
            foreach (var snippet in _snippets)
                if (string.Equals(snippet.Category, oldName, StringComparison.OrdinalIgnoreCase))
                    snippet.Category = text;
            if (string.Equals(_currentCategory, oldName, StringComparison.OrdinalIgnoreCase))
                _currentCategory = text;
            RefreshCategories(text);
            Persist();
        }
        else if (box.DataContext is SnippetViewItem view)
        {
            if (!view.IsEditing) return;
            view.IsEditing = false;
            bool renamed = text.Length > 0 && !string.Equals(text, view.Snippet.Name, StringComparison.Ordinal);
            if (renamed) view.Snippet.Name = text;
            // 若当前编辑区正是该片段，同步标题显示
            if (ReferenceEquals(view.Snippet, _activeSnippet))
                ActiveNameText.Text = $"片段：{view.Snippet.Name}    分组：{view.Snippet.Category}";
            RefreshSnippets(view.Snippet);
            if (renamed) Persist();
        }
    }

    // ---------- 分组：新建 / 右键菜单 / 删除 ----------

    private void AddCategory_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmUnsaved()) return;
        int n = 1;
        string name;
        do { name = $"分组{n++}"; }
        while (_categoryNames.Contains(name, StringComparer.OrdinalIgnoreCase));

        _categoryNames.Add(name);
        RefreshCategories(name);
        var item = _categories.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (item != null) BeginInlineEdit(item, CategoryList);
        Persist();
    }

    private void RenameCategoryMenu_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentCategory is CategoryItem category) BeginInlineEdit(category, CategoryList);
    }

    private void DeleteCategoryMenu_Click(object sender, RoutedEventArgs e) => DeleteSelectedCategory();

    private void DeleteSelectedCategory()
    {
        if (!ConfirmUnsaved()) return;
        var category = CurrentCategory;
        if (category == null) return;
        string name = category.Name;
        if (string.Equals(name, "常用", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("“常用”是默认分组，不能删除；可把片段移到其他分组。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show($"删除分组“{name}”？该分组下的片段会移到“常用”，不会删除片段。", "确认",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _categoryNames.RemoveAll(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        foreach (var snippet in _snippets)
            if (string.Equals(snippet.Category, name, StringComparison.OrdinalIgnoreCase))
                snippet.Category = "常用";
        _currentCategory = "常用";
        RefreshCategories("常用");
        Persist();
    }

    private void CategoryList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is CategoryItem category &&
            !ReferenceEquals(CategoryList.SelectedItem, category))
        {
            CategoryList.SelectedItem = category;
        }
    }

    private void CategoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is CategoryItem category)
            BeginInlineEdit(category, CategoryList);
    }

    // ---------- 片段：新建 / 右键菜单 / 多选操作 ----------

    private void AddSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmUnsaved()) return;
        SearchBox.Text = "";
        AllCategoriesCheck.IsChecked = false;
        int n = 1;
        string name;
        do { name = $"片段{n++}"; }
        while (_snippets.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)));

        var snippet = new TextSnippet { Name = name, Category = _currentCategory, Content = "" };
        _snippets.Add(snippet);
        RefreshCategories(_currentCategory);
        RefreshSnippets(snippet);
        var view = _snippetViews.FirstOrDefault(v => ReferenceEquals(v.Snippet, snippet));
        if (view != null) BeginInlineEdit(view, SnippetList);
        Persist();
    }

    private void SnippetList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is SnippetViewItem view && !SnippetList.SelectedItems.Contains(view))
        {
            // 右键未选中的片段：以它为唯一选中项；已选中则保留多选状态
            SnippetList.SelectedItems.Clear();
            SnippetList.SelectedItem = view;
        }
    }

    private void SnippetList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is SnippetViewItem view)
            BeginInlineEdit(view, SnippetList);
    }

    private void SnippetContextMenu_Opening(object sender, System.EventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        int selected = SnippetList.SelectedItems.Count;

        var addItem = menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Tag as string == "add");
        var copyItem = menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Tag as string == "copy");

        // 复制仅单选时可用；多选时只保留“添加到分组”和“删除”
        if (copyItem != null) copyItem.Visibility = selected == 1 ? Visibility.Visible : Visibility.Collapsed;

        // 动态填充目标分组子菜单
        if (addItem != null)
        {
            addItem.Items.Clear();
            foreach (string category in AllCategories())
            {
                var item = new MenuItem { Header = category, Tag = category };
                item.Click += AddToGroupMenu_Click;
                addItem.Items.Add(item);
            }
            addItem.IsEnabled = selected > 0;
        }
    }

    private void AddToGroupMenu_Click(object sender, RoutedEventArgs e)
    {
        string target = (sender as MenuItem)?.Tag as string ?? "";
        if (string.IsNullOrWhiteSpace(target)) return;
        var items = SelectedSnippets;
        if (items.Count == 0) return;
        if (!ConfirmUnsaved()) return;

        foreach (var snippet in items) snippet.Category = target;
        if (!_categoryNames.Contains(target, StringComparer.OrdinalIgnoreCase))
            _categoryNames.Add(target);

        _currentCategory = target;
        RefreshCategories(target);
        Persist();
    }

    private void CopySnippetMenu_Click(object sender, RoutedEventArgs e)
    {
        var snippet = SelectedSnippet;
        if (snippet == null) return;
        if (!ConfirmUnsaved()) return;

        string name = snippet.Name + " 副本";
        int n = 2;
        while (_snippets.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = snippet.Name + $" 副本 {n++}";

        var copy = new TextSnippet
        {
            Category = snippet.Category,
            Name = name,
            Content = snippet.Content ?? ""
        };
        _snippets.Add(copy);
        RefreshCategories(_currentCategory);
        RefreshSnippets(copy);
        var view = _snippetViews.FirstOrDefault(v => ReferenceEquals(v.Snippet, copy));
        if (view != null) BeginInlineEdit(view, SnippetList);
        Persist();
    }

    private void DeleteSnippetMenu_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedSnippets;
        if (items.Count == 0)
        {
            MessageBox.Show("请先选择片段。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!ConfirmUnsaved()) return;

        string message = items.Count == 1
            ? $"删除片段“{items[0].Name}”？"
            : $"删除选中的 {items.Count} 个片段？";
        if (MessageBox.Show(message, "确认", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes) return;

        foreach (var snippet in items) _snippets.Remove(snippet);
        RefreshCategories(_currentCategory);
        Persist();
    }

    private void MoveSnippet(int delta)
    {
        if (!ConfirmUnsaved()) return;
        if (SelectedSnippet is not TextSnippet item || SearchText.Length > 0) return;
        var inCategory = _snippets
            .Where(s => string.Equals(s.Category, _currentCategory, StringComparison.OrdinalIgnoreCase))
            .ToList();
        int index = inCategory.IndexOf(item);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= inCategory.Count) return;

        int first = _snippets.IndexOf(inCategory[index]);
        int second = _snippets.IndexOf(inCategory[target]);
        (_snippets[first], _snippets[second]) = (_snippets[second], _snippets[first]);
        RefreshSnippets(item);
        Persist();
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSnippet(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSnippet(1);

    private void SaveContent_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSnippet == null)
        {
            MessageBox.Show("请先选择片段。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SaveActive();
        // 刷新标题与预览（列表项快照更新），保持当前选择不变
        ActiveNameText.Text = $"片段：{_activeSnippet.Name}    分组：{_activeSnippet.Category}";
        RefreshSnippets(_activeSnippet);
    }

    private void CopyContent_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(ContentBox.Text ?? "");
            MessageBox.Show("片段内容已复制到剪贴板。", "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("复制失败：" + ex.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- 批量导入 / 导出 ----------

    private List<string> AllCategories() => _categoryNames
        .Concat(_snippets.Select(s => s.Category))
        .Where(c => !string.IsNullOrWhiteSpace(c))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private void CopyAllText_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmUnsaved()) return;
        try
        {
            string json = SnippetBundle.Create(AllCategories(), _snippets).ToJson();
            System.Windows.Clipboard.SetText(json);
            MessageBox.Show(
                $"已复制 {_snippets.Count} 个片段、{AllCategories().Count} 个分组的明文文本到剪贴板。\n" +
                "可直接粘贴到记事本保存，或发给他人后用“从剪贴板导入”恢复。",
                "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("复制失败：" + ex.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportFile_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmUnsaved()) return;
        var dialog = new SaveFileDialog
        {
            Filter = "文本片段库 (*.json)|*.json|所有文件 (*.*)|*.*",
            DefaultExt = ".json",
            FileName = $"常用文本片段_{DateTime.Now:yyyyMMdd}.json"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName,
                SnippetBundle.Create(AllCategories(), _snippets).ToJson(),
                new UTF8Encoding(false));
            MessageBox.Show($"已导出 {_snippets.Count} 个片段到：{dialog.FileName}", "导出完成",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出失败：" + ex.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "文本片段库 (*.json)|*.json|所有文件 (*.*)|*.*",
            Multiselect = true,
            Title = "批量导入片段库（可按 Ctrl/Shift 一次选择多个文件）"
        };
        if (dialog.ShowDialog() != true) return;
        var texts = new List<string>();
        try
        {
            foreach (string file in dialog.FileNames)
                texts.Add(File.ReadAllText(file));
        }
        catch (Exception ex)
        {
            MessageBox.Show("读取文件失败：" + ex.Message, "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ApplyImports(texts);
    }

    private void PasteImport_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = System.Windows.Clipboard.GetText(); }
        catch (Exception ex)
        {
            MessageBox.Show("读取剪贴板失败：" + ex.Message, "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            MessageBox.Show("剪贴板为空。请先复制导出的片段库文本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ApplyImports(new[] { text });
    }

    /// <summary>批量导入：可一次传入多个片段库文件的文本，全部合并到当前库。</summary>
    private void ApplyImports(IEnumerable<string> texts)
    {
        var bundles = new List<SnippetBundle>();
        foreach (string text in texts)
        {
            if (SnippetBundle.TryParse(text, out var bundle) && bundle != null)
                bundles.Add(bundle);
        }
        if (bundles.Count == 0)
        {
            MessageBox.Show("未能识别片段数据。请确认选择的是由“批量导出”或“复制全部文本”生成的 JSON。",
                "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int snippetCount = bundles.Sum(b => b.Snippets.Count);
        int categoryCount = bundles.SelectMany(b => b.Categories)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var answer = MessageBox.Show(
            $"从 {bundles.Count} 个来源读到 {snippetCount} 个片段、{categoryCount} 个分组。\n\n" +
            "“是” = 替换当前全部片段；\n“否” = 合并到现有片段库（按 ID 更新，追加新片段）；\n“取消” = 放弃导入。",
            "批量导入", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

        if (answer == MessageBoxResult.Cancel) return;
        if (!ConfirmUnsaved()) return;

        if (answer == MessageBoxResult.Yes)
        {
            _snippets.Clear();
            _categoryNames.Clear();
        }

        foreach (var bundle in bundles)
        {
            foreach (var s in bundle.Snippets)
            {
                var existing = _snippets.FirstOrDefault(x =>
                    string.Equals(x.Id, s.Id, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.Category = s.Category;
                    existing.Name = s.Name;
                    existing.Content = s.Content;
                }
                else
                {
                    _snippets.Add(new TextSnippet
                    {
                        Id = s.Id, Category = s.Category, Name = s.Name, Content = s.Content
                    });
                }
            }
            foreach (var c in bundle.Categories)
                if (!_categoryNames.Contains(c, StringComparer.OrdinalIgnoreCase)) _categoryNames.Add(c);
        }

        if (!_categoryNames.Contains("常用", StringComparer.OrdinalIgnoreCase))
            _categoryNames.Insert(0, "常用");
        _currentCategory = "常用";
        RefreshCategories("常用");
        Persist();
        MessageBox.Show($"批量导入完成：{bundles.Count} 个来源、{snippetCount} 个片段，已保存到独立文件。",
            "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmUnsaved()) return;
        var invalid = _snippets.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.Name));
        if (invalid != null)
        {
            MessageBox.Show("片段名称不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!Persist()) return;

        Snippets = _snippets;
        Categories = AllCategories();
        DialogResult = true;
        Close();
    }

    /// <summary>
    /// 关闭窗口（含右上角 X、取消按钮）前检查编辑区未保存内容。
    /// 库结构变更在建/删/改名/移组时已即时落盘，这里只需守住编辑区内容。
    /// </summary>
    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_dirty) return;
        var answer = MessageBox.Show(
            "当前片段内容有未保存的修改。\n\n" +
            "“是” = 保存后关闭；\n“否” = 放弃修改并关闭；\n“取消” = 返回继续编辑。",
            "未保存的修改", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (answer == MessageBoxResult.Yes) SaveActive();
        else _dirty = false;
    }

    // ---------- 视图项 ----------

    private sealed class CategoryItem : INotifyPropertyChanged
    {
        private string _name = "";
        private string _editName = "";
        private int _count;
        private bool _isEditing;

        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(Display)); } }
        }
        public string EditName
        {
            get => _editName;
            set { if (_editName != value) { _editName = value; OnPropertyChanged(); } }
        }
        public int Count
        {
            get => _count;
            set { if (_count != value) { _count = value; OnPropertyChanged(); OnPropertyChanged(nameof(Display)); } }
        }
        public bool IsEditing
        {
            get => _isEditing;
            set { if (_isEditing != value) { _isEditing = value; OnPropertyChanged(); } }
        }
        public string Display => $"{Name}（{Count}）";

        public CategoryItem(string name, int count)
        {
            Name = name;
            EditName = name;
            Count = count;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private sealed class SnippetViewItem : INotifyPropertyChanged
    {
        private string _editName = "";
        private bool _isEditing;

        public TextSnippet Snippet { get; }
        public bool ShowCategory { get; }
        public string EditName
        {
            get => _editName;
            set { if (_editName != value) { _editName = value; OnPropertyChanged(); } }
        }
        public bool IsEditing
        {
            get => _isEditing;
            set { if (_isEditing != value) { _isEditing = value; OnPropertyChanged(); } }
        }
        public string Display => ShowCategory ? $"{Snippet.Category}/{Snippet.Name}" : Snippet.Name;
        public string Preview
        {
            get
            {
                string content = (Snippet.Content ?? "").Replace("\r", " ").Replace("\n", " ");
                return content.Length > 60 ? content[..60] + "…" : content;
            }
        }

        public SnippetViewItem(TextSnippet snippet, bool showCategory)
        {
            Snippet = snippet;
            ShowCategory = showCategory;
            _editName = snippet.Name;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
