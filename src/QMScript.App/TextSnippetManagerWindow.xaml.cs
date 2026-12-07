using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class TextSnippetManagerWindow : Window
{
    private readonly List<TextSnippet> _snippets;
    private readonly List<string> _categoryNames;
    private readonly List<CategoryItem> _categories = new();
    private readonly List<SnippetViewItem> _snippetViews = new();
    private string _currentCategory = "常用";
    private bool _loading;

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
        ContentBox.TextChanged += (_, _) => UpdateCount();

        StorageHint.Text = AppPaths.IsPortable
            ? $"保存位置：{AppPaths.TextSnippetsPath}（绿色版，随程序目录一起迁移）"
            : $"保存位置：{AppPaths.TextSnippetsPath}（本机用户目录）";

        RefreshCategories("常用");
    }

    private TextSnippet? Current => (SnippetList.SelectedItem as SnippetViewItem)?.Snippet;
    private CategoryItem? CurrentCategory => CategoryList.SelectedItem as CategoryItem;
    private bool ShowAllCategories => AllCategoriesCheck.IsChecked == true;
    private string SearchText => (SearchBox.Text ?? "").Trim();

    private static string NormalizeCategory(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "常用" : value.Trim();

    private void UpdateCount()
    {
        string text = ContentBox.Text ?? "";
        CountText.Text = $"{text.Length} 字符 · {text.Split('\n').Length} 行";
    }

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

        CategoryBox.ItemsSource = _categoryNames.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        CategoryBox.Text = _currentCategory;
        _loading = false;

        RefreshSnippets();
    }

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
        SnippetList.SelectedItem = _snippetViews.FirstOrDefault(v => ReferenceEquals(v.Snippet, select))
                                   ?? _snippetViews.FirstOrDefault();

        // 搜索状态下顺序与分类内顺序不一致，禁用上移/下移避免误操作
        bool filtered = query.Length > 0;
        MoveUpButton.IsEnabled = !filtered;
        MoveDownButton.IsEnabled = !filtered;
        _loading = false;
        LoadCurrent();
    }

    private void LoadCurrent()
    {
        _loading = true;
        var item = Current;
        NameBox.Text = item?.Name ?? "";
        CategoryBox.Text = item?.Category ?? _currentCategory;
        ContentBox.Text = item?.Content ?? "";
        _loading = false;
        UpdateCount();
    }

    private void CommitCurrent()
    {
        if (_loading || Current is not TextSnippet item) return;
        item.Name = (NameBox.Text ?? "").Trim();
        item.Category = NormalizeCategory(CategoryBox.Text);
        item.Content = ContentBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(item.Id)) item.Id = Guid.NewGuid().ToString("N");
        if (!_categoryNames.Contains(item.Category, StringComparer.OrdinalIgnoreCase))
            _categoryNames.Add(item.Category);
        SnippetList.Items.Refresh();
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        CommitCurrent();
        _currentCategory = CurrentCategory?.Name ?? "常用";
        RefreshSnippets();
    }

    private void SnippetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        CommitCurrent();
        LoadCurrent();
    }

    private void AddCategory_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        string name = (CategoryNameBox.Text ?? "").Trim();
        if (name.Length == 0)
        {
            int n = 1;
            do { name = $"新分类 {n++}"; }
            while (_categoryNames.Contains(name, StringComparer.OrdinalIgnoreCase));
        }
        if (!_categoryNames.Contains(name, StringComparer.OrdinalIgnoreCase)) _categoryNames.Add(name);
        CategoryNameBox.Clear();
        RefreshCategories(name);
    }

    private void RenameCategory_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        string oldName = _currentCategory;
        string newName = (CategoryNameBox.Text ?? "").Trim();
        if (newName.Length == 0)
        {
            MessageBox.Show("请先在分类名称框中输入新名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("新名称与原名称相同。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_categoryNames.Contains(newName, StringComparer.OrdinalIgnoreCase))
        {
            MessageBox.Show("该分类已存在。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int index = _categoryNames.FindIndex(c => string.Equals(c, oldName, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) _categoryNames[index] = newName; else _categoryNames.Add(newName);
        foreach (var snippet in _snippets)
            if (string.Equals(snippet.Category, oldName, StringComparison.OrdinalIgnoreCase))
                snippet.Category = newName;
        CategoryNameBox.Clear();
        RefreshCategories(newName);
    }

    private void DeleteCategory_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        string name = _currentCategory;
        if (string.Equals(name, "常用", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("“常用”是默认分类，不能删除；可把片段移到其他分类。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show($"删除分类“{name}”？该分类下的片段会移到“常用”，不会删除片段。", "确认",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _categoryNames.RemoveAll(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        foreach (var snippet in _snippets)
            if (string.Equals(snippet.Category, name, StringComparison.OrdinalIgnoreCase))
                snippet.Category = "常用";
        RefreshCategories("常用");
    }

    private void AddSnippet_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        SearchBox.Clear();
        AllCategoriesCheck.IsChecked = false;
        string name = "新片段";
        int n = 1;
        while (_snippets.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"新片段 {n++}";
        var snippet = new TextSnippet { Name = name, Category = _currentCategory, Content = "" };
        _snippets.Add(snippet);
        RefreshCategories(_currentCategory);
        RefreshSnippets(snippet);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void DuplicateSnippet_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        if (Current is not TextSnippet item)
        {
            MessageBox.Show("请先选择片段。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SearchBox.Clear();
        AllCategoriesCheck.IsChecked = false;
        string name = item.Name + " 副本";
        int n = 2;
        while (_snippets.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = item.Name + $" 副本 {n++}";
        var copy = new TextSnippet
        {
            Category = item.Category,
            Name = name,
            Content = item.Content ?? ""
        };
        _snippets.Add(copy);
        RefreshCategories(_currentCategory);
        RefreshSnippets(copy);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void DeleteSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not TextSnippet item)
        {
            MessageBox.Show("请先选择片段。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show($"删除片段“{item.Name}”？", "确认", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes) return;
        _snippets.Remove(item);
        RefreshSnippets();
    }

    private void MoveSnippet(int delta)
    {
        CommitCurrent();
        if (Current is not TextSnippet item || SearchText.Length > 0) return;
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
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSnippet(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSnippet(1);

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

    private List<string> AllCategories() => _categoryNames
        .Concat(_snippets.Select(s => s.Category))
        .Where(c => !string.IsNullOrWhiteSpace(c))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private void CopyAllText_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        try
        {
            string json = SnippetBundle.Create(AllCategories(), _snippets).ToJson();
            System.Windows.Clipboard.SetText(json);
            MessageBox.Show(
                $"已复制 {_snippets.Count} 个片段、{AllCategories().Count} 个分类的明文文本到剪贴板。\n" +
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
        CommitCurrent();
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
            MessageBox.Show("未能识别片段数据。请确认选择的是由“导出文件”或“复制全部文本”生成的 JSON。",
                "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int snippetCount = bundles.Sum(b => b.Snippets.Count);
        int categoryCount = bundles.SelectMany(b => b.Categories)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var answer = MessageBox.Show(
            $"从 {bundles.Count} 个来源读到 {snippetCount} 个片段、{categoryCount} 个分类。\n\n" +
            "“是” = 替换当前全部片段；\n“否” = 合并到现有片段库（按 ID 更新，追加新片段）；\n“取消” = 放弃导入。",
            "批量导入", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

        if (answer == MessageBoxResult.Cancel) return;

        CommitCurrent();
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
        RefreshCategories("常用");
        MessageBox.Show($"批量导入完成：{bundles.Count} 个来源、{snippetCount} 个片段。点“确定”后保存到独立文件。",
            "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        var invalid = _snippets.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.Name));
        if (invalid != null)
        {
            MessageBox.Show("片段名称不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Snippets = _snippets;
        Categories = AllCategories();
        DialogResult = true;
        Close();
    }

    private sealed class CategoryItem
    {
        public string Name { get; }
        public int Count { get; }

        public CategoryItem(string name, int count)
        {
            Name = name;
            Count = count;
        }

        public override string ToString() => $"{Name}（{Count}）";
    }

    private sealed class SnippetViewItem
    {
        public TextSnippet Snippet { get; }
        public string Title { get; }
        public string Preview { get; }

        public SnippetViewItem(TextSnippet snippet, bool showCategory)
        {
            Snippet = snippet;
            Title = showCategory ? $"{snippet.Category}/{snippet.Name}" : snippet.Name;
            string content = (snippet.Content ?? "").Replace("\r", " ").Replace("\n", " ");
            Preview = content.Length > 60 ? content[..60] + "…" : content;
        }
    }
}
