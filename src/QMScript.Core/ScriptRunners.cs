using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Jint;
using Jint.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace QMScript.Core;

/// <summary>脚本块执行器：注入字符串变量，返回脚本结果字符串。</summary>
public interface IScriptBlockRunner
{
    ScriptLanguage Language { get; }
    string Run(ScriptBlockCommand command, IReadOnlyDictionary<string, string> variables, CancellationToken ct);
}

/// <summary>JavaScript 执行器：Jint 沙箱，默认不暴露 CLR 类型；限制语句数与超时。</summary>
public sealed class JavaScriptScriptRunner : IScriptBlockRunner
{
    public ScriptLanguage Language => ScriptLanguage.JavaScript;

    public string Run(ScriptBlockCommand command, IReadOnlyDictionary<string, string> variables, CancellationToken ct)
    {
        var engine = new Engine(options =>
        {
            options.MaxStatements(200000);
            options.TimeoutInterval(TimeSpan.FromMilliseconds(Math.Max(100, command.TimeoutMs)));
        });
        foreach (var name in ParseNames(command.InputVars))
            engine.SetValue(name, variables.TryGetValue(name, out var value) ? value ?? "" : "");

        ct.ThrowIfCancellationRequested();
        // 用函数包裹，支持 return；无 return 时取最后一个表达式的值
        var js = "function __run(){\n" + command.Code + "\n};\n__run()";
        try
        {
            var result = engine.Evaluate(js);
            ct.ThrowIfCancellationRequested();
            return ValueToString(result);
        }
        catch (StatementsCountOverflowException)
        {
            throw new TimeoutException($"JavaScript 脚本执行超过语句数上限，已终止（可能存在死循环）。");
        }
    }

    private static string ValueToString(Jint.Native.JsValue value)
    {
        if (value.IsNull() || value.IsUndefined()) return "";
        if (value.IsString()) return value.AsString();
        if (value.IsNumber()) return ExpressionEvaluator.Format(value.AsNumber());
        if (value.IsBoolean()) return value.AsBoolean() ? "true" : "false";
        return value.ToString();
    }

    private static IEnumerable<string> ParseNames(string csv) =>
        (csv ?? "").Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0);
}

/// <summary>C# 脚本 worker 协议（主进程与子进程之间用 JSON 通信）。</summary>
public sealed class ScriptWorkerRequest
{
    public string Code { get; set; } = "";
    public Dictionary<string, string> Variables { get; set; } = new();
    public int TimeoutMs { get; set; } = 2000;
}

public sealed class ScriptWorkerResponse
{
    public bool Success { get; set; }
    public string Result { get; set; } = "";
    public string Error { get; set; } = "";
}

/// <summary>
/// C# 脚本执行器：在独立进程里运行，主进程可强制 Kill，防止死循环卡死界面。
/// worker 模式由 App 启动时检测 --script-worker 参数进入。
/// </summary>
public sealed class CSharpScriptRunner : IScriptBlockRunner
{
    private static readonly ConcurrentDictionary<int, Process> ActiveWorkers = new();
    private readonly string? _exePathOverride;

    public CSharpScriptRunner(string? exePathOverride = null) => _exePathOverride = exePathOverride;

    public ScriptLanguage Language => ScriptLanguage.CSharp;

    public string Run(ScriptBlockCommand command, IReadOnlyDictionary<string, string> variables, CancellationToken ct)
    {
        string exePath = _exePathOverride ?? Environment.ProcessPath ?? "";
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            throw new InvalidOperationException("无法确定可执行文件路径，无法启动 C# 脚本进程。");

        var request = new ScriptWorkerRequest
        {
            Code = command.Code ?? "",
            Variables = ParseNames(command.InputVars).ToDictionary(
                n => n, n => variables.TryGetValue(n, out var v) ? v ?? "" : "", StringComparer.OrdinalIgnoreCase),
            TimeoutMs = command.TimeoutMs
        };
        string json = JsonSerializer.Serialize(request);
        int timeout = Math.Max(100, command.TimeoutMs);

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = "--script-worker",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("无法启动 C# 脚本进程。");
            ActiveWorkers[process.Id] = process;
            process.StandardInput.Write(json);
            process.StandardInput.Close();

            // 异步读取输出，避免死循环时 ReadToEnd 阻塞主线程导致超时逻辑无法执行
            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(timeout))
            {
                TryKill(process);
                throw new TimeoutException($"C# 脚本执行超过 {timeout} ms，已强制终止。");
            }
            ct.ThrowIfCancellationRequested();
            string output = outTask.GetAwaiter().GetResult();
            string error = errTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"C# 脚本进程异常退出（代码 {process.ExitCode}）：{error.Trim()}");

            var response = JsonSerializer.Deserialize<ScriptWorkerResponse>(output);
            if (response == null) throw new InvalidOperationException("C# 脚本进程无有效响应。");
            if (!response.Success) throw new InvalidOperationException(response.Error);
            return response.Result;
        }
        finally
        {
            if (!process.HasExited) TryKill(process);
            ActiveWorkers.TryRemove(process.Id, out _);
        }
    }

    /// <summary>彻底退出时终止所有仍在运行的 C# 脚本 worker 进程。</summary>
    public static void KillAllWorkers()
    {
        foreach (var process in ActiveWorkers.Values)
        {
            try { if (!process.HasExited) TryKill(process); } catch { }
        }
        ActiveWorkers.Clear();
    }

    private static void TryKill(Process process)
    {
        try { process.Kill(); } catch { /* 已退出 */ }
    }

    private static IEnumerable<string> ParseNames(string csv) =>
        (csv ?? "").Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0);

    /// <summary>worker 进程入口：从 stdin 读取请求，执行 C# 脚本，stdout 输出 JSON 响应。</summary>
    public static void RunWorker()
    {
        ScriptWorkerResponse response;
        try
        {
            // WinExe 子进程的 Console.In/Out 默认按系统 ANSI 编码，必须走原始字节流 + UTF-8
            string input;
            using (var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                input = reader.ReadToEnd();
            var request = JsonSerializer.Deserialize<ScriptWorkerRequest>(input)
                ?? throw new InvalidOperationException("请求为空。");
            string result = ExecuteCSharp(request.Code, request.Variables);
            response = new ScriptWorkerResponse { Success = true, Result = result };
        }
        catch (Exception ex)
        {
            response = new ScriptWorkerResponse { Success = false, Error = ex.Message };
        }
        // 默认编码器把非 ASCII 转成 \uXXXX，stdout 为纯 ASCII
        string json = JsonSerializer.Serialize(response);
        using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
        {
            writer.Write(json);
            writer.Flush();
        }
    }

    private static string ExecuteCSharp(string code, IReadOnlyDictionary<string, string> variables)
    {
        // 用 Roslyn Compilation 直接编译到内存，避免 CSharpScript 在单文件下
        // 依赖 typeof(object).Assembly.Location 导致的“无位置程序集”错误。
        var sb = new StringBuilder();
        sb.Append("using System;\nusing System.Linq;\nusing System.Text;\nusing System.Collections.Generic;\n");
        sb.Append("public static class __QMScript\n{\n  public static object Run()\n  {\n");
        foreach (var pair in variables)
        {
            string name = pair.Key;
            if (!IsIdentifier(name)) continue;
            sb.Append("    string ").Append(name).Append(" = ")
              .Append(SymbolDisplay.FormatLiteral(pair.Value ?? "", quote: true)).Append(";\n");
        }
        string body = code ?? "";
        sb.Append(body);
        if (!body.Contains("return", StringComparison.Ordinal))
            sb.Append("\n    return null;");
        sb.Append("\n  }\n}\n");

        var tree = CSharpSyntaxTree.ParseText(sb.ToString());
        var compilation = CSharpCompilation.Create("QMScriptDynamic" + Guid.NewGuid().ToString("N"),
            new[] { tree }, Basic.Reference.Assemblies.Net90.References.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        if (!emit.Success)
        {
            var errors = emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.GetMessage()).Take(5);
            throw new InvalidOperationException("C# 脚本编译失败：" + string.Join("；", errors));
        }
        ms.Position = 0;
        var assembly = Assembly.Load(ms.ToArray());
        var method = assembly.GetType("__QMScript")?.GetMethod("Run")
            ?? throw new InvalidOperationException("C# 脚本入口方法缺失。");
        object? value = method.Invoke(null, null);
        if (value == null) return "";
        return value is double d ? ExpressionEvaluator.Format(d)
            : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private static bool IsIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (!(char.IsLetter(s[0]) || s[0] == '_')) return false;
        return s.All(c => char.IsLetterOrDigit(c) || c == '_');
    }
}
