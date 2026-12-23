using System.Windows;
using QMScript.Core;
using QMScript.Native;

namespace QMScript.App;

public sealed class AppEnvironmentProbe : IEnvironmentProbe
{
    private readonly ForegroundTracker _tracker;
    private readonly Window _window;

    public AppEnvironmentProbe(ForegroundTracker tracker, Window window)
    {
        _tracker = tracker;
        _window = window;
    }

    public string GetForegroundTitle() => Dispatch(() => _tracker.TargetTitle);

    public string GetForegroundProcess() => Dispatch(() => _tracker.TargetProcess);

    public string GetClipboardText() => Dispatch(() =>
    {
        try { return System.Windows.Clipboard.GetText(); }
        catch { return ""; }
    });

    public void SetClipboardText(string text) => Dispatch(() =>
    {
        try { System.Windows.Clipboard.SetText(text ?? ""); }
        catch { }
    });

    private T Dispatch<T>(Func<T> action)
    {
        if (_window.Dispatcher.CheckAccess()) return action();
        return _window.Dispatcher.Invoke(action);
    }

    private void Dispatch(Action action)
    {
        if (_window.Dispatcher.CheckAccess()) action();
        else _window.Dispatcher.Invoke(action);
    }
}

public sealed class AppInputInjector : IInputInjector
{
    private readonly InputInjector _inner = new();
    private readonly Window _window;

    public AppInputInjector(Window window) => _window = window;

    public void KeyDown(string key) => _inner.KeyDown(key);

    public void KeyUp(string key) => _inner.KeyUp(key);

    public void Press(string key) => _inner.Press(key);

    public void Hotkey(string[] keys) => _inner.Hotkey(keys);

    public void TypeText(string text, TextMethod method)
    {
        if (method != TextMethod.Clipboard)
        {
            _inner.TypeText(text, method);
            return;
        }
        _window.Dispatcher.Invoke(() =>
        {
            try
            {
                System.Windows.Clipboard.SetText(text);
                _inner.Hotkey(new[] { "Ctrl", "V" });
            }
            catch
            {
                _inner.TypeText(text, TextMethod.Unicode);
            }
        });
    }

    public void Mouse(MouseCommand command) => _inner.Mouse(command);

    public void MouseButtonDown(string button) => _inner.MouseButtonDown(button);

    public void MouseButtonUp(string button) => _inner.MouseButtonUp(button);
}

/// <summary>主进程侧的输入实现：在 UI 线程弹出 ScriptInputWindow。</summary>
public sealed class AppUserInput : IUserInput
{
    private readonly Window _window;

    public AppUserInput(Window window) => _window = window;

    public string? Prompt(string title, string message, string defaultValue)
    {
        string? result = null;
        void Show()
        {
            // 不设 Owner：主窗口运行时已隐藏，避免模态框关闭时 WPF 把主窗口重新显示/置前。
            // 关闭后的前台与焦点还原由 ScriptDialogFocus 统一处理。
            result = ScriptDialogFocus.Show(() =>
            {
                var dlg = new ScriptInputWindow(title, message, defaultValue);
                dlg.ShowDialog();
                return dlg.ResultValue;
            });
        }
        if (_window.Dispatcher.CheckAccess()) Show();
        else _window.Dispatcher.Invoke(Show);
        return result;
    }
}

public sealed class TextLogger : IRunLogger
{
    private readonly Action<string> _write;

    public TextLogger(Action<string> write) => _write = write;

    public void Log(string message)
    {
        try { _write($"[{DateTime.Now:HH:mm:ss}] {message}"); }
        catch { }
    }
}
