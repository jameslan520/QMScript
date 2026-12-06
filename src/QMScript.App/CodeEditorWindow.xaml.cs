using System.Windows;
using System.Windows.Controls;
using QMScript.Core;

namespace QMScript.App;

public partial class CodeEditorWindow : Window
{
    private sealed record TemplateItem(string Name, string Code);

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

        var items = new List<TemplateItem> { new("— 选择模板插入 —", "") };
        items.AddRange(language == ScriptLanguage.JavaScript ? JavaScriptTemplates : CSharpTemplates);
        TemplateBox.ItemsSource = items;
        TemplateBox.SelectedIndex = 0;
        TemplateHint.Text = $"语言：{(language == ScriptLanguage.JavaScript ? "JavaScript" : "C#")} · 插入到光标位置";

        Loaded += (_, _) =>
        {
            CodeBox.Focus();
            CodeBox.CaretIndex = CodeBox.Text.Length;
            CodeBox.ScrollToEnd();
        };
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
