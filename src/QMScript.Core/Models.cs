using System.ComponentModel;
using System.Text.Json.Serialization;

namespace QMScript.Core;

public enum KeyAction { Press, Down, Up }
public enum TextMethod { Unicode, ScanCode, Clipboard }
public enum MouseAction
{
    Move, MoveRelative,
    LeftClick, RightClick, MiddleClick, DoubleClick,
    LeftDown, LeftUp, RightDown, RightUp, MiddleDown, MiddleUp,
    WheelUp, WheelDown
}
public enum FocusMoveMode { Center, ClickablePoint }
public enum ConditionKind { Always, WindowTitleContains, ForegroundProcessContains, VariableEquals, VariableGreaterThan, ExpressionTrue, ClipboardContains }
public enum ScriptLanguage { JavaScript, CSharp }
public enum ExternalScriptPreset { Python, PowerShell, VBScript, Batch, Custom }
public enum ExternalScriptEncoding { Utf8, Utf8Bom, Utf16Le }
public enum ExternalVariableMode { Environment, JsonFile }
public enum ExternalResultMode { ResultFile, Stdout }
public enum TextCaseMode { Upper, Lower, Title }
public enum CaseSourceKind { Clipboard, Variable, Literal }
public enum DataKind { List, Array2D, Dictionary }
public enum DataElementType { String, Number }
public enum CsvOutputKind { Array2D, ListOfDict }
public enum WindowAction { Activate, Close, Minimize, Maximize, Restore, Move, Resize, MoveResize, Hide, Show }
public enum WindowTargetKind { Foreground, Handle, TitleContains, ProcessContains }
public enum SequenceBase { Decimal, Octal, Hexadecimal }
public enum SequenceEndMode { ByCount, ByEnd }
public enum ColorValueFormat { Hex, Rgb, DecimalRgb, Bgr }
public enum GridClickButton { Left, Right, Double, None }

[Flags]
public enum PasswordCharKind
{
    Digits = 1,
    Upper = 2,
    Lower = 4,
    Special = 8,
    Custom = 16
}

public sealed class ScriptDocument : INotifyPropertyChanged
{
    private string _name = "新脚本";
    private bool _isSelected;
    private string _group = "未分组";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name
    {
        get => _name;
        set { _name = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected))); }
    }

    [Description("所属分组")]
    public string Group
    {
        get => _group;
        set { _group = string.IsNullOrWhiteSpace(value) ? "未分组" : value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Group))); }
    }

    public int RepeatCount { get; set; } = 1;
    public List<ScriptCommand> Commands { get; set; } = new();

    /// <summary>
    /// 该脚本在脚本目录中对应的实际文件名（仅文件名，不含路径）。
    /// 仅运行时使用，不写入 JSON：让磁盘文件名与显示名 Name 解耦。
    /// - 加载时从磁盘文件填入，此后保持稳定；
    /// - 改名只改 Name、不动 SourceFile，因此不会留下孤儿文件；
    /// - 删除时按 SourceFile 精准命中真实文件，避免按 Name 拼错文件名。
    /// </summary>
    [JsonIgnore]
    public string? SourceFile { get; set; }
}

public sealed class KeyNameConverter : StringConverter
{
    public static readonly string[] StandardKeys =
    {
        "Enter", "Tab", "Esc", "Space", "Backspace", "Delete", "Insert", "Home", "End",
        "PageUp", "PageDown", "Up", "Down", "Left", "Right",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M",
        "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
        "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
        "-", "=", "[", "]", "\\", ";", "'", ",", ".", "/", "`"
    };

    public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
    public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;
    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(StandardKeys);
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(KeyCommand), "key")]
[JsonDerivedType(typeof(HotkeyCommand), "hotkey")]
[JsonDerivedType(typeof(TextCommand), "text")]
[JsonDerivedType(typeof(MouseCommand), "mouse")]
[JsonDerivedType(typeof(FocusMoveCommand), "focusmove")]
[JsonDerivedType(typeof(GridCellClickCommand), "gridcellclick")]
[JsonDerivedType(typeof(DelayCommand), "delay")]
[JsonDerivedType(typeof(LoopCommand), "loop")]
[JsonDerivedType(typeof(IfCommand), "if")]
[JsonDerivedType(typeof(SetVarCommand), "setvar")]
[JsonDerivedType(typeof(IncVarCommand), "incvar")]
[JsonDerivedType(typeof(DecVarCommand), "decvar")]
[JsonDerivedType(typeof(ConcatCommand), "concat")]
[JsonDerivedType(typeof(ScriptBlockCommand), "scriptblock")]
[JsonDerivedType(typeof(ExternalScriptCommand), "externalscript")]
[JsonDerivedType(typeof(GotoCommand), "goto")]
[JsonDerivedType(typeof(LabelCommand), "label")]
[JsonDerivedType(typeof(CaseCommand), "case")]
[JsonDerivedType(typeof(BuildListCommand), "buildlist")]
[JsonDerivedType(typeof(ReadTextCommand), "readtext")]
[JsonDerivedType(typeof(ReadCsvCommand), "readcsv")]
[JsonDerivedType(typeof(GetItemCommand), "getitem")]
[JsonDerivedType(typeof(CountCommand), "count")]
[JsonDerivedType(typeof(WindowCommand), "window")]
[JsonDerivedType(typeof(SequenceCommand), "sequence")]
[JsonDerivedType(typeof(GetColorCommand), "getcolor")]
[JsonDerivedType(typeof(PasswordCommand), "password")]
[JsonDerivedType(typeof(TextSnippetCommand), "textsnippet")]
[JsonDerivedType(typeof(InputCommand), "input")]
[JsonDerivedType(typeof(StopCommand), "stop")]
public abstract class ScriptCommand
{
    [Description("命令唯一标识，由程序自动生成，一般无需修改。")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [Description("是否启用该命令；设为 False 后运行时跳过此命令。")]
    public bool Enabled { get; set; } = true;

    [Description("命令显示名称，显示在可视化编辑树中；留空时使用命令类型描述。")]
    public string Label { get; set; } = "";

    [Description("命令备注，仅用于说明用途，不影响运行。")]
    public string Comment { get; set; } = "";
}

public sealed class KeyCommand : ScriptCommand
{
    [Description("要发送的按键。可从下拉列表选择常用键（Enter、Tab、方向键、F1-F12、字母数字等），也可用“捕获按键”直接按键录入。")]
    [TypeConverter(typeof(KeyNameConverter))]
    public string Key { get; set; } = "Enter";

    [Description("按键方式：Press = 按下并抬起一次；Down = 只按下不抬起；Up = 只抬起。Down 与 Up 配合可实现按住再松开。")]
    public KeyAction Action { get; set; } = KeyAction.Press;
}

public sealed class HotkeyCommand : ScriptCommand
{
    [Description("组合键的按键列表，例如 Ctrl、A；修饰键（Ctrl/Alt/Shift）放前面，主键放最后。运行时依次按下、再逆序抬起。可用“捕获组合键”录入。")]
    public string[] Keys { get; set; } = { "Ctrl", "A" };
}

public sealed class TextCommand : ScriptCommand
{
    [Description("要录入的文本内容。支持 {{变量名}} 展开为变量当前值；文本中的换行会转换成回车键。")]
    public string Value { get; set; } = "";

    [Description("文本注入方式：Unicode / ScanCode 均按 Unicode 字符注入；Clipboard 会先把文本写入剪贴板再按 Ctrl+V（会覆盖原剪贴板内容）。")]
    public TextMethod Method { get; set; } = TextMethod.Unicode;

    [Description("是否自动去掉 {{变量}} 展开后变量值尾部的空白字符（空格、Tab、换行）。默认 True，可避免录入多余空格。")]
    public bool TrimVariables { get; set; } = true;
}

public sealed class MouseCommand : ScriptCommand
{
    [Description("鼠标动作：Move = 移动到指定绝对坐标 X/Y；MoveRelative = 在当前光标位置基础上按 OffsetX/OffsetY 相对移动（无需填 X/Y）；LeftClick/RightClick/MiddleClick/DoubleClick = 点击（按住时长见 DownUpDelayMs）；LeftDown/LeftUp、RightDown/RightUp、MiddleDown/MiddleUp = 单独按下与弹起（可配合“延时”命令实现任意按住时长与拖拽）；WheelUp/WheelDown = 滚轮。")]
    public MouseAction Action { get; set; } = MouseAction.LeftClick;

    [Description("绝对坐标的横坐标（屏幕像素，左上角为 0）。仅 Move 与点击命令使用；点击时 X 与 Y 都为 0 表示在“当前光标位置”直接点击。")]
    public int X { get; set; }

    [Description("绝对坐标的纵坐标（屏幕像素，左上角为 0）。仅 Move 与点击命令使用；点击时 X 与 Y 都为 0 表示在“当前光标位置”直接点击。")]
    public int Y { get; set; }

    [Description("相对移动的水平偏移像素：正数向右、负数向左。仅 MoveRelative 使用，不需要填写 X/Y。")]
    public int OffsetX { get; set; }

    [Description("相对移动的垂直偏移像素：正数向下、负数向上。仅 MoveRelative 使用，不需要填写 X/Y。")]
    public int OffsetY { get; set; }

    [Description("滚轮滚动的格数（1 格 = 120 单位）。仅 WheelUp / WheelDown 使用。")]
    public int WheelAmount { get; set; } = 1;

    [Description("点击动作中“按下”与“弹起”之间保持的毫秒数（按住时长），默认 0 = 立即弹起（与旧行为一致）。适当增大可让目标程序更可靠地识别点击，例如自绘勾选框可设为 50~200。仅 LeftClick/RightClick/MiddleClick/DoubleClick 使用；单独 Down/Up 动作请用“延时”命令控制间隔。")]
    public int DownUpDelayMs { get; set; }
}

/// <summary>把鼠标移动到当前键盘焦点所在元素的中心（或可点击点）。
/// 对 WPS 表格 / Excel 会自动改用选中单元格的精确屏幕中心（通过 COM 自动化读取）。</summary>
public sealed class FocusMoveCommand : ScriptCommand
{
    [Description("定位方式：Center 取焦点元素矩形中心；ClickablePoint 取该元素可点击位置（矩形中心无效时自动回退）。")]
    public FocusMoveMode Mode { get; set; } = FocusMoveMode.Center;

    [Description("定位后的微调偏移 X（像素），正数向右、负数向左；一般填 0。")]
    public int OffsetX { get; set; }

    [Description("定位后的微调偏移 Y（像素），正数向下、负数向上；一般填 0。")]
    public int OffsetY { get; set; }

    [Description("获取焦点位置的等待超时毫秒，默认 1000；超时仍未取到有效位置则跳过该命令并记录状态栏。")]
    public int TimeoutMs { get; set; } = 1000;
}

/// <summary>
/// 点击自绘表格的当前选中单元格：按标题定位表格窗格，截图识别深色实线选中框，移到其中心并点击。
/// 适用于 STEP 7-Micro/WIN SMART 等不暴露 UIA/MSAA 焦点信息的老式自绘网格。
/// </summary>
public sealed class GridCellClickCommand : ScriptCommand
{
    [Description("表格窗格的标题关键词（包含匹配），默认“全局变量表”。窗口停靠在任意方向都能通过标题定位；例如“全局变量表”“符号表”。")]
    public string TableTitle { get; set; } = "全局变量表";

    [Description("识别到选中框后的点击方式：Left 左键单击（勾选框常用）、Right 右键、Double 双击、None 只移动鼠标到焦点不点击。")]
    public GridClickButton ClickButton { get; set; } = GridClickButton.Left;

    [Description("鼠标移动到焦点位置后、执行点击前停留的毫秒数，默认 150。适当增大可避免自绘表格来不及处理鼠标移动而点空。")]
    public int DelayBeforeClickMs { get; set; } = 150;

    [Description("点击时“按下”与“弹起”之间保持的毫秒数，默认 0 = 立即弹起。自绘勾选框若单击不生效，可试试 50~200。")]
    public int DownUpDelayMs { get; set; }

    [Description("高级：表格数据视图的窗口类名关键词（包含匹配），默认“AfxWnd”。STEP 7 的数据视图是 AfxWnd140；一般留空即可，仅在自动识别选错视图时才改。")]
    public string ViewClass { get; set; } = "AfxWnd";

    [Description("找不到表格或未识别到选中框时，是否仅记录状态栏日志而不中断脚本，默认 True。")]
    public bool ContinueOnError { get; set; } = true;
}

public sealed class DelayCommand : ScriptCommand
{
    [Description("暂停的毫秒数，例如 500 表示等待半秒。若填写了 MsExpression，则优先使用表达式结果。")]
    public int Ms { get; set; } = 200;

    [Description("延时毫秒表达式，支持 {{变量}} 与四则运算，如 {{wait}} * 100。留空则使用 Ms 数值；计算失败时回退到 Ms。")]
    public string MsExpression { get; set; } = "";
}

public sealed class LoopCommand : ScriptCommand
{
    [Description("循环执行次数。填 0 或负数时按 100000 次安全上限处理。若填写了 CountExpression，则优先使用表达式结果。")]
    public int Count { get; set; } = 1;

    [Description("循环次数表达式，支持 {{变量}} 与四则运算，如 {{n}} 或 {{n}} * 2。仅在进入循环时求值一次，循环中改变变量不会改变本轮次数；留空则使用 Count 数值；计算失败时回退到 Count。")]
    public string CountExpression { get; set; } = "";

    [Description("每轮的索引变量名，默认 i，从 0 开始递增；可在表达式中用 {{i}} 引用当前轮次。")]
    public string IndexVar { get; set; } = "i";

    [Description("每轮命令执行完毕后等待的毫秒数；0 表示不等待。")]
    public int WaitMs { get; set; }

    [Description("循环体命令列表。可拖入其他命令，也可继续嵌套循环与判断。")]
    public List<ScriptCommand> Body { get; set; } = new();
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class ConditionSpec
{
    [Description("判断类型：Always（始终成立）、WindowTitleContains（前台窗口标题包含关键词）、ForegroundProcessContains（前台进程名包含关键词）、VariableEquals（变量相等）、VariableGreaterThan（变量大于）、ExpressionTrue（表达式非 0）、ClipboardContains（剪贴板文本包含关键词）。")]
    public ConditionKind Kind { get; set; } = ConditionKind.Always;

    [Description("关键词或表达式文本：WindowTitleContains / ForegroundProcessContains / ClipboardContains 时填包含关键词；ExpressionTrue 时填表达式（仅支持 + - * / % 四则运算与 {{变量}}，不支持 > < == 比较符），如 {{count}} + 1。大小比较请用 VariableGreaterThan。")]
    public string Value { get; set; } = "";

    [Description("变量判断时的变量名，如 i、count。VariableEquals 与 VariableGreaterThan 使用。")]
    public string VarName { get; set; } = "i";

    [Description("变量比较的目标值。VariableEquals 按数值或字符串比较；VariableGreaterThan 按数值比较。")]
    public string Expected { get; set; } = "";

    public override string ToString() => Kind switch
    {
        ConditionKind.Always => "始终成立",
        ConditionKind.WindowTitleContains => $"标题包含“{Value}”",
        ConditionKind.ForegroundProcessContains => $"进程包含“{Value}”",
        ConditionKind.VariableEquals => $"{VarName} == {Expected}",
        ConditionKind.VariableGreaterThan => $"{VarName} > {Expected}",
        ConditionKind.ExpressionTrue => $"表达式：{Value}",
        ConditionKind.ClipboardContains => $"剪贴板包含“{Value}”",
        _ => Kind.ToString()
    };
}

public sealed class IfCommand : ScriptCommand
{
    [Description("判断条件，展开后设置 Kind、Value、VarName、Expected 四个子属性。")]
    public ConditionSpec Condition { get; set; } = new();

    [Description("条件成立时执行的命令列表。")]
    public List<ScriptCommand> Then { get; set; } = new();

    [Description("条件不成立时执行的命令列表；可为空。")]
    public List<ScriptCommand> Else { get; set; } = new();
}

public sealed class SetVarCommand : ScriptCommand
{
    [Description("要赋值的变量名，如 i、total。未定义变量按 0 参与计算。")]
    public string Name { get; set; } = "i";

    [Description("计算表达式，结果存入变量。支持 + - * / %、括号、{{变量}} 以及 abs/min/max/round/floor/ceil/sqrt/pow 函数，如 {{i}} + 1。")]
    public string Expression { get; set; } = "{{i}} + 1";
}

/// <summary>变量递增：Name += Step（Step 支持表达式与变量）。</summary>
public sealed class IncVarCommand : ScriptCommand
{
    [Description("要递增的变量名，如 i。")]
    public string Name { get; set; } = "i";

    [Description("递增步长，支持数字或表达式，默认 1；例如 {{step}} * 2。")]
    public string Step { get; set; } = "1";
}

/// <summary>变量递减：Name -= Step（Step 支持表达式与变量）。</summary>
public sealed class DecVarCommand : ScriptCommand
{
    [Description("要递减的变量名，如 i。")]
    public string Name { get; set; } = "i";

    [Description("递减步长，支持数字或表达式，默认 1；例如 {{step}} * 2。")]
    public string Step { get; set; } = "1";
}

/// <summary>字符串拼接：把模板中的 {{变量}} 替换为变量值并与字面文本拼接，结果存入变量。</summary>
public sealed class ConcatCommand : ScriptCommand
{
    /// <summary>结果变量名。</summary>
    [Description("拼接结果存入的变量名，如 line；之后可用 {{line}} 在“文本”命令中输出。")]
    public string Name { get; set; } = "text";

    /// <summary>拼接模板，字面文本与 {{变量}} 可任意混合。</summary>
    [Description("拼接模板，字面文本与 {{变量}} 可任意混合，如 订单号 {{no}} 第 {{i}} 条。")]
    public string Template { get; set; } = "";

    /// <summary>是否自动去除变量值转字符串后的尾部空白字符（默认开启）。</summary>
    [Description("是否自动去掉变量值转字符串后的尾部空白（空格/Tab/换行）。默认 True；只去尾部，不影响模板中手写的空格。")]
    public bool TrimValues { get; set; } = true;
}

/// <summary>脚本块：用 JavaScript 或 C# 编写代码，处理复杂运算与字符串。</summary>
public sealed class ScriptBlockCommand : ScriptCommand
{
    [Description("脚本语言：JavaScript（Jint 沙箱，较安全）或 CSharp（独立进程，能力完整）。")]
    public ScriptLanguage Language { get; set; } = ScriptLanguage.JavaScript;

    /// <summary>代码正文，最后一行表达式或 return 的值作为结果。</summary>
    [Description("代码正文。JS 写在函数体内、C# 写在静态方法体内；用 return 返回结果。可用“放大编辑”打开大窗口并插入常用模板。")]
    public string Code { get; set; } = "return 1 + 1;";

    /// <summary>注入到脚本中的变量名（逗号分隔），脚本内可直接以同名变量访问（字符串）。</summary>
    [Description("要注入脚本的变量名，逗号分隔，如 no,name；脚本内按同名字符串变量访问。代码块里写 {{变量名}} 不会被替换。")]
    public string InputVars { get; set; } = "";

    /// <summary>脚本结果写回的变量名。</summary>
    [Description("脚本返回值写入的变量名，如 result；之后用 {{result}} 输出。")]
    public string OutputVar { get; set; } = "result";

    /// <summary>执行超时毫秒。</summary>
    [Description("脚本最长执行时间（毫秒），默认 2000。超时后 JS 中止、C# 强制结束独立进程。")]
    public int TimeoutMs { get; set; } = 2000;
}

/// <summary>
/// 通用外部脚本块：把 Code 写成临时脚本文件，交给外部解释器（Python / PowerShell / VBScript / Batch / 自定义）执行。
/// 变量通过环境变量或 vars.json 注入；脚本的标准输出（或结果文件）写回 OutputVar。
/// </summary>
public sealed class ExternalScriptCommand : ScriptCommand
{
    [Description("预设：Python / PowerShell / VBScript / Batch / Custom（自定义）。切换预设会自动填好解释器、扩展名、编码等，之后仍可手动修改。")]
    public ExternalScriptPreset Preset { get; set; } = ExternalScriptPreset.PowerShell;

    [Description("解释器命令行，支持占位符 {script}（临时脚本路径）与 {dir}（临时目录）。例：python \"{script}\"；powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{script}\"。")]
    public string Interpreter { get; set; } = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{script}\"";

    [Description("临时脚本文件扩展名，如 .py / .ps1 / .vbs / .bat / .cmd。")]
    public string ScriptExtension { get; set; } = ".ps1";

    [Description("脚本文件编码：Utf8（无 BOM）/ Utf8Bom / Utf16Le。PowerShell 5.1 建议 Utf8Bom，VBScript 建议 Utf16Le。")]
    public ExternalScriptEncoding ScriptEncoding { get; set; } = ExternalScriptEncoding.Utf8Bom;

    [Description("变量注入方式：Environment=按同名环境变量注入（推荐，最通用）；JsonFile=额外写 vars.json 供脚本自行解析。两种模式都会设置环境变量。")]
    public ExternalVariableMode VariableMode { get; set; } = ExternalVariableMode.Environment;

    [Description("结果获取方式：Stdout=脚本标准输出作为结果（推荐，用 print / Write-Output / WScript.Echo / echo 输出）；ResultFile=脚本把结果写入环境变量 QM_RESULT_FILE 指向的文件。")]
    public ExternalResultMode ResultMode { get; set; } = ExternalResultMode.Stdout;

    [Description("脚本正文。Python 用 print(...)，PowerShell 用 Write-Output，VBScript 用 WScript.Echo，Batch 用 echo 输出；输出内容即结果。可用“放大编辑”写多行代码。")]
    public string Code { get; set; } = "# PowerShell 脚本块\nWrite-Output \"hello from PowerShell\"";

    [Description("要注入的变量名，逗号分隔，如 name,count；脚本内按同名变量读取（Python: os.environ[\"name\"]；PowerShell: $env:name；Batch: %name%）。")]
    public string InputVars { get; set; } = "";

    [Description("脚本输出写入的变量名，如 result；之后用 {{result}} 输出。")]
    public string OutputVar { get; set; } = "result";

    [Description("最长执行时间（毫秒），超时后强制结束整个进程树。默认 5000。")]
    public int TimeoutMs { get; set; } = 5000;

    [Description("可选工作目录；留空则使用系统临时目录。")]
    public string WorkingDirectory { get; set; } = "";
}

/// <summary>外部脚本预设：切换预设时把解释器/扩展名/编码/示例代码一次性写入命令。</summary>
public static class ExternalScriptPresets
{
    public sealed record Definition(
        string Interpreter, string ScriptExtension, ExternalScriptEncoding Encoding,
        ExternalVariableMode VariableMode, ExternalResultMode ResultMode, string Code, string Hint);

    private static readonly Definition PythonDef = new(
        "python \"{script}\"", ".py", ExternalScriptEncoding.Utf8,
        ExternalVariableMode.Environment, ExternalResultMode.Stdout,
        "# Python 脚本块\n# 输入变量在 InputVars 填名字，代码里用 os.environ[\"name\"] 读取（runner 也会注入同名变量 name）\nname = os.environ.get(\"name\", \"\")\nprint(\"hello, \" + name)",
        "需要本机安装 Python 并加入 PATH，或在解释器命令里写完整路径。");

    private static readonly Definition PowerShellDef = new(
        "powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File \"{script}\"", ".ps1", ExternalScriptEncoding.Utf8Bom,
        ExternalVariableMode.Environment, ExternalResultMode.Stdout,
        "# PowerShell 脚本块\n# 输入变量用 $env:name 读取（runner 也会注入同名变量 $name）\n$name = $env:name\nWrite-Output (\"hello, \" + $name)",
        "使用 Windows 自带 Windows PowerShell 5.1，无需额外安装。");

    private static readonly Definition VBScriptDef = new(
        "cscript.exe //Nologo \"{script}\"", ".vbs", ExternalScriptEncoding.Utf16Le,
        ExternalVariableMode.Environment, ExternalResultMode.Stdout,
        "' VBScript 脚本块\n' 输入变量用 WScript.Shell.ExpandEnvironmentStrings(\"%name%\") 读取\nSet sh = CreateObject(\"WScript.Shell\")\nname = sh.ExpandEnvironmentStrings(\"%name%\")\nWScript.Echo \"hello, \" & name",
        "使用 Windows 自带 cscript.exe；脚本以 UTF-16LE 编码保存以支持中文。");

    private static readonly Definition BatchDef = new(
        "cmd.exe /Q /C \"{script}\"", ".bat", ExternalScriptEncoding.Utf8,
        ExternalVariableMode.Environment, ExternalResultMode.Stdout,
        "@echo off\nchcp 65001 >nul\nrem 输入变量直接用 %name% 读取\necho hello, %name%",
        "使用 Windows 自带 cmd.exe；脚本里加 chcp 65001 保证中文输出为 UTF-8。");

    public static Definition? Get(ExternalScriptPreset preset) => preset switch
    {
        ExternalScriptPreset.Python => PythonDef,
        ExternalScriptPreset.PowerShell => PowerShellDef,
        ExternalScriptPreset.VBScript => VBScriptDef,
        ExternalScriptPreset.Batch => BatchDef,
        _ => null
    };

    /// <summary>把预设默认值写入命令；Custom 预设只改 Preset，不动其他属性。</summary>
    public static void ApplyTo(ExternalScriptCommand command, ExternalScriptPreset preset)
    {
        command.Preset = preset;
        var def = Get(preset);
        if (def == null) return;
        command.Interpreter = def.Interpreter;
        command.ScriptExtension = def.ScriptExtension;
        command.ScriptEncoding = def.Encoding;
        command.VariableMode = def.VariableMode;
        command.ResultMode = def.ResultMode;
        command.Code = def.Code;
    }
}

public sealed class GotoCommand : ScriptCommand
{
    [Description("要跳转到的标签名称，必须与某个“标签”命令的 Name 完全一致。")]
    public string TargetLabel { get; set; } = "";
}

public sealed class LabelCommand : ScriptCommand
{
    [Description("标签名称，供“跳转到”命令定位；同一脚本内不要重名。")]
    public string Name { get; set; } = "标签";
}

/// <summary>文本大小写转换：对剪贴板/变量/字面文本转为大写、小写或首字母大写。</summary>
public sealed class CaseCommand : ScriptCommand
{
    [Description("转换模式：Upper 全部大写、Lower 全部小写、Title 每个单词首字母大写。")]
    public TextCaseMode Mode { get; set; } = TextCaseMode.Upper;

    [Description("文本来源：Clipboard 读取当前剪贴板（配合“组合键 Ctrl+C”取选中文本）；Variable 读取指定变量；Literal 使用下方 Literal 文本。")]
    public CaseSourceKind Source { get; set; } = CaseSourceKind.Clipboard;

    [Description("来源为 Variable 时的变量名。")]
    public string VariableName { get; set; } = "text";

    [Description("来源为 Literal 时的文本内容，支持 {{变量}} 展开。")]
    public string Literal { get; set; } = "";

    [Description("Source=Clipboard 且此项为 True 时，转换后自动按 Ctrl+V 粘贴回目标程序（会覆盖选中文本）。")]
    public bool PasteBack { get; set; }

    [Description("是否保留剪贴板原文：False 时把转换结果写回剪贴板。Source=Clipboard 时通常设为 False。")]
    public bool KeepClipboard { get; set; }

    [Description("转换结果存入的变量名；之后可用 {{变量名}} 引用。留空则不保存。")]
    public string OutputVar { get; set; } = "result";
}

/// <summary>从分隔文本构建列表/数组变量（JSON 存储）。</summary>
public sealed class BuildListCommand : ScriptCommand
{
    [Description("目标变量名，数据以 JSON 形式存储。可用 {{变量名[索引]}} 提取元素。")]
    public string Name { get; set; } = "list";

    [Description("数据源文本，支持 {{变量}} 展开；留空时使用下方的 Lines 列表。")]
    public string Source { get; set; } = "";

    [Description("逐行文本数据源（每行一个元素），当 Source 为空时使用。可在属性面板中直接编辑。")]
    public string[] Lines { get; set; } = Array.Empty<string>();

    [Description("分隔符，如逗号、制表符（填 \\t 表示 Tab）、竖线；留空表示按行拆分。")]
    public string Separator { get; set; } = "";

    [Description("是否去除每个元素首尾空白，默认 True。")]
    public bool TrimItems { get; set; } = true;

    [Description("是否跳过空元素，默认 True。")]
    public bool SkipEmpty { get; set; } = true;

    [Description("元素类型：String 保持文本；Number 转为数字（供表达式计算）。")]
    public DataElementType ElementType { get; set; } = DataElementType.String;
}

/// <summary>读取 UTF-8 文本文件，按行保存为列表变量。</summary>
public sealed class ReadTextCommand : ScriptCommand
{
    [Description("要读取的文本文件完整路径，支持 {{变量}} 展开，如 C:\\data\\names.txt。")]
    public string FilePath { get; set; } = "";

    [Description("结果变量名，保存为 JSON 列表，可用 {{变量名[行号-1]}} 取某一行。")]
    public string OutputVar { get; set; } = "lines";

    [Description("最多读取的行数；0 表示读取全部。")]
    public int MaxLines { get; set; }

    [Description("是否跳过空行，默认 True。")]
    public bool SkipEmptyLines { get; set; } = true;

    [Description("是否去除每行首尾空白，默认 True。")]
    public bool TrimLines { get; set; } = true;

    [Description("读取失败时是否仅记录日志而不中断脚本，默认 True。")]
    public bool ContinueOnError { get; set; } = true;
}

/// <summary>读取 CSV 文件，转换为二维数组或字典列表变量。</summary>
public sealed class ReadCsvCommand : ScriptCommand
{
    [Description("CSV 文件完整路径，支持 {{变量}} 展开。")]
    public string FilePath { get; set; } = "";

    [Description("结果变量名，保存为 JSON 数据。")]
    public string OutputVar { get; set; } = "rows";

    [Description("字段分隔符，默认逗号；可填 \\t 表示 Tab。")]
    public string Delimiter { get; set; } = ",";

    [Description("输出结构：Array2D 二维数组（{{rows[行][列]}}）；ListOfDict 以首行为表头的字典列表（{{rows[0].列名}}）。")]
    public CsvOutputKind OutputKind { get; set; } = CsvOutputKind.Array2D;

    [Description("首行是否为表头（仅 ListOfDict 使用），默认 True。")]
    public bool HasHeader { get; set; } = true;

    [Description("最多读取的数据行数（不含表头）；0 表示全部。")]
    public int MaxRows { get; set; }

    [Description("是否跳过空行，默认 True。")]
    public bool SkipEmptyRows { get; set; } = true;

    [Description("读取失败时是否仅记录日志而不中断脚本，默认 True。")]
    public bool ContinueOnError { get; set; } = true;
}

/// <summary>从列表/数组/字典变量中提取元素或字段到普通变量。</summary>
public sealed class GetItemCommand : ScriptCommand
{
    [Description("来源变量名，如 list、rows、dict。")]
    public string SourceVar { get; set; } = "list";

    [Description("提取路径，支持索引与键：0 / 1,2 / name / rows[0].name；也支持 {{变量}} 展开（循环里用 [{{i}}] 动态取元素）。留空取整条数据。")]
    public string Path { get; set; } = "0";

    [Description("结果变量名，提取到的值以文本形式存入，可用 {{变量名}} 引用。")]
    public string OutputVar { get; set; } = "item";

    [Description("找不到路径时存入结果变量的默认值。")]
    public string DefaultValue { get; set; } = "";

    [Description("是否将结果按数字规范化（如 1.0 → 1），默认 True。")]
    public bool NormalizeNumber { get; set; } = true;
}

/// <summary>取列表/数组/字典的元素个数，存入变量，供循环次数表达式使用。</summary>
public sealed class CountCommand : ScriptCommand
{
    [Description("来源变量名（其中的值是 JSON 列表/数组/字典），如 list、rows、dict。")]
    public string SourceVar { get; set; } = "list";

    [Description("可选路径：取嵌套数据的个数，如 rows[0].items。留空取根数据的个数；数组取长度、字典取键数、标量取 1。支持 {{变量}} 展开。")]
    public string Path { get; set; } = "";

    [Description("结果变量名，元素个数以数字文本存入，可用 {{变量名}} 引用或作为循环次数表达式 {{n}}。")]
    public string OutputVar { get; set; } = "n";

    [Description("数据无效或路径不存在时存入结果变量的默认值，默认 0。")]
    public string DefaultValue { get; set; } = "0";
}

/// <summary>窗口基础操作：激活、关闭、最小化、最大化、还原、移动、调整大小、隐藏、显示。</summary>
public sealed class WindowCommand : ScriptCommand
{
    [Description("窗口操作：Activate 激活、Close 关闭、Minimize 最小化、Maximize 最大化、Restore 还原、Move 移动、Resize 调整大小、MoveResize 同时移动并调整、Hide 隐藏、Show 显示。")]
    public WindowAction Action { get; set; } = WindowAction.Activate;

    [Description("目标定位方式：Foreground 当前前台窗口；Handle 窗口句柄；TitleContains 标题包含；ProcessContains 进程名包含。")]
    public WindowTargetKind TargetKind { get; set; } = WindowTargetKind.Foreground;

    [Description("句柄值（十进制或 0x 十六进制），支持 {{变量}} 展开。TargetKind=Handle 时使用。")]
    public string Handle { get; set; } = "";

    [Description("标题/进程名关键词，支持 {{变量}} 展开。TargetKind=TitleContains/ProcessContains 时使用。")]
    public string Keyword { get; set; } = "";

    [Description("移动/调整大小时的窗口左上角 X（屏幕像素）。")]
    public int X { get; set; }

    [Description("移动/调整大小时的窗口左上角 Y（屏幕像素）。")]
    public int Y { get; set; }

    [Description("调整大小时的窗口宽度（像素）。")]
    public int Width { get; set; } = 800;

    [Description("调整大小时的窗口高度（像素）。")]
    public int Height { get; set; } = 600;

    [Description("找不到窗口时是否仅记录日志而不中断脚本，默认 True。")]
    public bool ContinueOnError { get; set; } = true;
}

/// <summary>生成八进制/十进制/十六进制序列数值，存入列表变量，可用 {{名[索引]}} 提取。</summary>
public sealed class SequenceCommand : ScriptCommand
{
    [Description("进制：Decimal 十进制、Octal 八进制、Hexadecimal 十六进制。")]
    public SequenceBase Base { get; set; } = SequenceBase.Decimal;

    [Description("起始数值（十进制整数，支持 {{变量}} 与表达式，如 1 或 {{start}}）。")]
    public string Start { get; set; } = "1";

    [Description("步长/间隔（十进制整数，可为负数，支持 {{变量}} 与表达式）。")]
    public string Step { get; set; } = "1";

    [Description("结束方式：ByCount 按生成数量、ByEnd 按结束值。")]
    public SequenceEndMode EndMode { get; set; } = SequenceEndMode.ByCount;

    [Description("EndMode=ByCount 时的生成数量（含起始值）。若填写了 CountExpression，则优先使用表达式结果。")]
    public int Count { get; set; } = 10;

    [Description("生成数量表达式（仅 ByCount 有效）：支持 {{变量}} 与四则运算，如 {{n}} 或 {{n}} * 2。留空则用 Count 数值；计算失败会写入状态栏并回退到 Count。旧脚本未填该属性，行为不变。")]
    public string CountExpression { get; set; } = "";

    [Description("EndMode=ByEnd 时的结束值（十进制整数，支持 {{变量}} 与表达式）；生成到不超过该值为止。")]
    public string EndValue { get; set; } = "100";

    [Description("每个数值前面添加的前缀字符，如 'NO-' 或 '0x'（十六进制也可自动加 0x）。")]
    public string Prefix { get; set; } = "";

    [Description("每个数值后面添加的后缀字符，如 '号'。")]
    public string Suffix { get; set; } = "";

    [Description("十六进制是否使用大写 A-F，默认 True。")]
    public bool UppercaseHex { get; set; } = true;

    [Description("结果列表变量名，生成后可用 {{变量名[0]}} 提取。")]
    public string OutputVar { get; set; } = "seq";
}

/// <summary>读取屏幕指定坐标（或当前光标处）的颜色，按指定格式存入变量。</summary>
public sealed class GetColorCommand : ScriptCommand
{
    [Description("为 True 时读取当前鼠标光标处的颜色，忽略 X/Y；为 False 时读取 X/Y 指定坐标。")]
    public bool UseCursor { get; set; } = true;

    [Description("取色点的屏幕 X 坐标（物理像素），支持 {{变量}} 与表达式；UseCursor=False 时生效。")]
    public string X { get; set; } = "0";

    [Description("取色点的屏幕 Y 坐标（物理像素），支持 {{变量}} 与表达式；UseCursor=False 时生效。")]
    public string Y { get; set; } = "0";

    [Description("输出格式：Hex=#RRGGBB；Rgb=R,G,B；DecimalRgb=十进制 RRGGBB；Bgr=0xBBGGRR 兼容 COLORREF。")]
    public ColorValueFormat Format { get; set; } = ColorValueFormat.Hex;

    [Description("保存颜色值的变量名，之后可用 {{变量名}} 引用，或用变量相等条件判断颜色。")]
    public string OutputVar { get; set; } = "color";
}

/// <summary>生成随机密码列表：结果以 JSON 列表存入变量，可用 {{变量名[索引]}} 逐项引用。</summary>
public sealed class PasswordCommand : ScriptCommand
{
    [Description("要包含的字符类型：Digits 数字、Upper 大写字母、Lower 小写字母、Special 特殊字符、Custom 自定义字符。属性面板中可勾选多项。")]
    public PasswordCharKind CharKinds { get; set; } = PasswordCharKind.Digits | PasswordCharKind.Upper | PasswordCharKind.Lower;

    [Description("CharKinds 勾选 Custom 时使用的自定义字符，例如：甲乙丙¥€。首尾空格会保留，重复字符自动去重。")]
    public string CustomChars { get; set; } = "";

    [Description("每个密码的长度，范围 4-128，超出范围自动收敛。")]
    public int Length { get; set; } = 16;

    [Description("一次生成的密码个数，范围 1-1000，超出范围自动收敛。")]
    public int Count { get; set; } = 1;

    [Description("是否从所有字符池中排除易混淆字符 0 O 1 l I 和竖线。")]
    public bool ExcludeAmbiguous { get; set; }

    [Description("是否让每个密码都至少包含一种选中的字符类型各 1 个；类型数量超过长度时会自动加长密码。")]
    public bool EnsureEachType { get; set; } = true;

    [Description("指定每个密码中恰好包含的目标字符个数；0 表示不指定。目标由 CountTarget 决定，超出长度会自动收敛。")]
    public int SpecialCount { get; set; }

    [Description("SpecialCount 作用的字符池：Special=内置特殊字符、Custom=自定义字符、Mixed=特殊+自定义混合。默认 Special。")]
    public PasswordCountTarget CountTarget { get; set; } = PasswordCountTarget.Special;

    [Description("结果列表变量名，生成后可用 {{变量名[0]}} 取第 1 个密码、{{变量名[1]}} 取第 2 个，以此类推。")]
    public string OutputVar { get; set; } = "passwords";
}

/// <summary>输出“常用文本片段”库中保存的文本内容到当前窗口。</summary>
public sealed class TextSnippetCommand : ScriptCommand
{
    [Description("片段唯一 ID，由属性面板的“选择片段”自动填入；优先按 ID 查找，留空时按名称查找。")]
    public string SnippetId { get; set; } = "";

    [Description("片段名称快照，便于在树中识别；ID 找不到时按名称回退查找。")]
    public string SnippetName { get; set; } = "常用文本";

    [Description("片段分类快照，仅用于显示与记录。")]
    public string Category { get; set; } = "常用";

    [Description("片段内容快照：片段被删除或设置文件不可用时仍按此内容输出。")]
    public string FallbackText { get; set; } = "";

    [Description("输出方式：Unicode 兼容性最好；ScanCode 适合部分只认扫描码的输入框；Clipboard 先复制到剪贴板再粘贴。")]
    public TextMethod Method { get; set; } = TextMethod.Unicode;

    [Description("是否展开片段内容中的 {{变量}} 并清理变量值尾部空白，默认 True。")]
    public bool TrimVariables { get; set; } = true;
}

/// <summary>运行时弹窗提示用户输入内容，把输入以文本存入变量，供后续命令（如循环次数表达式）使用。</summary>
public sealed class InputCommand : ScriptCommand
{
    [Description("弹窗标题。")]
    public string Title { get; set; } = "脚本输入";

    [Description("提示文本，支持 {{变量}} 展开；支持多行换行（点属性右侧 … 按钮打开多行编辑器，或在 JSON 里用 \\n 换行）。")]
    [Editor("QMScript.App.MultilineTextEditor, 键鼠精灵", "System.Drawing.Design.UITypeEditor, System.Windows.Forms")]
    public string Prompt { get; set; } = "请输入：";

    [Description("输入框中的默认值，支持 {{变量}} 展开；用户直接回车即采用默认值。")]
    public string DefaultValue { get; set; } = "";

    [Description("结果变量名，输入内容以文本存入，可用 {{变量名}} 引用或作为循环次数表达式 {{变量名}}。")]
    public string OutputVar { get; set; } = "input";

    [Description("是否去除输入内容首尾空白，默认 True。")]
    public bool TrimValue { get; set; } = true;

    [Description("用户取消弹窗时：UseDefault=写入默认值继续运行；StopScript=停止整个脚本。默认 UseDefault。")]
    public InputCancelBehavior OnCancel { get; set; } = InputCancelBehavior.UseDefault;
}

/// <summary>输入命令在用户取消时的行为。</summary>
public enum InputCancelBehavior
{
    UseDefault,
    StopScript
}

public sealed class StopCommand : ScriptCommand { }
