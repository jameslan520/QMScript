using System.Windows;
using System.Windows.Controls;
using QMScript.Core;

namespace QMScript.App;

public partial class CodeEditorWindow : Window
{
    private sealed record TemplateItem(string Name, string Code, bool IsCustom = false);
    private ScriptLanguage _language;

    private static readonly TemplateItem[] JavaScriptTemplates =
    [
        new("return 表达式", "return 1;"),
        new("数字转换与运算", "return parseInt(a) + parseFloat(b) * 2;"),
        new("字符串处理", "return name.trim() + \"-\" + a.padStart(4, \"0\");"),
        new("条件三元", "return parseInt(score) >= 60 ? \"及格\" : \"不及格\";"),
        new("for 循环求和", """
            var s = 0;
            for (var i = 1; i <= 10; i++) {
                s += i;
            }
            return s;
            """),
        new("数组拆分", "var arr = text.split(\",\");\nreturn arr.length + \"-\" + arr[0];"),
        new("正则清洗", "return text.replace(/[0-9]/g, \"\").toUpperCase();"),
        new("JSON 解析与生成", "var obj = JSON.parse(text);\nreturn JSON.stringify(obj);"),
        new("列表解析与读取", "// InputVars 填 list（值为 JSON 列表）\nvar a = JSON.parse(list);\nreturn a[0] + '|' + a.length;"),
        new("字典解析与读取", "// InputVars 填 dict（值为 JSON 对象）\nvar d = JSON.parse(dict);\nreturn d.name + '-' + d.city;"),
        new("二维数组按行列读取", "// InputVars 填 rows（值为 JSON 二维数组）\nvar r = JSON.parse(rows);\nreturn r[1][0] + ':' + r[1][1];"),
        new("列表追加后输出 JSON", "// InputVars 填 list\nvar a = JSON.parse(list);\na.push('新项');\nreturn JSON.stringify(a);"),
        new("当前时间", "return new Date().toISOString();"),
        new("行注释", "// 在这里写说明")
    ];

    private static readonly TemplateItem[] CSharpTemplates =
    [
        new("return 表达式", "return 1;"),
        new("数字转换与运算", "return int.Parse(a) + double.Parse(b) * 2;"),
        new("字符串处理", "return name.TrimEnd() + \"-\" + a.PadLeft(4, '0');"),
        new("条件三元", "return int.Parse(score) >= 60 ? \"及格\" : \"不及格\";"),
        new("for 循环求和", """
            int s = 0;
            for (int i = 1; i <= 10; i++) {
                s += i;
            }
            return s;
            """),
        new("LINQ 反转拼接", "return string.Join(\",\", text.Split(',').Reverse());"),
        new("替换截取", "return text.Replace(\" \", \"\").Substring(0, Math.Min(5, text.Length));"),
        new("当前时间", "return DateTime.Now.ToString(\"yyyy-MM-dd HH:mm:ss\");"),
        new("JSON 列表解析", """
            // InputVars 填 data（值为 JSON 列表）
            var doc = System.Text.Json.JsonDocument.Parse(data);
            return doc.RootElement[0].GetString() + "|" + doc.RootElement.GetArrayLength();
            """),
        new("JSON 字典解析", """
            // InputVars 填 obj（值为 JSON 对象）
            var doc = System.Text.Json.JsonDocument.Parse(obj);
            return doc.RootElement.GetProperty("name").GetString();
            """),
        new("读取文本文件", """
            var lines = System.IO.File.ReadAllLines(@"C:\data\names.txt", System.Text.Encoding.UTF8);
            return lines.Length + "|" + lines[0];
            """),
        new("读取 CSV 字段", """
            var lines = System.IO.File.ReadAllLines(@"C:\data\data.csv", System.Text.Encoding.UTF8);
            return lines.Skip(1).Select(l => l.Split(',')[0]).ToArray().Length.ToString();
            """),
        new("输出中文 JSON 列表", """
            var opts = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            return System.Text.Json.JsonSerializer.Serialize(new [] { "张三", "李四" }, opts);
            """),
        new("try-catch 容错", """
            try {
                return int.Parse(a);
            } catch {
                return 0;
            }
            """),
        new("行注释", "// 在这里写说明")
    ];

    public string Code { get; private set; } = "";
    private bool _settingTemplate;

    public CodeEditorWindow(string title, string hint, string code, ScriptLanguage language)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        HintText.Text = hint;
        CodeBox.Text = code;
        Code = code;

        _language = language;
        BuildTemplateItems();
        TemplateHint.Text = $"语言：{(language == ScriptLanguage.JavaScript ? "JavaScript" : "C#")} · 插入到光标位置";

        Loaded += (_, _) =>
        {
            CodeBox.Focus();
            CodeBox.CaretIndex = CodeBox.Text.Length;
            CodeBox.ScrollToEnd();
        };
    }

    private void BuildTemplateItems()
    {
        var items = new List<TemplateItem> { new("— 选择模板插入 —", "") };
        items.AddRange(_language == ScriptLanguage.JavaScript ? JavaScriptTemplates : CSharpTemplates);
        string lang = _language == ScriptLanguage.JavaScript ? "JavaScript" : "C#";
        foreach (var t in UserLibrary.LoadTemplates().Templates)
        {
            if (string.IsNullOrWhiteSpace(t.Name)) continue;
            if (t.Language != "全部" && !string.Equals(t.Language, lang, StringComparison.OrdinalIgnoreCase)) continue;
            items.Add(new TemplateItem("自定义：" + t.Name, t.Content, true));
        }
        TemplateBox.ItemsSource = items;
        TemplateBox.SelectedIndex = 0;
    }

    private void ManageTemplates_Click(object sender, RoutedEventArgs e)
    {
        var bundle = UserLibrary.LoadTemplates();
        var dialog = new TemplateManagerWindow(bundle.Templates) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        bundle = CodeTemplateBundle.Create(dialog.Templates);
        UserLibrary.SaveTemplates(bundle);
        BuildTemplateItems();
        TemplateHint.Text = $"已保存 {dialog.Templates.Count} 个自定义模板到 {AppPaths.CodeTemplatesPath}。";
    }

    private void TemplateBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingTemplate) return;
        if (TemplateBox.SelectedItem is not TemplateItem item || string.IsNullOrEmpty(item.Code)) return;
        int caret = CodeBox.CaretIndex;
        CodeBox.Text = CodeBox.Text.Insert(caret, item.Code);
        CodeBox.CaretIndex = caret + item.Code.Length;
        CodeBox.Focus();
        TemplateHint.Text = $"已插入“{item.Name}”，可继续修改";
        _settingTemplate = true;
        TemplateBox.SelectedIndex = 0;
        _settingTemplate = false;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Code = CodeBox.Text;
        DialogResult = true;
        Close();
    }
}
