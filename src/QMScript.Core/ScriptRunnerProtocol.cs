using System.Text.Json;
using System.Text.Json.Serialization;

namespace QMScript.Core;

/// <summary>
/// 主进程与脚本执行子进程（--script-runner）之间的通信协议。
/// 请求：主进程把要运行的脚本文档与所需上下文序列化后写入子进程 stdin。
/// 事件：子进程把日志/进度/结果以 JSON 行的形式写到 stdout。
/// </summary>

public sealed class ScriptRunnerRequest
{
    /// <summary>要依次运行的脚本文档（已序列化，避免 Core 依赖 UI 层类型）。</summary>
    public List<string> Documents { get; set; } = new();

    /// <summary>文本片段库（id / name / content），供“常用文本片段”命令解析。</summary>
    public List<SnippetItem> Snippets { get; set; } = new();

    /// <summary>运行前需要置于前台的目标窗口标题（仅用于日志，实际前台由主进程保证）。</summary>
    public string TargetTitle { get; set; } = "";
}

public sealed class SnippetItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Content { get; set; } = "";
}

public sealed class RunnerEvent
{
    public RunnerEventKind Kind { get; set; }
    public string Message { get; set; } = "";

    // progress / result 用
    public string ScriptName { get; set; } = "";
    public int Executed { get; set; }
    public int Round { get; set; }
    public int TotalRounds { get; set; }

    // result 用
    public bool Success { get; set; }
    public long ElapsedMs { get; set; }

    // inputRequest 用：子进程请求主进程弹窗收集输入
    public string InputTitle { get; set; } = "";
    public string InputPrompt { get; set; } = "";
    public string InputDefault { get; set; } = "";
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RunnerEventKind
{
    Log,
    Progress,
    Result,
    InputRequest
}

/// <summary>主进程 → 子进程的输入响应，写入子进程 stdin（单行 JSON）。</summary>
public sealed class InputResponse
{
    public bool Canceled { get; set; }
    public string Value { get; set; } = "";
}

public static class ScriptRunnerProtocol
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string SerializeRequest(ScriptRunnerRequest request) =>
        JsonSerializer.Serialize(request, Options);

    public static ScriptRunnerRequest? DeserializeRequest(string json)
    {
        try { return JsonSerializer.Deserialize<ScriptRunnerRequest>(json, Options); }
        catch { return null; }
    }

    public static string SerializeEvent(RunnerEvent ev) => JsonSerializer.Serialize(ev, Options);

    public static RunnerEvent? DeserializeEvent(string json)
    {
        try { return JsonSerializer.Deserialize<RunnerEvent>(json, Options); }
        catch { return null; }
    }

    public static string SerializeInputResponse(InputResponse response) =>
        JsonSerializer.Serialize(response, Options);

    public static InputResponse? DeserializeInputResponse(string json)
    {
        try { return JsonSerializer.Deserialize<InputResponse>(json, Options); }
        catch { return null; }
    }
}
