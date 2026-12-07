using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class GroupManagerWindow : Window
{
    private sealed class GroupEntry
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
        public bool IsDefault { get; set; }
        public string OriginalName { get; set; } = "";
    }

    private readonly List<GroupEntry> _entries;
    private readonly List<string> _originalNames;

    /// <summary>确定后的最终分组列表（不含“未分组”）。</summary>
    public List<string> Groups { get; private set; } = new();

    /// <summary>旧分组名 → 新分组名。</summary>
    public Dictionary<string, string> Renames { get; } = new(StringComparer.Ordinal);

    /// <summary>被删除的分组名，脚本需移到“未分组”。</summary>
    public List<string> Deleted { get; } = new();

    public GroupManagerWindow(IEnumerable<string> groups, IReadOnlyDictionary<string, int> counts)
    {
        InitializeComponent();
        _originalNames = groups.Where(g => !string.IsNullOrWhiteSpace(g) && g != "未分组")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _entries = new List<GroupEntry> { new() { Name = "未分组", IsDefault = true,
            Count = counts.TryGetValue("未分组", out int n) ? n : 0 } };
        foreach (string group in groups)
        {
            if (string.IsNullOrWhiteSpace(group) || group == "未分组") continue;
            if (_entries.Any(e => string.Equals(e.Name, group, StringComparison.OrdinalIgnoreCase))) continue;
            _entries.Add(new GroupEntry
            {
                Name = group,
                OriginalName = group,
                Count = counts.TryGetValue(group, out int c) ? c : 0
            });
        }
        GroupList.ItemsSource = _entries;
    }

    private GroupEntry? Current => GroupList.SelectedItem as GroupEntry;

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RenameDialog("") { Owner = this, Title = "新建分组" };
        if (dialog.ShowDialog() != true) return;
        string name = dialog.ScriptName;
        if (_entries.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("该分组已存在。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var entry = new GroupEntry { Name = name, OriginalName = "", Count = 0 };
        _entries.Add(entry);
        GroupList.ItemsSource = null;
        GroupList.ItemsSource = _entries;
        GroupList.SelectedItem = entry;
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsDefault: false } entry) { MessageBox.Show("请选择要重命名的分组。", "提示"); return; }
        var dialog = new RenameDialog(entry.Name) { Owner = this, Title = "重命名分组" };
        if (dialog.ShowDialog() != true) return;
        string name = dialog.ScriptName;
        if (string.Equals(name, entry.Name, StringComparison.Ordinal)) return;
        if (_entries.Any(x => !ReferenceEquals(x, entry) && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("该分组已存在。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        entry.Name = name;
        GroupList.ItemsSource = null;
        GroupList.ItemsSource = _entries;
        GroupList.SelectedItem = entry;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsDefault: false } entry) { MessageBox.Show("请选择要删除的分组。", "提示"); return; }
        if (MessageBox.Show($"删除分组“{entry.Name}”？组内脚本会移到“未分组”，脚本本身不会被删除。",
                "确认", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _entries.Remove(entry);
        GroupList.ItemsSource = null;
        GroupList.ItemsSource = _entries;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Groups = _entries.Where(x => !x.IsDefault).Select(x => x.Name).ToList();
        foreach (var entry in _entries)
        {
            if (entry.IsDefault || string.IsNullOrEmpty(entry.OriginalName)) continue;
            if (string.Equals(entry.Name, entry.OriginalName, StringComparison.Ordinal)) continue;
            Renames[entry.OriginalName] = entry.Name;
        }
        foreach (string original in _originalNames)
        {
            if (!Groups.Contains(original, StringComparer.Ordinal) && !Renames.ContainsKey(original))
                Deleted.Add(original);
        }
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
