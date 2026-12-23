using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using QMScript.Native;

namespace QMScript.App;

/// <summary>脚本运行时输入弹窗。返回 null 表示用户取消。</summary>
public partial class ScriptInputWindow : Window
{
    private bool _initialFocusDone;
    private DispatcherTimer? _guardTimer;

    public string? ResultValue { get; private set; }

    public ScriptInputWindow(string title, string prompt, string defaultValue)
    {
        InitializeComponent();
        Title = string.IsNullOrWhiteSpace(title) ? "脚本输入" : title;
        PromptText.Text = prompt;
        InputBox.Text = defaultValue ?? "";

        // Loaded 时窗口尚未真正激活，Focus() 常常失效；改用 ContentRendered + 强前台后再聚焦。
        ContentRendered += (_, _) =>
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero) WinFocus.ForceForeground(hwnd);
            }
            catch { /* 强前台失败仍继续尝试聚焦输入框 */ }
            TryFocusInput(selectAll: true);
        };

        // 被其它程序抢走前台再切回来时，重新把光标放回输入框（不重复全选，避免打断用户输入）。
        Activated += (_, _) => TryFocusInput(selectAll: false);

        // 运行时目标程序可能自行激活抢走焦点；弹窗期间每 100ms 看护一次，
        // 不在前台就拉回来，并确保焦点仍在输入框（对齐 Go 版的焦点兜底协程）。
        Loaded += (_, _) =>
        {
            _guardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _guardTimer.Tick += (_, _) =>
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(this).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    if (WinFocus.GetForegroundWindow() == hwnd) return;
                    WinFocus.ForceForeground(hwnd);
                    TryFocusInput(selectAll: false);
                }
                catch { /* 看护失败不影响弹窗使用 */ }
            };
            _guardTimer.Start();
        };
        Closed += (_, _) =>
        {
            _guardTimer?.Stop();
            _guardTimer = null;
        };

        // 弹窗关闭后的前台/焦点还原交给 ScriptDialogFocus.Show 统一处理：
        // 它知道运行目标与目标线程里的原焦点控件（如 STEP 7 全局变量表的数据视图）。
    }

    private void TryFocusInput(bool selectAll)
    {
        if (!_initialFocusDone)
        {
            _initialFocusDone = true;
            selectAll = true;
        }

        try
        {
            Keyboard.Focus(InputBox);
            if (selectAll)
                InputBox.SelectAll();
        }
        catch { /* 焦点争夺异常不应影响弹窗本身 */ }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ResultValue = InputBox.Text;
        DialogResult = true;
    }
}
