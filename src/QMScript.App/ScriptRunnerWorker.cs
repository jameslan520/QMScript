using System.IO;
using System.Text;
using System.Text.Json;
using QMScript.Core;
using QMScript.Native;

namespace QMScript.App;

/// <summary>
/// 脚本执行子进程（--script-runner）入口。
/// 只做一件事：从 stdin 读一个 ScriptRunnerRequest，用纯原生依赖构造 ScriptEngine，
/// 依次运行所有脚本文档，并把日志/进度/结果以 JSON 行写到 stdout。
/// 不创建任何 WPF 窗口，因此子进程不承载 UI 图形栈。
/// </summary>
public static class ScriptRunnerWorker
{
    public static void RunWorker()
    {
        // WinExe 子进程 stdin/stdout 默认按系统 ANSI 编码，必须走原始字节流 + UTF-8
        using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
        {
            AutoFlush = true,
            NewLine = "\n"
        };

        ScriptRunnerRequest? request;
        try
        {
            // 请求为单行 JSON；stdin 保持打开，后续输入响应也走这里按行读取。
            string input = reader.ReadLine() ?? "";
            request = ScriptRunnerProtocol.DeserializeRequest(input);
        }
        catch (Exception ex)
        {
            Emit(writer,new RunnerEvent { Kind = RunnerEventKind.Log, Message = "执行进程读取请求失败：" + ex.Message });
            return;
        }

        if (request == null)
        {
            Emit(writer,new RunnerEvent { Kind = RunnerEventKind.Log, Message = "执行进程收到空请求。" });
            return;
        }

        try
        {
            var injector = new WorkerInputInjector();
            var probe = new WorkerEnvironmentProbe();
            var logger = new WorkerLogger(writer);
            var progress = new WorkerProgress(writer);
            var snippets = new WorkerSnippetProvider(request.Snippets);
            var userInput = new WorkerUserInput(reader, writer);

            foreach (var docJson in request.Documents)
            {
                var document = ScriptSerializer.FromJson(docJson);
                if (document == null)
                {
                    Emit(writer,new RunnerEvent { Kind = RunnerEventKind.Log, Message = "跳过无法解析的脚本文档。" });
                    continue;
                }

                var engine = new ScriptEngine(
                    injector, probe, logger, progress,
                    focusLocator: new FocusLocator(),
                    windowManager: new WindowManager(),
                    colorProbe: new ScreenColorProbe(),
                    gridCellLocator: new GridCellLocator(),
                    textSnippetProvider: snippets,
                    userInput: userInput);

                var result = engine.RunAsync(document, CancellationToken.None).GetAwaiter().GetResult();

                Emit(writer,new RunnerEvent
                {
                    Kind = RunnerEventKind.Result,
                    ScriptName = document.Name,
                    Success = result.Success,
                    Message = result.Message,
                    Executed = result.Executed,
                    ElapsedMs = result.ElapsedMs
                });
            }
        }
        catch (Exception ex)
        {
            Emit(writer,new RunnerEvent { Kind = RunnerEventKind.Log, Message = "执行进程异常：" + ex.Message });
        }
    }

    private static void Emit(TextWriter writer, RunnerEvent ev)
    {
        // 默认编码器把非 ASCII 转成 \uXXXX，保证 stdout 为纯 ASCII，规避编码问题
        writer.WriteLine(ScriptRunnerProtocol.SerializeEvent(ev));
    }
}

/// <summary>子进程用的注入器：按键/鼠标走原生 SendInput；剪贴板方式走原生 Win32 剪贴板。</summary>
internal sealed class WorkerInputInjector : IInputInjector
{
    private readonly InputInjector _inner = new();

    public void KeyDown(string key) => _inner.KeyDown(key);
    public void KeyUp(string key) => _inner.KeyUp(key);
    public void Press(string key) => _inner.Press(key);
    public void Hotkey(string[] keys) => _inner.Hotkey(keys);
    public void Mouse(MouseCommand command) => _inner.Mouse(command);
    public void MouseButtonDown(string button) => _inner.MouseButtonDown(button);
    public void MouseButtonUp(string button) => _inner.MouseButtonUp(button);

    public void TypeText(string text, TextMethod method)
    {
        if (method != TextMethod.Clipboard)
        {
            _inner.TypeText(text, method);
            return;
        }
        string safe = text ?? "";
        if (Win32.SetClipboardText(safe))
            _inner.Hotkey(new[] { "Ctrl", "V" });
        else
            _inner.TypeText(safe, TextMethod.Unicode); // 剪贴板不可用时降级为 Unicode
    }
}

/// <summary>子进程用的环境探测：前台窗口走 Win32，剪贴板走原生 API。</summary>
internal sealed class WorkerEnvironmentProbe : IEnvironmentProbe
{
    public string GetForegroundTitle()
    {
        var h = Win32.GetForegroundWindow();
        return h == IntPtr.Zero ? "" : Win32.GetWindowTitle(h);
    }

    public string GetForegroundProcess()
    {
        var h = Win32.GetForegroundWindow();
        return h == IntPtr.Zero ? "" : Win32.GetProcessName(h);
    }

    public string GetClipboardText() => Win32.GetClipboardText();

    public void SetClipboardText(string text) => Win32.SetClipboardText(text);
}

internal sealed class WorkerLogger : IRunLogger
{
    private readonly TextWriter _writer;
    public WorkerLogger(TextWriter writer) => _writer = writer;
    public void Log(string message)
    {
        try
        {
            _writer.WriteLine(ScriptRunnerProtocol.SerializeEvent(new RunnerEvent
            {
                Kind = RunnerEventKind.Log,
                Message = $"[{DateTime.Now:HH:mm:ss}] {message}"
            }));
        }
        catch { }
    }
}

internal sealed class WorkerProgress : IRunProgress
{
    private readonly TextWriter _writer;
    public WorkerProgress(TextWriter writer) => _writer = writer;
    public void Report(string scriptName, int executed, int round, int totalRounds)
    {
        try
        {
            _writer.WriteLine(ScriptRunnerProtocol.SerializeEvent(new RunnerEvent
            {
                Kind = RunnerEventKind.Progress,
                ScriptName = scriptName,
                Executed = executed,
                Round = round,
                TotalRounds = totalRounds
            }));
        }
        catch { }
    }
}

internal sealed class WorkerSnippetProvider : ITextSnippetProvider
{
    private readonly List<SnippetItem> _items;
    public WorkerSnippetProvider(List<SnippetItem> items) => _items = items ?? new();

    public string? Resolve(string id, string name)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var byId = _items.FirstOrDefault(s =>
                string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId.Content ?? "";
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            var byName = _items.FirstOrDefault(s =>
                string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName.Content ?? "";
        }
        return null;
    }
}

/// <summary>
/// 子进程侧的输入实现：向 stdout 发 InputRequest 事件请求主进程弹窗，
/// 然后阻塞读取 stdin 上的 InputResponse（单行 JSON）。
/// </summary>
internal sealed class WorkerUserInput : IUserInput
{
    private readonly TextReader _reader;
    private readonly TextWriter _writer;

    public WorkerUserInput(TextReader reader, TextWriter writer)
    {
        _reader = reader;
        _writer = writer;
    }

    public string? Prompt(string title, string message, string defaultValue)
    {
        try
        {
            _writer.WriteLine(ScriptRunnerProtocol.SerializeEvent(new RunnerEvent
            {
                Kind = RunnerEventKind.InputRequest,
                InputTitle = title ?? "",
                InputPrompt = message ?? "",
                InputDefault = defaultValue ?? ""
            }));

            string? line = _reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line)) return null;
            var response = ScriptRunnerProtocol.DeserializeInputResponse(line);
            if (response == null || response.Canceled) return null;
            return response.Value ?? "";
        }
        catch
        {
            return null;
        }
    }
}
