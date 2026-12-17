using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace QMScript.App;

/// <summary>脚本运行时输入弹窗。返回 null 表示用户取消。</summary>
public partial class ScriptInputWindow : Window
{
    // 用于把“弹出前的前台窗口”在关闭后还回去：脚本输入可能打断用户在其它程序里的操作，
    // 若关闭后焦点停留在已销毁的弹窗或主窗口，脚本后续的键盘/鼠标动作会打到错误的位置。
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const byte VK_MENU = 0x12;      // ALT，用于绕过 Windows 前台锁定限制
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int SW_RESTORE = 9;

    private readonly IntPtr _previousForeground;
    private readonly IInputElement? _previousFocus;
    private bool _initialFocusDone;
    private bool _closedHandled;

    public string? ResultValue { get; private set; }

    public ScriptInputWindow(string title, string prompt, string defaultValue)
    {
        // 必须在窗口显示前抓取：ShowDialog 之前的前台窗口就是“原来的焦点”所在。
        _previousForeground = GetForegroundWindow();
        _previousFocus = Keyboard.FocusedElement;

        InitializeComponent();
        Title = string.IsNullOrWhiteSpace(title) ? "脚本输入" : title;
        PromptText.Text = prompt;
        InputBox.Text = defaultValue ?? "";

        // Loaded 时窗口尚未真正激活，Focus() 常常失效；改用 ContentRendered + Activate 后再聚焦。
        ContentRendered += (_, _) => TryFocusInput(selectAll: true);

        // 被其它程序抢走前台再切回来时，重新把光标放回输入框（不重复全选，避免打断用户输入）。
        Activated += (_, _) => TryFocusInput(selectAll: false);

        Closed += (_, _) => RestorePreviousFocus();
    }

    private void TryFocusInput(bool selectAll)
    {
        if (!_initialFocusDone)
        {
            // Activate 可能失败（前台锁定），但 Keyboard.Focus 仍应尽量尝试。
            try { Activate(); } catch { /* 忽略：下面仍尝试聚焦 */ }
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

    private void RestorePreviousFocus()
    {
        if (_closedHandled) return;
        _closedHandled = true;

        // 先还原 WPF 逻辑焦点（同一进程内原来的控件），再把操作系统前台窗口还回去。
        try
        {
            if (_previousFocus is not null)
                Keyboard.Focus(_previousFocus);
        }
        catch { /* 原焦点控件可能已销毁 */ }

        if (_previousForeground == IntPtr.Zero) return;
        try
        {
            ForceSetForeground(_previousForeground);
        }
        catch { /* 还原失败不影响脚本继续执行 */ }

        // WPF 在模态窗口关闭时可能自行把焦点还给 Owner，覆盖上面的还原。
        // 用 Input 优先级排队兜底：它高于普通延续任务，会在脚本后续按键发出前执行。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try { ForceSetForeground(_previousForeground); } catch { }
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private static void ForceSetForeground(IntPtr hWnd)
    {
        if (IsIconic(hWnd))
            ShowWindow(hWnd, SW_RESTORE);

        if (SetForegroundWindow(hWnd)) return;

        // Windows 只允许前台进程设置前台窗口；短暂附加线程输入模拟 ALT 按键可合法绕过该限制。
        uint targetThread = GetWindowThreadProcessId(hWnd, IntPtr.Zero);
        uint currentThread = GetCurrentThreadId();
        bool attached = targetThread != 0 && targetThread != currentThread && AttachThreadInput(currentThread, targetThread, true);
        try
        {
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, targetThread, false);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ResultValue = InputBox.Text;
        DialogResult = true;
        Close();
    }
}
