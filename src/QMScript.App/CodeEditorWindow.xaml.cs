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

    // ===== 外部脚本分语言常用模板：选中预设后按语言列出，插入即可运行 =====
    private static readonly TemplateItem[] PythonTemplates =
    [
        new("输出文本（结果）", """
            # 标准输出即结果，写回 OutputVar
            print("你好，世界")
            """),
        new("读取输入变量 name", """
            # InputVars 填 name；runner 已注入同名变量 name，也可用 os.environ 读取
            print("收到：" + name)
            """),
        new("数字转换与运算", """
            # InputVars 填 a,b（字符串形式数字）：直接相加会拼接，先转数字
            total = int(a) + float(b) * 2
            print("结果：" + str(total))
            """),
        new("字符串处理", """
            # trim 去空格，split 拆分，join 合并，zfill 补零
            s = "  张三,李四  ".strip()
            parts = [p for p in s.split(",") if p]
            print("/".join(parts) + " 共" + str(len(parts)) + "项")
            """),
        new("判断 if / else", """
            # InputVars 填 score（字符串形式数字）
            n = int(score)
            print("及格" if n >= 60 else "不及格")
            """),
        new("for 循环求和", """
            total = 0
            for i in range(1, 11):
                total += i
            print("1..10 的和 = " + str(total))
            """),
        new("读取 vars.json", """
            # QM_VARS_FILE 是 vars.json 路径，UTF-8 明文
            import json
            with open(QM_VARS_FILE, encoding="utf-8") as f:
                data = json.load(f)
            print("name = " + data.get("name", ""))
            """),
        new("生成 JSON 列表", """
            # 输出 JSON 文本，后续用“提取元素”按 [索引] 取值
            import json
            arr = ["I0.0", "I0.1", "Q0.0"]
            print(json.dumps(arr, ensure_ascii=False))
            """),
        new("写入结果文件（ResultFile）", """
            # 结果模式选 ResultFile 时用：把内容写入 QM_RESULT_FILE
            with open(QM_RESULT_FILE, "w", encoding="utf-8") as f:
                f.write("这是结果内容")
            """),
        new("读写文本文件", """
            # InputVars 填 path（完整路径）
            import os
            with open(path, "w", encoding="utf-8") as f:
                f.write("第一行\\n第二行\\n")
            with open(path, encoding="utf-8") as f:
                print(f.read())
            """),
        new("延时", """
            import time
            time.sleep(1)   # 秒；可用小数如 0.5
            print("延时结束")
            """),
        new("异常处理", """
            # 出错时写状态栏的是 stderr；try/except 让脚本继续给结果
            try:
                n = int("abc")
            except Exception as e:
                print("出错了：" + str(e))
            """)
    ];

    private static readonly TemplateItem[] PowerShellTemplates =
    [
        new("输出文本（结果）", """
            # Write-Output 的内容即结果，写回 OutputVar
            Write-Output "你好，世界"
            """),
        new("读取输入变量 name", """
            # InputVars 填 name；runner 已注入 $name，也可用 $env:name
            Write-Output ("收到：" + $name)
            """),
        new("数字转换与运算", """
            # InputVars 填 a,b（字符串形式数字），先转数字再相加
            $total = [int]$a + [double]$b * 2
            Write-Output ("结果：" + $total)
            """),
        new("字符串处理", """
            # Trim 去空格，-split 拆分，-join 合并，PadLeft 补零
            $s = "  张三,李四  ".Trim()
            $parts = $s -split ","
            Write-Output (($parts -join "/") + " 共" + $parts.Count + "项")
            """),
        new("判断 if / else", """
            # InputVars 填 score（字符串形式数字）
            $n = [int]$score
            if ($n -ge 60) { Write-Output "及格" } else { Write-Output "不及格" }
            """),
        new("for 循环求和", """
            $total = 0
            for ($i = 1; $i -le 10; $i++) { $total += $i }
            Write-Output ("1..10 的和 = " + $total)
            """),
        new("读取 vars.json", """
            # QM_VARS_FILE 是 vars.json 路径
            $data = Get-Content -Raw -Encoding UTF8 $QM_VARS_FILE | ConvertFrom-Json
            Write-Output ("name = " + $data.name)
            """),
        new("生成 JSON 列表", """
            $arr = @("I0.0", "I0.1", "Q0.0")
            Write-Output ($arr | ConvertTo-Json -Compress)
            """),
        new("写入结果文件（ResultFile）", """
            # 结果模式选 ResultFile 时用
            [IO.File]::WriteAllText($QM_RESULT_FILE, "这是结果内容", [Text.Encoding]::UTF8)
            """),
        new("读写文本文件", """
            # InputVars 填 path（完整路径）
            [IO.File]::WriteAllText($path, "第一行`n第二行`n", [Text.Encoding]::UTF8)
            $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
            Write-Output $text
            """),
        new("延时", """
            Start-Sleep -Milliseconds 500
            Write-Output "延时结束"
            """),
        new("异常处理", """
            try {
                $n = [int]"abc"
            } catch {
                Write-Output ("出错了：" + $_.Exception.Message)
            }
            """)
    ];

    private static readonly TemplateItem[] VBScriptTemplates =
    [
        new("输出文本（结果）", """
            ' WScript.Echo 的内容即结果，写回 OutputVar
            WScript.Echo "你好，世界"
            """),
        new("读取输入变量 name", """
            ' InputVars 填 name；runner 已注入同名变量 name
            WScript.Echo "收到：" & name
            """),
        new("数字转换与运算", """
            ' InputVars 填 a,b（字符串形式数字），CInt/CDbl 转换
            total = CInt(a) + CDbl(b) * 2
            WScript.Echo "结果：" & total
            """),
        new("字符串处理", """
            s = "  张三,李四  "
            s = Trim(s)
            arr = Split(s, ",")
            WScript.Echo Join(arr, "/") & " 共" & UBound(arr) + 1 & "项"
            """),
        new("判断 if / else", """
            ' InputVars 填 score（字符串形式数字）
            n = CInt(score)
            If n >= 60 Then
                WScript.Echo "及格"
            Else
                WScript.Echo "不及格"
            End If
            """),
        new("For 循环求和", """
            total = 0
            For i = 1 To 10
                total = total + i
            Next
            WScript.Echo "1..10 的和 = " & total
            """),
        new("Do While 循环", """
            i = 1
            Do While i <= 5
                WScript.Echo "第" & i & "次"
                i = i + 1
            Loop
            """),
        new("写入结果文件（ResultFile）", """
            ' 结果模式选 ResultFile 时用；QM_SH 由 runner 注入
            Set f = CreateObject("Scripting.FileSystemObject").OpenTextFile(QM_RESULT_FILE, 2, True, -1)
            f.Write "这是结果内容"
            f.Close
            """),
        new("读写文本文件", """
            ' InputVars 填 path（完整路径）；-1 表示 Unicode 写入
            Set fso = CreateObject("Scripting.FileSystemObject")
            Set w = fso.OpenTextFile(path, 2, True, -1)
            w.WriteLine "第一行"
            w.Close
            Set r = fso.OpenTextFile(path, 1, False, -1)
            WScript.Echo r.ReadAll
            r.Close
            """),
        new("延时", """
            WScript.Sleep 500   ' 毫秒
            WScript.Echo "延时结束"
            """),
        new("异常处理", """
            On Error Resume Next
            n = CInt("abc")
            If Err.Number <> 0 Then
                WScript.Echo "出错了：" & Err.Description
                Err.Clear
            End If
            On Error GoTo 0
            """)
    ];

    private static readonly TemplateItem[] BatchTemplates =
    [
        new("输出文本（结果）", """
            @echo off
            echo 你好，世界
            """),
        new("读取输入变量 name", """
            @echo off
            echo 收到：%name%
            """),
        new("数字运算", """
            @echo off
            set /a total=3+5*2
            echo 结果：%total%
            """),
        new("字符串拼接与截取", """
            @echo off
            set "a=Hello"
            set "b=World"
            echo %a% %b%
            echo 前3字符：%a:~0,3%
            """),
        new("判断 if / else", """
            @echo off
            if %n% GEQ 60 (echo 及格) else (echo 不及格)
            """),
        new("for 循环", """
            @echo off
            for /L %%i in (1,1,5) do echo 第%%i次
            """),
        new("遍历目录文件", """
            @echo off
            for %%f in (*.txt) do echo %%f
            """),
        new("写入结果文件（ResultFile）", """
            @echo off
            > "%QM_RESULT_FILE%" echo 这是结果内容
            """),
        new("读取文件每一行", """
            @echo off
            for /F "usebackq delims=" %%L in ("%path%") do echo %%L
            """),
        new("延时", """
            @echo off
            timeout /T 2 /NOBREAK >nul
            echo 延时结束
            """),
        new("调用系统命令", """
            @echo off
            ping -n 1 127.0.0.1 >nul
            echo 命令执行完成，退出码 %ERRORLEVEL%
            """)
    ];

    private static readonly TemplateItem[] CustomScriptTemplates =
    [
        new("读取环境变量 name", """
            rem Custom 预设不做变量注入，自行从环境变量读取：
            rem Python:     os.environ.get("name", "")
            rem PowerShell: $env:name
            rem VBScript:   CreateObject("WScript.Shell").ExpandEnvironmentStrings("%name%")
            rem Batch:      %name%
            """),
        new("写入结果文件（ResultFile）", """
            rem 解释器命令支持 {result} 占位符；脚本也可读环境变量 QM_RESULT_FILE
            rem 写入该文件的内容即结果（UTF-8）
            """)
    ];

    private static TemplateItem[] TemplatesForPreset(ExternalScriptPreset preset) => preset switch
    {
        ExternalScriptPreset.Python => PythonTemplates,
        ExternalScriptPreset.PowerShell => PowerShellTemplates,
        ExternalScriptPreset.VBScript => VBScriptTemplates,
        ExternalScriptPreset.Batch => BatchTemplates,
        _ => CustomScriptTemplates
    };

    public string Code { get; private set; } = "";
    private bool _settingTemplate;
    private ExternalScriptPreset? _externalPreset;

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

    /// <summary>外部脚本放大编辑：按预设提供对应语言的模板与提示。</summary>
    public CodeEditorWindow(string title, string hint, string code, ExternalScriptPreset preset)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        HintText.Text = hint;
        CodeBox.Text = code;
        Code = code;
        _externalPreset = preset;
        BuildTemplateItems();
        TemplateHint.Text = $"外部脚本：{preset} · 插入到光标位置";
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
        if (_externalPreset.HasValue)
        {
            var preset = _externalPreset.Value;
            items.AddRange(TemplatesForPreset(preset));
            string langName = preset switch
            {
                ExternalScriptPreset.Python => "Python",
                ExternalScriptPreset.PowerShell => "PowerShell",
                ExternalScriptPreset.VBScript => "VBScript",
                ExternalScriptPreset.Batch => "Batch",
                _ => ""
            };
            foreach (var t in UserLibrary.LoadTemplates().Templates)
            {
                if (string.IsNullOrWhiteSpace(t.Name)) continue;
                if (t.Language != "全部" && !string.Equals(t.Language, langName, StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new TemplateItem("自定义：" + t.Name, t.Content, true));
            }
        }
        else
        {
            items.AddRange(_language == ScriptLanguage.JavaScript ? JavaScriptTemplates : CSharpTemplates);
            string lang = _language == ScriptLanguage.JavaScript ? "JavaScript" : "C#";
            foreach (var t in UserLibrary.LoadTemplates().Templates)
            {
                if (string.IsNullOrWhiteSpace(t.Name)) continue;
                if (t.Language != "全部" && !string.Equals(t.Language, lang, StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new TemplateItem("自定义：" + t.Name, t.Content, true));
            }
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
