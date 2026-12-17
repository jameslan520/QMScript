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

/// <summary>外部脚本执行器接口：注入字符串变量，返回脚本结果字符串。</summary>
public interface IExternalScriptRunner
{
    string Run(ExternalScriptCommand command, IReadOnlyDictionary<string, string> variables, CancellationToken ct);
}

/// <summary>
/// 通用外部脚本执行器：把 ExternalScriptCommand.Code 写成临时脚本文件，
/// 交给外部解释器（Python / PowerShell / VBScript / Batch / 自定义）执行。
/// 变量通过同名环境变量（及 vars.json）注入；脚本标准输出或结果文件写回变量。
/// 与 C# runner 一样在独立进程运行，超时 Kill 整棵进程树，避免死循环卡死界面。
/// </summary>
public sealed class ExternalScriptRunner : IExternalScriptRunner
{
    private static readonly ConcurrentDictionary<int, Process> ActiveProcesses = new();

    static ExternalScriptRunner()
    {
        // cscript.exe 等传统 Windows 脚本宿主按系统 ANSI 代码页输出（如中文 Windows 的 GBK），
        // 注册代码页提供程序后可按当前 ANSI 代码页正确解码；UTF-8 预设仍走 UTF-8。
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    /// <summary>按预设选择 stdout/stderr 解码编码：VBScript 用系统 ANSI，其余 UTF-8。</summary>
    private static Encoding GetOutputEncoding(ExternalScriptPreset preset)
    {
        if (preset != ExternalScriptPreset.VBScript) return Encoding.UTF8;
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
        catch { return Encoding.UTF8; }
    }

    public string Run(ExternalScriptCommand command, IReadOnlyDictionary<string, string> variables, CancellationToken ct)
    {
        string workDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "qmscript_ext_" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string ext = NormalizeExtension(command.ScriptExtension);
            string scriptPath = Path.Combine(workDir, "script" + ext);
            string varsPath = Path.Combine(workDir, "vars.json");
            string resultPath = Path.Combine(workDir, "result.txt");

            var names = ParseNames(command.InputVars).ToList();
            var injected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names)
                injected[name] = variables.TryGetValue(name, out var v) ? v ?? "" : "";

            // vars.json 用 UTF8 明文写出，供高级用户自行读取
            File.WriteAllText(varsPath,
                JsonSerializer.Serialize(injected, new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    WriteIndented = true
                }),
                new UTF8Encoding(false));

            var preamble = BuildPreamble(command, names);
            string code = preamble + (command.Code ?? "");
            var encoding = GetEncoding(command.ScriptEncoding);
            File.WriteAllText(scriptPath, code, encoding);

            var psi = BuildStartInfo(command, scriptPath, workDir, varsPath, resultPath, injected);
            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new InvalidOperationException("无法启动外部脚本解释器进程。");
            ActiveProcesses[process.Id] = process;

            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();
            int timeout = Math.Max(100, command.TimeoutMs);
            bool finished = process.WaitForExit(timeout);
            if (!finished)
            {
                TryKill(process);
                throw new TimeoutException($"外部脚本执行超过 {timeout} ms，已强制结束进程树。");
            }
            ct.ThrowIfCancellationRequested();

            string stdout = outTask.GetAwaiter().GetResult();
            string stderr = errTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"外部脚本退出码 {process.ExitCode}：{Truncate(stderr.Trim(), 400)}");

            if (command.ResultMode == ExternalResultMode.ResultFile)
                return File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : "";
            // 去掉脚本输出末尾的换行，避免结果变量带尾随换行影响字符串拼接/录入
            return stdout.TrimEnd('\r', '\n');
        }
        finally
        {
            TryDeleteDirectory(workDir);
        }
    }

    /// <summary>彻底退出时终止所有仍在运行的外部脚本进程树。</summary>
    public static void KillAllWorkers()
    {
        foreach (var process in ActiveProcesses.Values)
        {
            try { if (!process.HasExited) TryKill(process); } catch { }
        }
        ActiveProcesses.Clear();
    }

    private static ProcessStartInfo BuildStartInfo(ExternalScriptCommand command, string scriptPath,
        string workDir, string varsPath, string resultPath, IReadOnlyDictionary<string, string> injected)
    {
        var (file, args) = SplitCommand(command.Interpreter);
        if (string.IsNullOrWhiteSpace(file))
            throw new InvalidOperationException("未配置外部脚本解释器命令。");

        var outputEncoding = GetOutputEncoding(command.Preset);
        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = outputEncoding,
            StandardErrorEncoding = outputEncoding,
            CreateNoWindow = true
        };
        foreach (string arg in args)
        {
            string resolved = arg
                .Replace("{script}", scriptPath, StringComparison.OrdinalIgnoreCase)
                .Replace("{vars}", varsPath, StringComparison.OrdinalIgnoreCase)
                .Replace("{result}", resultPath, StringComparison.OrdinalIgnoreCase);
            psi.ArgumentList.Add(resolved);
        }
        // 用户没写 {script} 占位符时，把脚本路径作为最后一个参数补上
        if (!args.Any(a => a.IndexOf("{script}", StringComparison.OrdinalIgnoreCase) >= 0))
            psi.ArgumentList.Add(scriptPath);

        psi.Environment["QM_VARS_FILE"] = varsPath;
        psi.Environment["QM_RESULT_FILE"] = resultPath;
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var pair in injected)
        {
            if (IsIdentifier(pair.Key))
                psi.Environment[pair.Key] = pair.Value;
        }

        string cwd = command.WorkingDirectory ?? "";
        psi.WorkingDirectory = Directory.Exists(cwd) ? cwd : workDir;
        return psi;
    }

    /// <summary>为不同语言生成前置代码：注入变量 + 定义 QM_ 路径常量，用户代码接在后面。</summary>
    private static string BuildPreamble(ExternalScriptCommand command, IReadOnlyList<string> names)
    {
        var sb = new StringBuilder();
        switch (command.Preset)
        {
            case ExternalScriptPreset.Python:
                sb.Append("import os, sys, json\n");
                sb.Append("try:\n    sys.stdout.reconfigure(encoding='utf-8')\nexcept Exception:\n    pass\n");
                sb.Append("QM_VARS_FILE = os.environ.get('QM_VARS_FILE', '')\n");
                sb.Append("QM_RESULT_FILE = os.environ.get('QM_RESULT_FILE', '')\n");
                foreach (var name in names)
                    if (IsIdentifier(name))
                        sb.Append(name).Append(" = os.environ.get(").Append(SymbolDisplay.FormatLiteral(name, true)).Append(", '')\n");
                break;

            case ExternalScriptPreset.PowerShell:
                sb.Append("$ErrorActionPreference = 'Continue'\n");
                sb.Append("[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\n");
                sb.Append("$QM_VARS_FILE = $env:QM_VARS_FILE\n");
                sb.Append("$QM_RESULT_FILE = $env:QM_RESULT_FILE\n");
                foreach (var name in names)
                    if (IsIdentifier(name))
                        sb.Append('$').Append(name).Append(" = $env:").Append(name).Append('\n');
                break;

            case ExternalScriptPreset.VBScript:
                sb.Append("Dim QM_VARS_FILE, QM_RESULT_FILE, QM_SH\n");
                sb.Append("Set QM_SH = CreateObject(\"WScript.Shell\")\n");
                sb.Append("QM_VARS_FILE = QM_SH.ExpandEnvironmentStrings(\"%QM_VARS_FILE%\")\n");
                sb.Append("QM_RESULT_FILE = QM_SH.ExpandEnvironmentStrings(\"%QM_RESULT_FILE%\")\n");
                foreach (var name in names)
                    if (IsIdentifier(name))
                        sb.Append("Dim ").Append(name).Append('\n').Append(name)
                          .Append(" = QM_SH.ExpandEnvironmentStrings(\"%").Append(name).Append("%\")\n");
                break;

            case ExternalScriptPreset.Batch:
                sb.Append("@echo off\nchcp 65001 >nul\n");
                sb.Append("set \"QM_VARS_FILE=%QM_VARS_FILE%\"\n");
                sb.Append("set \"QM_RESULT_FILE=%QM_RESULT_FILE%\"\n");
                break;

            default: // Custom：不做任何注入，用户自行处理环境变量与结果文件
                break;
        }
        return sb.ToString();
    }

    /// <summary>把解释器命令按空白拆成 文件名 + 参数，支持双引号包裹含空格的路径。</summary>
    private static (string File, List<string> Args) SplitCommand(string? command)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool inQuote = false;
        foreach (char c in command ?? "")
        {
            if (c == '"') { inQuote = !inQuote; continue; }
            if (char.IsWhiteSpace(c) && !inQuote)
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        if (tokens.Count == 0) return ("", new List<string>());
        return (tokens[0], tokens.Skip(1).ToList());
    }

    private static Encoding GetEncoding(ExternalScriptEncoding encoding) => encoding switch
    {
        ExternalScriptEncoding.Utf8Bom => new UTF8Encoding(true),
        ExternalScriptEncoding.Utf16Le => Encoding.Unicode,
        _ => new UTF8Encoding(false)
    };

    private static string NormalizeExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return ".txt";
        ext = ext.Trim();
        return ext.StartsWith('.') ? ext : "." + ext;
    }

    private static IEnumerable<string> ParseNames(string? csv) =>
        (csv ?? "").Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0);

    private static bool IsIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (!(char.IsLetter(s[0]) || s[0] == '_')) return false;
        return s.All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "...";

    private static void TryKill(Process process)
    {
        try { process.Kill(entireProcessTree: true); } catch { /* 已退出 */ }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { /* 文件被占用则保留在临时目录 */ }
    }
}
