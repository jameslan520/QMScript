using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class TemplateManagerWindow : Window
{
    private readonly List<CodeTemplate> _templates;
    private bool _loading;

    /// <summary>确定后的模板列表。</summary>
    public List<CodeTemplate> Templates { get; private set; } = new();

    public TemplateManagerWindow(IEnumerable<CodeTemplate> templates)
    {
        InitializeComponent();
        _templates = templates.Select(t => new CodeTemplate
        {
            Name = t.Name, Language = t.Language, Content = t.Content
        }).ToList();
        TemplateList.ItemsSource = _templates;
        TemplateList.SelectionChanged += TemplateList_SelectionChanged;
        if (_templates.Count > 0) TemplateList.SelectedIndex = 0;

        StorageHint.Text = AppPaths.IsPortable
            ? $"保存位置：{AppPaths.CodeTemplatesPath}（绿色版，随程序目录一起迁移）"
            : $"保存位置：{AppPaths.CodeTemplatesPath}（本机用户目录）";
    }

    private CodeTemplate? Current => TemplateList.SelectedItem as CodeTemplate;

    private void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _loading = true;
        var item = Current;
        NameBox.Text = item?.Name ?? "";
        LanguageBox.Text = item?.Language ?? "全部";
        ContentBox.Text = item?.Content ?? "";
        _loading = false;
    }

    private void CommitCurrent()
    {
        if (_loading || Current is not CodeTemplate item) return;
        item.Name = NameBox.Text.Trim();
        item.Language = LanguageBox.SelectedItem is System.Windows.Controls.ComboBoxItem ci
            ? ci.Content?.ToString() ?? "全部"
            : LanguageBox.Text.Trim();
        item.Content = ContentBox.Text;
        TemplateList.Items.Refresh();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        string name = "新模板";
        int n = 1;
        while (_templates.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"新模板 {n++}";
        var template = new CodeTemplate { Name = name, Language = "全部", Content = "" };
        _templates.Add(template);
        TemplateList.ItemsSource = null;
        TemplateList.ItemsSource = _templates;
        TemplateList.SelectedItem = template;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not CodeTemplate item) { MessageBox.Show("请先选择模板。", "提示"); return; }
        if (MessageBox.Show($"删除模板“{item.Name}”？", "确认", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes) return;
        _templates.Remove(item);
        TemplateList.ItemsSource = null;
        TemplateList.ItemsSource = _templates;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(ContentBox.Text);
            MessageBox.Show("模板内容已复制到剪贴板。", "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("复制失败：" + ex.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        var invalid = _templates.FirstOrDefault(t => string.IsNullOrWhiteSpace(t.Name));
        if (invalid != null)
        {
            MessageBox.Show("模板名称不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Templates = _templates;
        DialogResult = true;
        Close();
    }

    // ---------- 批量导出 / 导入 ----------

    private void CopyAllText_Click(object sender, RoutedEventArgs e)
    {
        CommitCurrent();
        try
        {
            string json = CodeTemplateBundle.Create(_templates).ToJson();
            System.Windows.Clipboard.SetText(json);
            MessageBox.Show(
                $"已复制 {_templates.Count} 个模板的明文文本到剪贴板。\n" +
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
            Filter = "代码模板库 (*.json)|*.json|所有文件 (*.*)|*.*",
            DefaultExt = ".json",
            FileName = $"代码模板_{DateTime.Now:yyyyMMdd}.json"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, CodeTemplateBundle.Create(_templates).ToJson(),
                new UTF8Encoding(false));
            MessageBox.Show($"已导出 {_templates.Count} 个模板到：{dialog.FileName}", "导出完成",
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
            Filter = "代码模板库 (*.json)|*.json|所有文件 (*.*)|*.*",
            Multiselect = true,
            Title = "批量导入代码模板库（可按 Ctrl/Shift 一次选择多个文件）"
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
            MessageBox.Show("剪贴板为空。请先复制导出的模板库文本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ApplyImports(new[] { text });
    }

    /// <summary>批量导入：可一次传入多个模板库文件的文本，全部合并到当前库。</summary>
    private void ApplyImports(IEnumerable<string> texts)
    {
        var bundles = new List<CodeTemplateBundle>();
        foreach (string text in texts)
        {
            if (CodeTemplateBundle.TryParse(text, out var bundle) && bundle != null)
                bundles.Add(bundle);
        }
        if (bundles.Count == 0)
        {
            MessageBox.Show("未能识别模板数据。请确认选择的是由“导出文件”或“复制全部文本”生成的 JSON。",
                "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int templateCount = bundles.Sum(b => b.Templates.Count);
        var answer = MessageBox.Show(
            $"从 {bundles.Count} 个来源读到 {templateCount} 个模板。\n\n" +
            "“是” = 替换当前全部模板；\n“否” = 合并到现有模板库（同名覆盖）；\n“取消” = 放弃导入。",
            "批量导入", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return;

        CommitCurrent();
        if (answer == MessageBoxResult.Yes) _templates.Clear();

        foreach (var bundle in bundles)
        {
            foreach (var t in bundle.Templates)
            {
                var existing = _templates.FirstOrDefault(x =>
                    string.Equals(x.Name, t.Name, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                    _templates.Add(new CodeTemplate { Name = t.Name, Language = t.Language, Content = t.Content });
                else
                {
                    existing.Language = t.Language;
                    existing.Content = t.Content;
                }
            }
        }
        TemplateList.ItemsSource = null;
        TemplateList.ItemsSource = _templates;
        if (_templates.Count > 0) TemplateList.SelectedIndex = 0;
        MessageBox.Show($"批量导入完成：{bundles.Count} 个来源、{templateCount} 个模板。点“确定”后保存到独立文件。",
            "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
