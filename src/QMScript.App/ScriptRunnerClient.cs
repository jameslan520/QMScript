using System.Diagnostics;
using System.IO;
using System.Text;
using QMScript.Core;

namespace QMScript.App;

/// <summary>
/// 主进程侧的脚本执行客户端：拉起 --script-runner 子进程，传入脚本，
/// 异步读取 stdout 事件并回传 UI；支持取消（Kill 子进程）。
/// </summary>
public sealed class ScriptRunnerClient
{
    private readonly string _exePath;
    private Process? _process;

    public ScriptRunnerClient(string? exePath = null)
    {
        _exePath = exePath ?? Environment.ProcessPath ?? "";
    }

    /// <summary>
    /// 在子进程中依次运行脚本文档。日志/进度通过回调回传，返回是否有脚本运行失败。
    /// </summary>
    public async Task<bool> RunAsync(
        IReadOnlyList<ScriptDocument> documents,
        IReadOnlyList<TextSnippet> snippets,
        string targetTitle,
        Action<string> onLog,
        Action<string, int, int, int> onProgress,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_exePath) || !File.Exists(_exePath))
            throw new InvalidOperationException("无法确定可执行文件路径，无法启动脚本执行进程。");

        var request = new ScriptRunnerRequest
        {
            Documents = documents.Select(ScriptSerializer.ToJson).ToList(),
            Snippets = snippets.Select(s => new SnippetItem
            {
                Id = s.Id,
                Name = s.Name,
                Content = s.Content
            }).ToList(),
            TargetTitle = targetTitle
        };
        string json = ScriptRunnerProtocol.SerializeRequest(request);

        var psi = new ProcessStartInfo
        {
            FileName = _exePath,
            Arguments = "--script-runner",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        _process = process;
        bool anyFailure = false;

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("无法启动脚本执行进程。");

            // 写请求（脚本 JSON 通常不大，同步写完即关闭 stdin，触发子进程 ReadToEnd）
            await process.StandardInput.WriteAsync(json).ConfigureAwait(false);
            process.StandardInput.Close();

            using var reg = ct.Register(() => TryKill(process));
            ct.ThrowIfCancellationRequested();

            // 逐行读取事件（纯 ASCII 的 JSON，UTF-8 读取无歧义）
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var ev = ScriptRunnerProtocol.DeserializeEvent(line);
                if (ev == null) continue;
                switch (ev.Kind)
                {
                    case RunnerEventKind.Log:
                        onLog(ev.Message);
                        break;
                    case RunnerEventKind.Progress:
                        onProgress(ev.ScriptName, ev.Executed, ev.Round, ev.TotalRounds);
                        break;
                    case RunnerEventKind.Result:
                        if (!ev.Success) anyFailure = true;
                        onLog($"脚本 {ev.ScriptName} 结束：{ev.Message}；执行 {ev.Executed} 步，用时 {ev.ElapsedMs} ms。");
                        break;
                }
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return anyFailure;
        }
        finally
        {
            if (!process.HasExited) TryKill(process);
            _process = null;
        }
    }

    /// <summary>请求终止当前执行（供“紧急停止”调用）。</summary>
    public void Stop() => TryKill(_process);

    private static void TryKill(Process? process)
    {
        try
        {
            if (process != null && !process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch { /* 已退出或无权限 */ }
    }
}
