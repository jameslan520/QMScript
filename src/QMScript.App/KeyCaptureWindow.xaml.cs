using System.Windows;
using System.Windows.Input;

namespace QMScript.App;

public enum KeyCaptureMode { Single, Combo }

public partial class KeyCaptureWindow : Window
{
    private readonly KeyCaptureMode _mode;
    private readonly List<string> _modifiers = new();

    public string? CapturedCombo { get; private set; }
    public string[]? CapturedKeys { get; private set; }

    public KeyCaptureWindow(KeyCaptureMode mode, string hint)
    {
        InitializeComponent();
        _mode = mode;
        HintText.Text = hint;
        Loaded += (_, _) => Focus();
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        string? name = Map(e.Key);
        if (name == null) return;
        e.Handled = true;

        if (name is "Ctrl" or "Alt" or "Shift" or "Win")
        {
            if (_mode == KeyCaptureMode.Combo && !_modifiers.Contains(name)) _modifiers.Add(name);
            UpdateDisplay();
            return;
        }

        if (_mode == KeyCaptureMode.Combo)
        {
            CapturedKeys = _modifiers.Append(name).ToArray();
            CapturedCombo = string.Join("+", CapturedKeys);
        }
        else
        {
            CapturedKeys = new[] { name };
            CapturedCombo = name;
        }
        DialogResult = true;
        Close();
    }

    private void UpdateDisplay()
    {
        ValueText.Text = _modifiers.Count == 0 ? "等待输入…" : string.Join("+", _modifiers) + "+…";
    }

    private static string? Map(Key key) => key switch
    {
        Key.Enter or Key.Return => "Enter",
        Key.Tab => "Tab",
        Key.Escape => "Esc",
        Key.Space => "Space",
        Key.Back => "Backspace",
        Key.Delete => "Delete",
        Key.Insert => "Insert",
        Key.Home => "Home",
        Key.End => "End",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Up => "Up",
        Key.Down => "Down",
        Key.Left => "Left",
        Key.Right => "Right",
        Key.LeftCtrl or Key.RightCtrl => "Ctrl",
        Key.LeftAlt or Key.RightAlt => "Alt",
        Key.LeftShift or Key.RightShift => "Shift",
        Key.LWin or Key.RWin => "Win",
        Key.F1 => "F1", Key.F2 => "F2", Key.F3 => "F3", Key.F4 => "F4",
        Key.F5 => "F5", Key.F6 => "F6", Key.F7 => "F7", Key.F8 => "F8",
        Key.F9 => "F9", Key.F10 => "F10", Key.F11 => "F11", Key.F12 => "F12",
        Key.A => "A", Key.B => "B", Key.C => "C", Key.D => "D", Key.E => "E",
        Key.F => "F", Key.G => "G", Key.H => "H", Key.I => "I", Key.J => "J",
        Key.K => "K", Key.L => "L", Key.M => "M", Key.N => "N", Key.O => "O",
        Key.P => "P", Key.Q => "Q", Key.R => "R", Key.S => "S", Key.T => "T",
        Key.U => "U", Key.V => "V", Key.W => "W", Key.X => "X", Key.Y => "Y", Key.Z => "Z",
        Key.D0 => "0", Key.D1 => "1", Key.D2 => "2", Key.D3 => "3", Key.D4 => "4",
        Key.D5 => "5", Key.D6 => "6", Key.D7 => "7", Key.D8 => "8", Key.D9 => "9",
        Key.OemMinus => "-", Key.OemPlus => "=", Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]", Key.Oem5 => "\\", Key.OemSemicolon => ";",
        Key.OemQuotes => "'", Key.OemComma => ",", Key.OemPeriod => ".",
        Key.OemQuestion => "/", Key.Oem3 => "`",
        _ => null
    };
}
