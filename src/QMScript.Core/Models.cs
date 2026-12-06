using System.ComponentModel;
using System.Text.Json.Serialization;

namespace QMScript.Core;

public enum KeyAction { Press, Down, Up }
public enum TextMethod { Unicode, ScanCode, Clipboard }
public enum MouseAction { Move, MoveRelative, LeftClick, RightClick, MiddleClick, DoubleClick, WheelUp, WheelDown }
public enum ConditionKind { Always, WindowTitleContains, ForegroundProcessContains, VariableEquals, VariableGreaterThan, ExpressionTrue, ClipboardContains }
public enum ScriptLanguage { JavaScript, CSharp }

public sealed class ScriptDocument : INotifyPropertyChanged
{
    private string _name = "新脚本";
    private bool _isSelected;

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

    public int RepeatCount { get; set; } = 1;
    public List<ScriptCommand> Commands { get; set; } = new();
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
[JsonDerivedType(typeof(DelayCommand), "delay")]
[JsonDerivedType(typeof(LoopCommand), "loop")]
[JsonDerivedType(typeof(IfCommand), "if")]
[JsonDerivedType(typeof(SetVarCommand), "setvar")]
[JsonDerivedType(typeof(IncVarCommand), "incvar")]
[JsonDerivedType(typeof(DecVarCommand), "decvar")]
[JsonDerivedType(typeof(ConcatCommand), "concat")]
[JsonDerivedType(typeof(ScriptBlockCommand), "scriptblock")]
[JsonDerivedType(typeof(GotoCommand), "goto")]
[JsonDerivedType(typeof(LabelCommand), "label")]
[JsonDerivedType(typeof(StopCommand), "stop")]
public abstract class ScriptCommand
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public string Label { get; set; } = "";
    public string Comment { get; set; } = "";
}

public sealed class KeyCommand : ScriptCommand
{
    [TypeConverter(typeof(KeyNameConverter))]
    public string Key { get; set; } = "Enter";
    public KeyAction Action { get; set; } = KeyAction.Press;
}

public sealed class HotkeyCommand : ScriptCommand
{
    public string[] Keys { get; set; } = { "Ctrl", "A" };
}

public sealed class TextCommand : ScriptCommand
{
    public string Value { get; set; } = "";
    public TextMethod Method { get; set; } = TextMethod.Unicode;
    /// <summary>是否自动去除 {{变量}} 展开后的尾部空白字符（默认开启）。</summary>
    public bool TrimVariables { get; set; } = true;
}

public sealed class MouseCommand : ScriptCommand
{
    public MouseAction Action { get; set; } = MouseAction.LeftClick;
    public int X { get; set; }
    public int Y { get; set; }
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    public int WheelAmount { get; set; } = 1;
}

public sealed class DelayCommand : ScriptCommand
{
    public int Ms { get; set; } = 200;
}

public sealed class LoopCommand : ScriptCommand
{
    public int Count { get; set; } = 1;
    public string IndexVar { get; set; } = "i";
    public int WaitMs { get; set; }
    public List<ScriptCommand> Body { get; set; } = new();
}

public sealed class ConditionSpec
{
    public ConditionKind Kind { get; set; } = ConditionKind.Always;
    public string Value { get; set; } = "";
    public string VarName { get; set; } = "i";
    public string Expected { get; set; } = "";
}

public sealed class IfCommand : ScriptCommand
{
    public ConditionSpec Condition { get; set; } = new();
    public List<ScriptCommand> Then { get; set; } = new();
    public List<ScriptCommand> Else { get; set; } = new();
}

public sealed class SetVarCommand : ScriptCommand
{
    public string Name { get; set; } = "i";
    public string Expression { get; set; } = "{{i}} + 1";
}

/// <summary>变量递增：Name += Step（Step 支持表达式与变量）。</summary>
public sealed class IncVarCommand : ScriptCommand
{
    public string Name { get; set; } = "i";
    public string Step { get; set; } = "1";
}

/// <summary>变量递减：Name -= Step（Step 支持表达式与变量）。</summary>
public sealed class DecVarCommand : ScriptCommand
{
    public string Name { get; set; } = "i";
    public string Step { get; set; } = "1";
}

/// <summary>字符串拼接：把模板中的 {{变量}} 替换为变量值并与字面文本拼接，结果存入变量。</summary>
public sealed class ConcatCommand : ScriptCommand
{
    /// <summary>结果变量名。</summary>
    public string Name { get; set; } = "text";
    /// <summary>拼接模板，字面文本与 {{变量}} 可任意混合。</summary>
    public string Template { get; set; } = "";
    /// <summary>是否自动去除变量值转字符串后的尾部空白字符（默认开启）。</summary>
    public bool TrimValues { get; set; } = true;
}

/// <summary>脚本块：用 JavaScript 或 C# 编写代码，处理复杂运算与字符串。</summary>
public sealed class ScriptBlockCommand : ScriptCommand
{
    public ScriptLanguage Language { get; set; } = ScriptLanguage.JavaScript;
    /// <summary>代码正文，最后一行表达式或 return 的值作为结果。</summary>
    public string Code { get; set; } = "return 1 + 1;";
    /// <summary>注入到脚本中的变量名（逗号分隔），脚本内可直接以同名变量访问（字符串）。</summary>
    public string InputVars { get; set; } = "";
    /// <summary>脚本结果写回的变量名。</summary>
    public string OutputVar { get; set; } = "result";
    /// <summary>执行超时毫秒。</summary>
    public int TimeoutMs { get; set; } = 2000;
}

public sealed class GotoCommand : ScriptCommand
{
    public string TargetLabel { get; set; } = "";
}

public sealed class LabelCommand : ScriptCommand
{
    public string Name { get; set; } = "标签";
}

public sealed class StopCommand : ScriptCommand { }
