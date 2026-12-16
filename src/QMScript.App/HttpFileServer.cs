using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace QMScript.App;

/// <summary>
/// 轻量 HTTP 文件服务器：把指定目录以只读列表 + 上传的形式暴露到本机 / 局域网。
/// 基于 System.Net.HttpListener，无第三方依赖。
/// 支持 GET（目录列表 / 文件下载）、PUT / POST（上传）、DELETE（删除）。
/// </summary>
public sealed class HttpFileServer : IDisposable
{
    /// <summary>一条访问日志。</summary>
    public sealed record RequestLog(DateTime Time, string Method, string Path, int Status, string Detail);

    /// <summary>请求处理结果（状态码 + 说明），避免异步方法使用 out 参数。</summary>
    private readonly record struct HandleResult(int Status, string Detail);

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private readonly object _gate = new();

    public string RootDirectory { get; }
    public int Port { get; }
    /// <summary>绑定主机：localhost 仅本机；+ 所有网卡（局域网）；或具体 IP。</summary>
    public string Host { get; }
    /// <summary>可选访问密码；为空表示不启用鉴权。</summary>
    public string Password { get; }
    /// <summary>是否启用 Basic Auth 密码验证。</summary>
    public bool AuthEnabled => !string.IsNullOrEmpty(Password);

    public bool IsRunning => _listener?.IsListening == true;

    public event Action<RequestLog>? Log;

    public HttpFileServer(string rootDirectory, int port, string host = "localhost", string password = "")
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
        Port = port;
        Host = string.IsNullOrWhiteSpace(host) ? "localhost" : host.Trim();
        Password = password ?? "";
    }

    /// <summary>启动监听。失败时抛出带说明的异常。</summary>
    public void Start()
    {
        if (IsRunning) return;
        string prefix = $"http://{Host}:{Port}/";
        var listener = new HttpListener();
        try
        {
            listener.Prefixes.Add(prefix);
            listener.Start();
        }
        catch (HttpListenerException ex)
        {
            listener.Close();
            string hint = Host == "+"
                ? "。绑定所有网卡通常需要管理员权限，或先用命令授权：netsh http add urlacl url=http://+:" + Port + "/ user=Everyone"
                : "。请检查端口是否被占用，或换一个端口";
            throw new InvalidOperationException($"无法监听 {prefix}：{ex.Message}{hint}", ex);
        }
        catch (Exception ex)
        {
            listener.Close();
            throw new InvalidOperationException($"无法启动服务器 {prefix}：{ex.Message}", ex);
        }

        lock (_gate)
        {
            _listener = listener;
            _cts = new CancellationTokenSource();
        }
        var token = _cts.Token;
        _loopTask = Task.Run(() => AcceptLoopAsync(listener, token));
        Emit("SERVER", prefix, 200, $"已启动，根目录：{RootDirectory}");
    }

    public void Stop()
    {
        HttpListener? listener;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            listener = _listener;
            cts = _cts;
            _listener = null;
            _cts = null;
        }
        if (listener == null) return;
        try { cts?.Cancel(); } catch { }
        try { if (listener.IsListening) listener.Stop(); } catch { }
        try { listener.Close(); } catch { }
        Emit("SERVER", $"http://{Host}:{Port}/", 200, "已停止");
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                break; // 停止或异常
            }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        string method = req.HttpMethod?.ToUpperInvariant() ?? "GET";
        string rawPath = req.Url?.AbsolutePath ?? "/";
        string decodedPath;
        try { decodedPath = Uri.UnescapeDataString(rawPath); }
        catch { decodedPath = rawPath; }

        string detail = "";
        int status = 200;
        try
        {
            // 可选密码验证（HTTP Basic Auth）：未通过则要求浏览器弹登录框
            if (AuthEnabled && !IsAuthorized(req))
            {
                status = 401;
                detail = "密码验证失败或未提供";
                await WriteUnauthorizedAsync(res).ConfigureAwait(false);
                return;
            }

            string? target = ResolvePath(decodedPath);
            if (target == null)
            {
                status = 403;
                detail = "路径越界，已拒绝";
                await WriteErrorAsync(res, 403, "403 禁止访问：路径超出共享目录").ConfigureAwait(false);
                return;
            }

            switch (method)
            {
                case "GET":
                case "HEAD":
                    var getResult = await HandleGetAsync(req, res, decodedPath, target, method == "HEAD").ConfigureAwait(false);
                    status = getResult.Status;
                    detail = getResult.Detail;
                    break;
                case "PUT":
                    status = await SaveBodyToFileAsync(req, res, target, overwrite: true).ConfigureAwait(false);
                    detail = status == 200 ? $"上传 {Path.GetFileName(target)}" : "上传失败";
                    break;
                case "POST":
                    var postResult = await HandlePostAsync(req, res, target).ConfigureAwait(false);
                    status = postResult.Status;
                    detail = postResult.Detail;
                    break;
                case "DELETE":
                    status = HandleDelete(target, out detail);
                    await WriteSimpleAsync(res, status, status == 200 ? "OK" : "删除失败").ConfigureAwait(false);
                    break;
                default:
                    status = 405;
                    detail = "不支持的方法";
                    res.AddHeader("Allow", "GET, HEAD, PUT, POST, DELETE");
                    await WriteErrorAsync(res, 405, "405 方法不允许").ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            status = 500;
            detail = ex.Message;
            try { await WriteErrorAsync(res, 500, "500 服务器错误：" + WebUtility.HtmlEncode(ex.Message)).ConfigureAwait(false); }
            catch { }
        }
        finally
        {
            try { res.Close(); } catch { }
            Emit(method, decodedPath, status, detail);
        }
    }

    /// <summary>校验 Basic Auth。用户名忽略，只比对密码；用固定时间比较降低时序泄露风险。</summary>
    private bool IsAuthorized(HttpListenerRequest req)
    {
        string? auth = req.Headers["Authorization"];
        if (string.IsNullOrEmpty(auth) || !auth.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            string encoded = auth.Substring(6).Trim();
            byte[] raw = Convert.FromBase64String(encoded);
            // 浏览器通常用 UTF-8 或 ISO-8859-1 编码；ASCII 密码两者一致，这里按 UTF-8 解。
            string decoded = Encoding.UTF8.GetString(raw);
            int colon = decoded.IndexOf(':');
            string pwd = colon >= 0 ? decoded[(colon + 1)..] : decoded;
            byte[] a = Encoding.UTF8.GetBytes(pwd);
            byte[] b = Encoding.UTF8.GetBytes(Password);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }
        catch { return false; }
    }

    /// <summary>返回 401 且带 WWW-Authenticate，让浏览器弹出用户名/密码输入框。</summary>
    private async Task WriteUnauthorizedAsync(HttpListenerResponse res)
    {
        try
        {
            res.StatusCode = 401;
            res.AddHeader("WWW-Authenticate", "Basic realm=\"QMScript File Share\", charset=\"UTF-8\"");
            byte[] bytes = Encoding.UTF8.GetBytes("401 未授权：请输入访问密码（用户名任意）");
            res.ContentType = "text/plain; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }
        catch { }
    }

    /// <summary>把 URL 路径解析为磁盘绝对路径，并阻止目录穿越。返回 null 表示越界。</summary>
    private string? ResolvePath(string urlPath)
    {
        string rel = urlPath.Replace('\\', '/').TrimStart('/');
        // 目录列表页需要以 / 结尾
        string candidate = string.IsNullOrEmpty(rel)
            ? RootDirectory
            : Path.Combine(RootDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
        string full;
        try { full = Path.GetFullPath(candidate); }
        catch { return null; }

        string root = RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return full;
        if (full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return full;
        return null;
    }

    private async Task<HandleResult> HandleGetAsync(HttpListenerRequest req, HttpListenerResponse res,
        string urlPath, string target, bool head)
    {
        int status = 200;
        string detail = "";
        if (Directory.Exists(target))
        {
            string html = BuildDirectoryHtml(urlPath, target);
            byte[] bytes = Encoding.UTF8.GetBytes(html);
            res.ContentType = "text/html; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            if (!head) await res.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            return new HandleResult(200, "目录列表");
        }
        if (File.Exists(target))
        {
            var info = new FileInfo(target);
            res.ContentType = GetMimeType(info.Extension);
            res.ContentLength64 = info.Length;
            res.AddHeader("Content-Disposition", "attachment; filename*=UTF-8''" + Uri.EscapeDataString(info.Name));
            res.AddHeader("Accept-Ranges", "bytes");
            // 断点续传
            long rangeStart = 0;
            string? range = req.Headers["Range"];
            bool partial = false;
            if (!string.IsNullOrEmpty(range))
            {
                var m = Regex.Match(range, @"bytes=(\d+)-(\d*)");
                if (m.Success && long.TryParse(m.Groups[1].Value, out rangeStart) && rangeStart < info.Length)
                {
                    long end = m.Groups[2].Success && m.Groups[2].Value.Length > 0 && long.TryParse(m.Groups[2].Value, out long e)
                        ? Math.Min(e, info.Length - 1)
                        : info.Length - 1;
                    long length = end - rangeStart + 1;
                    res.StatusCode = 206;
                    res.AddHeader("Content-Range", $"bytes {rangeStart}-{end}/{info.Length}");
                    res.ContentLength64 = length;
                    partial = true;
                    status = 206;
                }
            }
            if (!head)
            {
                using var fs = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (partial) fs.Position = rangeStart;
                byte[] buffer = new byte[81920];
                long maxBytes = res.ContentLength64; // 完整文件或区间长度
                long written = 0;
                int read;
                while (written < maxBytes && (read = await fs.ReadAsync(buffer, 0,
                           (int)Math.Min(buffer.Length, maxBytes - written)).ConfigureAwait(false)) > 0)
                {
                    await res.OutputStream.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                    written += read;
                }
            }
            detail = $"下载 {info.Name} ({FormatSize(info.Length)})";
            return new HandleResult(status, detail);
        }
        await WriteErrorAsync(res, 404, "404 未找到").ConfigureAwait(false);
        return new HandleResult(404, "未找到");
    }

    private async Task<int> SaveBodyToFileAsync(HttpListenerRequest req, HttpListenerResponse res, string target, bool overwrite)
    {
        string? parent = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(parent)) { await WriteErrorAsync(res, 400, "400 无效路径").ConfigureAwait(false); return 400; }
        Directory.CreateDirectory(parent);
        using var fs = new FileStream(target, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await req.InputStream.CopyToAsync(fs).ConfigureAwait(false);
        await WriteSimpleAsync(res, 200, "OK").ConfigureAwait(false);
        return 200;
    }

    private async Task<HandleResult> HandlePostAsync(HttpListenerRequest req, HttpListenerResponse res, string target)
    {
        string? contentType = req.ContentType;
        if (contentType != null && contentType.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            string dir = Directory.Exists(target) ? target : (Path.GetDirectoryName(target) ?? RootDirectory);
            Directory.CreateDirectory(dir);
            using var ms = new MemoryStream();
            await req.InputStream.CopyToAsync(ms).ConfigureAwait(false);
            byte[] body = ms.ToArray();
            int saved = SaveMultipart(body, contentType, dir, out var names);
            string detail = saved > 0 ? $"上传 {saved} 个文件：{string.Join("、", names)}" : "未发现上传文件";
            int status = saved > 0 ? 200 : 400;
            await WriteSimpleAsync(res, status, saved > 0 ? "OK" : "未发现上传文件").ConfigureAwait(false);
            return new HandleResult(status, detail);
        }
        // 普通 POST 按原始流写入目标路径（同 PUT）
        int st = await SaveBodyToFileAsync(req, res, target, overwrite: true).ConfigureAwait(false);
        return new HandleResult(st, st == 200 ? $"上传 {Path.GetFileName(target)}" : "上传失败");
    }

    /// <summary>解析 multipart/form-data，把其中的文件保存到 dir。返回保存数量。</summary>
    private static int SaveMultipart(byte[] body, string contentType, string dir, out List<string> names)
    {
        names = new List<string>();
        var boundaryMatch = Regex.Match(contentType, @"boundary=(?:""([^""]+)""|([^;]+))", RegexOptions.IgnoreCase);
        if (!boundaryMatch.Success) return 0;
        string boundary = (boundaryMatch.Groups[1].Success ? boundaryMatch.Groups[1].Value : boundaryMatch.Groups[2].Value).Trim();
        byte[] delimiter = Encoding.UTF8.GetBytes("--" + boundary);
        var parts = Split(body, delimiter);
        int count = 0;
        foreach (var part in parts)
        {
            // part 形如：\r\nContent-Disposition: form-data; name="file"; filename="x.txt"\r\nContent-Type: ...\r\n\r\n<data>\r\n
            int headerEnd = IndexOf(part, Encoding.UTF8.GetBytes("\r\n\r\n"));
            if (headerEnd < 0) continue;
            string header = Encoding.UTF8.GetString(part, 0, headerEnd);
            var fn = Regex.Match(header, @"filename\*=UTF-8''([^\r\n;]+)", RegexOptions.IgnoreCase);
            string? fileName = null;
            if (fn.Success)
            {
                try { fileName = Uri.UnescapeDataString(fn.Groups[1].Value.Trim()); } catch { }
            }
            else
            {
                var fm = Regex.Match(header, @"filename=""([^""]*)""", RegexOptions.IgnoreCase);
                if (fm.Success) fileName = fm.Groups[1].Value;
            }
            if (string.IsNullOrEmpty(fileName)) continue;
            fileName = Path.GetFileName(fileName); // 去掉客户端可能带的路径
            if (string.IsNullOrEmpty(fileName)) continue;

            int dataStart = headerEnd + 4;
            int dataEnd = part.Length;
            // 去掉结尾的 \r\n
            if (dataEnd - dataStart >= 2 && part[dataEnd - 2] == (byte)'\r' && part[dataEnd - 1] == (byte)'\n')
                dataEnd -= 2;
            string fullPath = Path.Combine(dir, fileName);
            File.WriteAllBytes(fullPath, part.AsSpan(dataStart, dataEnd - dataStart).ToArray());
            names.Add(fileName);
            count++;
        }
        return count;
    }

    private static List<byte[]> Split(byte[] data, byte[] delimiter)
    {
        var result = new List<byte[]>();
        int start = 0;
        while (true)
        {
            int idx = IndexOf(data, delimiter, start);
            if (idx < 0) break;
            if (idx > start)
                result.Add(data.AsSpan(start, idx - start).ToArray());
            start = idx + delimiter.Length;
        }
        return result;
    }

    private static int IndexOf(byte[] data, byte[] pattern, int start = 0)
    {
        if (pattern.Length == 0 || data.Length < pattern.Length) return -1;
        for (int i = start; i <= data.Length - pattern.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] != pattern[j]) { ok = false; break; }
            }
            if (ok) return i;
        }
        return -1;
    }

    private int HandleDelete(string target, out string detail)
    {
        detail = "";
        try
        {
            if (File.Exists(target))
            {
                File.Delete(target);
                detail = $"删除 {Path.GetFileName(target)}";
                return 200;
            }
            if (Directory.Exists(target))
            {
                // 仅允许删除空目录，避免误删整棵目录树
                if (Directory.EnumerateFileSystemEntries(target).Any())
                {
                    detail = "目录非空，未删除";
                    return 409;
                }
                if (string.Equals(target.TrimEnd(Path.DirectorySeparatorChar), RootDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    detail = "不能删除根目录";
                    return 403;
                }
                Directory.Delete(target);
                detail = "删除空目录";
                return 200;
            }
            detail = "未找到";
            return 404;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return 500;
        }
    }

    private string BuildDirectoryHtml(string urlPath, string dir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.AppendLine("<title>文件共享 - 键鼠精灵</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Microsoft YaHei',Segoe UI,sans-serif;margin:24px;color:#222;background:#fafafa}");
        sb.AppendLine("h1{font-size:20px;color:#1f4e79;margin:0 0 4px}");
        sb.AppendLine(".path{color:#888;font-size:13px;margin-bottom:18px;word-break:break-all}");
        sb.AppendLine("a{color:#2e75b6;text-decoration:none}a:hover{text-decoration:underline}");
        sb.AppendLine("table{border-collapse:collapse;width:100%;background:#fff;border:1px solid #e0e0e0}");
        sb.AppendLine("th,td{text-align:left;padding:8px 12px;border-bottom:1px solid #eee;font-size:14px}");
        sb.AppendLine("th{background:#f0f4f8;color:#555}.sz,.dt{color:#888;font-size:12px}");
        sb.AppendLine(".up{background:#fff;border:1px dashed #9bb8d4;padding:14px;margin-bottom:18px;border-radius:6px}");
        sb.AppendLine(".up input[type=file]{margin:8px 0}.btn{background:#2e75b6;color:#fff;border:0;padding:7px 16px;border-radius:4px;cursor:pointer}");
        sb.AppendLine(".tip{color:#888;font-size:12px;margin-top:18px}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<h1>键鼠精灵 · 文件共享</h1>");
        sb.AppendLine($"<div class=\"path\">当前目录：{WebUtility.HtmlEncode(urlPath)}</div>");

        sb.AppendLine("<div class=\"up\"><b>上传文件到当前目录</b>");
        sb.AppendLine($"<form method=\"post\" enctype=\"multipart/form-data\" action=\"{WebUtility.HtmlEncode(urlPath)}\">");
        sb.AppendLine("<input type=\"file\" name=\"file\" multiple><br>");
        sb.AppendLine("<button class=\"btn\" type=\"submit\">上传</button></form></div>");

        sb.AppendLine("<table><tr><th>名称</th><th>大小</th><th>修改时间</th></tr>");
        string basePath = urlPath.EndsWith("/") ? urlPath : urlPath + "/";
        try
        {
            if (urlPath != "/" && !string.IsNullOrEmpty(urlPath))
            {
                string parent = GetParentUrl(urlPath);
                sb.AppendLine($"<tr><td colspan=\"3\"><a href=\"{WebUtility.HtmlEncode(parent)}\">.. 上级目录</a></td></tr>");
            }
            foreach (var sub in Directory.EnumerateDirectories(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(sub);
                string href = basePath + Uri.EscapeDataString(name) + "/";
                sb.AppendLine($"<tr><td><a href=\"{WebUtility.HtmlEncode(href)}\">📁 {WebUtility.HtmlEncode(name)}/</a></td><td class=\"sz\">—</td><td class=\"dt\">{Directory.GetLastWriteTime(sub):yyyy-MM-dd HH:mm}</td></tr>");
            }
            foreach (var file in Directory.EnumerateFiles(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(file);
                string href = basePath + Uri.EscapeDataString(info.Name);
                sb.AppendLine($"<tr><td><a href=\"{WebUtility.HtmlEncode(href)}\">📄 {WebUtility.HtmlEncode(info.Name)}</a></td>" +
                              $"<td class=\"sz\">{FormatSize(info.Length)}</td><td class=\"dt\">{info.LastWriteTime:yyyy-MM-dd HH:mm}</td></tr>");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"<tr><td colspan=\"3\" style=\"color:red\">读取目录失败：{WebUtility.HtmlEncode(ex.Message)}</td></tr>");
        }
        sb.AppendLine("</table>");
        sb.AppendLine("<div class=\"tip\">提示：点击文件名下载；在页面上方可多选上传。此服务仅供本机 / 局域网临时传文件，请勿暴露到公网。</div>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private static string GetParentUrl(string urlPath)
    {
        string trimmed = urlPath.TrimEnd('/');
        int idx = trimmed.LastIndexOf('/');
        return idx <= 0 ? "/" : trimmed.Substring(0, idx) + "/";
    }

    private async Task WriteErrorAsync(HttpListenerResponse res, int status, string message)
    {
        res.StatusCode = status;
        await WriteSimpleAsync(res, status, message).ConfigureAwait(false);
    }

    private async Task WriteSimpleAsync(HttpListenerResponse res, int status, string text)
    {
        try
        {
            res.StatusCode = status;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            res.ContentType = "text/plain; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }
        catch { }
    }

    private void Emit(string method, string path, int status, string detail)
    {
        try { Log?.Invoke(new RequestLog(DateTime.Now, method, path, status, detail)); }
        catch { }
    }

    /// <summary>可用于访问的 URL 列表（本机回环 + 所有活跃网卡的 IPv4，过滤 APIPA 自动地址）。</summary>
    public IReadOnlyList<string> GetAccessUrls()
    {
        var list = new List<string> { $"http://localhost:{Port}/" };
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue; // APIPA，通常不可路由
                    list.Add($"http://{ip}:{Port}/");
                }
            }
        }
        catch { }
        return list.Distinct().ToList();
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }

    private static string GetMimeType(string ext)
    {
        return ext.ToLowerInvariant() switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".txt" or ".log" or ".csv" => "text/plain; charset=utf-8",
            ".xml" => "application/xml; charset=utf-8",
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".svg" => "image/svg+xml",
            ".zip" => "application/zip",
            ".7z" => "application/x-7z-compressed",
            ".rar" => "application/x-rar-compressed",
            ".exe" or ".msi" => "application/octet-stream",
            ".mp4" => "video/mp4",
            ".mp3" => "audio/mpeg",
            _ => "application/octet-stream"
        };
    }

    public void Dispose()
    {
        Stop();
    }
}
