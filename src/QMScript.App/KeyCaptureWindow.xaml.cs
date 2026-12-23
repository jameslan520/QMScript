using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace QMScript.App;

public enum KeyCaptureMode { Single, Combo }

public partial class KeyCaptureWindow : Window
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

    private readonly KeyCaptureMode _mode;
    private readonly List<string> _modifiers = new();
    private bool _initialFocusDone;

    public string? CapturedCombo { get; private set; }
    public string[]? CapturedKeys { get; private set; }

    public KeyCaptureWindow(KeyCaptureMode mode, string hint)
    {
        InitializeComponent();
        _mode = mode;
        HintText.Text = hint;

        // Loaded 时窗口尚未真正激活，Focus() 常失效；与 ScriptInputWindow 一致改用 ContentRendered + Activate。
        ContentRendered += (_, _) => TryFocus();
        Activated += (_, _) => TryFocus();

        // 直接处理窗口消息：WPF 在按住 Alt 时把 KeyEventArgs.Key 统一置为 Key.System，
        // 且 WPF 的 KeyEventArgs 没有 RealKey；从 WM_SYSKEYDOWN 的 wParam 取原始 VK 才能可靠识别 Alt 组合。
        SourceInitialized += (_, _) =>
            (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(WndProc);
    }

    private void TryFocus()
    {
        if (!_initialFocusDone)
        {
            try { Activate(); } catch { /* 聚焦失败不影响按键捕获 */ }
            _initialFocusDone = true;
        }
        try { Focus(); } catch { /* 同上 */ }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_KEYDOWN && msg != WM_SYSKEYDOWN) return IntPtr.Zero;
        handled = true;   // 吞掉按键，避免 Enter/Space 落到“取消”按钮上误关窗口

        int vk = wParam.ToInt32() & 0xFF;

        // 单独按 Esc 取消（UI 上明确提示了“Esc 取消”）
        if (vk == 0x1B && !HasAnyModifier())
        {
            DialogResult = false;
            Close();
            return IntPtr.Zero;
        }

        RebuildModifiers();

        // 修饰键本身：只更新显示，等待后续主键
        if (vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C)
        {
            UpdateDisplay();
            return IntPtr.Zero;
        }

        string? name = Map(KeyInterop.KeyFromVirtualKey(vk));
        if (name == null || name is "Ctrl" or "Alt" or "Shift" or "Win")
        {
            UpdateDisplay();
            return IntPtr.Zero;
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
        return IntPtr.Zero;
    }

    private static bool Down(int vk) => GetAsyncKeyState(vk) < 0;

    private static bool HasAnyModifier() =>
        Down(0x11) || Down(0x12) || Down(0x10) || Down(0x5B) || Down(0x5C);

    private void RebuildModifiers()
    {
        _modifiers.Clear();
        if (Down(0x11)) _modifiers.Add("Ctrl");   // VK_CONTROL
        if (Down(0x12)) _modifiers.Add("Alt");    // VK_MENU
        if (Down(0x10)) _modifiers.Add("Shift");  // VK_SHIFT
        if (Down(0x5B) || Down(0x5C)) _modifiers.Add("Win");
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
        Key.PrintScreen => "PrintScreen",
        Key.Pause => "Pause",
        Key.Apps => "Apps",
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
        Key.NumPad0 => "0", Key.NumPad1 => "1", Key.NumPad2 => "2", Key.NumPad3 => "3", Key.NumPad4 => "4",
        Key.NumPad5 => "5", Key.NumPad6 => "6", Key.NumPad7 => "7", Key.NumPad8 => "8", Key.NumPad9 => "9",
        Key.OemMinus => "-", Key.OemPlus => "=", Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]", Key.Oem5 => "\\", Key.OemSemicolon => ";",
        Key.OemQuotes => "'", Key.OemComma => ",", Key.OemPeriod => ".",
        Key.OemQuestion => "/", Key.Oem3 => "`",
        _ => null
    };
}
