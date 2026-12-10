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
        new("return 表达式", """
            // 最简单的代码块：直接返回一个常量。
            // 使用外部变量时，在 InputVars 填变量名，代码里用同名变量即可（不写大括号）。
            return 1;
            """),
        new("数字转换与运算", """
            // InputVars 填 a、b（字符串形式的数字）。
            // parseInt / parseFloat 把字符串转成数字后再运算。
            return parseInt(a) + parseFloat(b) * 2;
            """),
        new("字符串处理", """
            // InputVars 填 name、a。
            // trim 去掉首尾空格；padStart(4,"0") 左侧补零凑足 4 位。
            return name.trim() + "-" + a.padStart(4, "0");
            """),
        new("条件三元", """
            // InputVars 填 score（字符串形式的数字）。
            // 语法：条件 ? 成立时的值 : 不成立时的值；这里 >=60 返回“及格”。
            return parseInt(score) >= 60 ? "及格" : "不及格";
            """),
        new("for 循环求和", """
            // 计算 1+2+...+10 的和，无需 InputVars。
            // for 循环里把每次的 i 累加到 s，最后返回 s。
            var s = 0;
            for (var i = 1; i <= 10; i++) {
                s += i;
            }
            return s;
            """),
        new("数组拆分", """
            // InputVars 填 text（逗号分隔的字符串）。
            // split 按逗号拆成数组，返回元素个数和第一项。
            var arr = text.split(",");
            return arr.length + "-" + arr[0];
            """),
        new("正则清洗", """
            // InputVars 填 text。
            // 正则 /[0-9]/g 匹配所有数字，replace 去掉它们后再转大写。
            return text.replace(/[0-9]/g, "").toUpperCase();
            """),
        new("JSON 解析与生成", """
            // InputVars 填 text（JSON 字符串）。
            // JSON.parse 解析成对象，JSON.stringify 再序列化成文本。
            var obj = JSON.parse(text);
            return JSON.stringify(obj);
            """),
        new("列表解析与读取", """
            // 读取 JSON 列表：InputVars 填 list（值为 JSON 数组字符串）。
            // 解析后 a[0] 取第一项，a.length 取元素个数。
            var a = JSON.parse(list);
            return a[0] + '|' + a.length;
            """),
        new("字典解析与读取", """
            // 读取 JSON 对象：InputVars 填 dict（值为 JSON 对象字符串）。
            // 解析后用 d.字段名 取值，如 d.name、d.city。
            var d = JSON.parse(dict);
            return d.name + '-' + d.city;
            """),
        new("二维数组按行列读取", """
            // 读取二维数组：InputVars 填 rows（值为 JSON 二维数组字符串）。
            // r[行][列] 取值（下标从 0 开始），这里取第 2 行的第 1、2 列。
            var r = JSON.parse(rows);
            return r[1][0] + ':' + r[1][1];
            """),
        new("列表追加后输出 JSON", """
            // 修改 JSON 列表：InputVars 填 list（值为 JSON 数组字符串）。
            // push 追加一项，再用 stringify 输出成 JSON 文本供后续命令使用。
            var a = JSON.parse(list);
            a.push('新项');
            return JSON.stringify(a);
            """),
        new("当前时间", """
            // 返回当前 UTC 时间的 ISO 字符串，无需 InputVars。
            return new Date().toISOString();
            """),
        new("生成S7地址 I0.0~I10.7", """
            // 生成西门子 S7 寄存器地址 I0.0 ~ I10.7（字节 0~10，每字节 8 位，共 88 个）。
            // 改 prefix 可换区域：I 输入 / Q 输出 / M 位存储 / V 变量区；改 maxByte 改最大字节号。
            // 返回 JSON 列表，后续用“提取元素”命令按 [索引] 取单个地址（如 [87] = I10.7）。
            var prefix = "I";
            var maxByte = 10;
            var addrs = [];
            for (var b = 0; b <= maxByte; b++) {
                for (var bit = 0; bit <= 7; bit++) {
                    addrs.push(prefix + b + "." + bit);
                }
            }
            return JSON.stringify(addrs);
            """),
        new("行注释", """
            // 在这里写说明（// 之后的内容不会被执行，可用来给代码做注释）
            """)
    ];

    private static readonly TemplateItem[] CSharpTemplates =
    [
        new("return 表达式", """
            // 最简单的代码块：直接返回一个常量。
            // 使用外部变量时，在 InputVars 填变量名，代码里用同名变量即可（不写大括号）。
            return 1;
            """),
        new("数字转换与运算", """
            // InputVars 填 a、b（字符串形式的数字）。
            // int.Parse / double.Parse 把字符串转成数字后再运算。
            return int.Parse(a) + double.Parse(b) * 2;
            """),
        new("字符串处理", """
            // InputVars 填 name、a。
            // TrimEnd 去掉尾部空白；PadLeft(4,'0') 左侧补零凑足 4 位。
            return name.TrimEnd() + "-" + a.PadLeft(4, '0');
            """),
        new("条件三元", """
            // InputVars 填 score（字符串形式的数字）。
            // 语法：条件 ? 成立时的值 : 不成立时的值；这里 >=60 返回“及格”。
            return int.Parse(score) >= 60 ? "及格" : "不及格";
            """),
        new("for 循环求和", """
            // 计算 1+2+...+10 的和，无需 InputVars。
            // for 循环里把每次的 i 累加到 s，最后返回 s。
            int s = 0;
            for (int i = 1; i <= 10; i++) {
                s += i;
            }
            return s;
            """),
        new("LINQ 反转拼接", """
            // InputVars 填 text（逗号分隔的字符串）。
            // Split 拆成数组，Reverse 反转顺序，Join 再拼回字符串。
            return string.Join(",", text.Split(',').Reverse());
            """),
        new("替换截取", """
            // InputVars 填 text。
            // 先去掉所有空格，再截取前 5 个字符（不足 5 个则取全部）。
            return text.Replace(" ", "").Substring(0, Math.Min(5, text.Length));
            """),
        new("当前时间", """
            // 返回本地当前时间，无需 InputVars。
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            """),
        new("JSON 列表解析", """
            // 读取 JSON 列表：InputVars 填 data（值为 JSON 数组字符串）。
            // JsonDocument.Parse 解析；RootElement[0] 取第一项，GetArrayLength 取元素个数。
            var doc = System.Text.Json.JsonDocument.Parse(data);
            return doc.RootElement[0].GetString() + "|" + doc.RootElement.GetArrayLength();
            """),
        new("JSON 字典解析", """
            // 读取 JSON 对象：InputVars 填 obj（值为 JSON 对象字符串）。
            // 解析后用 GetProperty("字段名") 取值。
            var doc = System.Text.Json.JsonDocument.Parse(obj);
            return doc.RootElement.GetProperty("name").GetString();
            """),
        new("读取文本文件", """
            // 读取文本：InputVars 填 path（完整文件路径）；这里演示固定路径，可改为用 path 变量。
            // ReadAllLines 按行读入数组，UTF8 编码；返回行数和第一行。
            var lines = System.IO.File.ReadAllLines(@"C:\data\names.txt", System.Text.Encoding.UTF8);
            return lines.Length + "|" + lines[0];
            """),
        new("读取 CSV 字段", """
            // 读取 CSV：InputVars 填 path（完整文件路径）；这里演示固定路径，可改为用 path 变量。
            // Skip(1) 跳过表头，Split(',')[0] 取每行第一列，这里统计条数。
            var lines = System.IO.File.ReadAllLines(@"C:\data\data.csv", System.Text.Encoding.UTF8);
            return lines.Skip(1).Select(l => l.Split(',')[0]).ToArray().Length.ToString();
            """),
        new("写入文本文件", """
            // 写入文本到文件（覆盖）：InputVars 填 path（完整路径）、text（要写入的内容）。
            // WriteAllText 会覆盖原文件，UTF8 编码不乱码；返回写入结果提示。
            System.IO.File.WriteAllText(path, text, System.Text.Encoding.UTF8);
            return "已写入：" + path;
            """),
        new("追加文本到文件", """
            // 追加一行到文件末尾（不覆盖）：InputVars 填 path（完整路径）、text（要追加的内容）。
            // AppendAllText 在原内容后追加；"\n" 是换行，UTF8 编码。
            System.IO.File.AppendAllText(path, text + "\n", System.Text.Encoding.UTF8);
            return "已追加：" + path;
            """),
        new("写入 CSV 文件", """
            // 写入 CSV：InputVars 填 path（完整路径）、rows（用换行分隔的多行文本，每行一条记录）。
            // 先按换行拆成字符串数组，再用 WriteAllLines 逐行写入，UTF8 编码。
            var arr = rows.Split('\n');
            System.IO.File.WriteAllLines(path, arr, System.Text.Encoding.UTF8);
            return "已写入 " + arr.Length + " 行：" + path;
            """),
        new("输出中文 JSON 列表", """
            // 生成保留中文的 JSON 文本，无需 InputVars。
            // JsonSerializer 默认把中文转成 \uXXXX；UnsafeRelaxedJsonEscaping 可直接保留中文。
            var opts = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            return System.Text.Json.JsonSerializer.Serialize(new [] { "张三", "李四" }, opts);
            """),
        new("try-catch 容错", """
            // 带容错的解析：InputVars 填 a（字符串形式的数字）。
            // int.Parse 失败会抛异常，catch 里返回 0 兜底，避免脚本中断。
            try {
                return int.Parse(a);
            } catch {
                return 0;
            }
            """),
        new("生成S7地址 I0.0~I10.7", """
            // 生成西门子 S7 寄存器地址 I0.0 ~ I10.7（字节 0~10，每字节 8 位，共 88 个）。
            // 改 prefix 可换区域：I 输入 / Q 输出 / M 位存储 / V 变量区；改 maxByte 改最大字节号。
            // 返回 JSON 列表，后续用“提取元素”命令按 [索引] 取单个地址（如 [87] = I10.7）。
            string prefix = "I";
            int maxByte = 10;
            var addrs = new List<string>();
            for (int b = 0; b <= maxByte; b++) {
                for (int bit = 0; bit <= 7; bit++) {
                    addrs.Add(prefix + b + "." + bit);
                }
            }
            var opts = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            return System.Text.Json.JsonSerializer.Serialize(addrs, opts);
            """),
        new("行注释", """
            // 在这里写说明（// 之后的内容不会被执行，可用来给代码做注释）
            """)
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
