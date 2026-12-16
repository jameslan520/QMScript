using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class HttpServerWindow : Window
{
    private sealed class LogRow
    {
        public string TimeText { get; init; } = "";
        public string Method { get; init; } = "";
        public string PathText { get; init; } = "";
        public int Status { get; init; }
        public string Detail { get; init; } = "";
    }

    private readonly ObservableCollection<LogRow> _logs = new();
    private HttpFileServer? _server;

    private const int MaxLogRows = 500;

    public HttpServerWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _logs;
        DirBox.Text = GetDefaultDir();
        AuthCheck.Checked += (_, _) => UpdateSecurityTip();
        AuthCheck.Unchecked += (_, _) => UpdateSecurityTip();
        Loaded += (_, _) =>
        {
            AppendHint("提示：启动后在浏览器打开访问地址即可上传 / 下载。关闭本窗口会自动停止服务。");
            UpdateSecurityTip();
        };
        Closing += HttpServerWindow_Closing;
    }

    private static string GetDefaultDir() => AppPaths.SharedDir;

    private void BindCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => UpdateSecurityTip();

    private void UpdateSecurityTip()
    {
        if (SecurityTipText == null) return;
        bool lan = BindCombo != null && BindCombo.SelectedIndex == 1;
        bool auth = AuthCheck != null && AuthCheck.IsChecked == true;
        if (auth)
            SecurityTipText.Text = "安全提示：已启用密码验证，访问需输入密码（用户名任意）。请妥善保管密码，用完点“停止服务”。";
        else if (lan)
            SecurityTipText.Text = "安全提示：当前绑定所有网卡且无密码，局域网任何人可访问！建议启用密码，用完点“停止服务”。";
        else
            SecurityTipText.Text = "安全提示：仅本机访问，较安全。用完请点“停止服务”。";
    }

    private bool TryGetPort(out int port)
    {
        if (int.TryParse(PortBox.Text.Trim(), out port) && port >= 1 && port <= 65535) return true;
        MessageBox.Show("端口必须是 1 - 65535 之间的数字。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    /// <summary>以管理员权限启动一个 cmd 窗口执行 netsh，用户能看到结果并自行关闭。</summary>
    private void RunElevatedNetsh(string netshArgs, string title)
    {
        try
        {
            string cmd = $"/k \"echo {title} & echo. & netsh {netshArgs} & echo. & echo DONE - you can close this window.\"";
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmd,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Normal
            };
            Process.Start(psi);
            AppendHint($"已请求管理员权限：{title}。执行完请点“启动服务”。");
        }
        catch (Exception ex)
        {
            AppendHint($"未能提权（可能取消了授权）：{ex.Message}。可在管理员命令行手动执行：netsh {netshArgs}");
        }
    }

    private void UrlAcl_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetPort(out int port)) return;
        RunElevatedNetsh($"http add urlacl url=http://+:{port}/ user=Everyone",
            $"GRANT URL ACL  http://+:{port}/");
    }

    private void Firewall_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetPort(out int port)) return;
        string rule = $"QMScriptHTTP{port}";
        RunElevatedNetsh($"advfirewall firewall add rule name={rule} dir=in action=allow protocol=TCP localport={port}",
            $"ALLOW INBOUND TCP {port}");
    }

    private void BrowseDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择要通过 HTTP 共享的文件夹",
            SelectedPath = Directory.Exists(DirBox.Text) ? DirBox.Text : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
            DirBox.Text = dlg.SelectedPath;
    }

    private void OpenDir_Click(object sender, RoutedEventArgs e)
    {
        string dir = DirBox.Text.Trim();
        if (!Directory.Exists(dir)) { MessageBox.Show("目录不存在，请先选择有效的目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AppendHint("打开目录失败：" + ex.Message); }
    }

    private void DefaultDir_Click(object sender, RoutedEventArgs e) => DirBox.Text = GetDefaultDir();

    private void StartStop_Click(object sender, RoutedEventArgs e)
    {
        if (_server?.IsRunning == true) { StopServer(); return; }
        StartServer();
    }

    private void StartServer()
    {
        string dir = DirBox.Text.Trim();
        if (dir.Length == 0) dir = GetDefaultDir();
        if (!Directory.Exists(dir))
        {
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { MessageBox.Show("无法创建目录：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        }
        if (!TryGetPort(out int port)) return;

        string host = BindCombo.SelectedIndex == 1 ? "+" : "localhost";
        string password = AuthCheck.IsChecked == true ? (AuthBox.Password ?? "") : "";
        var server = new HttpFileServer(dir, port, host, password);
        server.Log += Server_Log;
        try
        {
            server.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "启动失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _server = server;
        DirBox.Text = server.RootDirectory;
        PortBox.Text = port.ToString();

        var urls = server.GetAccessUrls();
        if (host == "localhost")
            urls = new List<string> { $"http://localhost:{port}/" };
        UrlsBox.Text = string.Join(Environment.NewLine, urls);

        StateText.Text = "状态：运行中";
        StateText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(255, 0x2E, 0x8B, 0x57));
        StartButton.Content = "停止服务";
        string authNote = server.AuthEnabled ? "，已启用密码验证" : "";
        if (host == "+")
            AppendHint($"服务已启动{authNote}。把访问地址里的 192.168.x.x 发给局域网设备；连不上请点 ① ② 授权按钮后重启服务。");
        else
            AppendHint($"服务已启动{authNote}，映射目录：{server.RootDirectory}");
        UpdateSecurityTip();
        AddLog("SERVER", "SYSTEM", 200, $"服务启动：http://{host}:{port}/ → {server.RootDirectory}{authNote}");
    }

    private void StopServer()
    {
        var server = _server;
        _server = null;
        if (server == null) return;
        server.Log -= Server_Log;
        try { server.Stop(); } catch { }
        server.Dispose();
        StateText.Text = "状态：未启动";
        StateText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(255, 0x66, 0x66, 0x66));
        StartButton.Content = "启动服务";
        AddLog("SERVER", "SYSTEM", 200, "服务已停止");
    }

    private void Server_Log(HttpFileServer.RequestLog entry) => AddLog(entry.Method, entry.Path, entry.Status, entry.Detail, entry.Time);

    private void AddLog(string method, string path, int status, string detail, DateTime? time = null)
    {
        var row = new LogRow
        {
            TimeText = (time ?? DateTime.Now).ToString("HH:mm:ss"),
            Method = method,
            PathText = path,
            Status = status,
            Detail = detail ?? ""
        };
        void Do()
        {
            _logs.Insert(0, row);
            while (_logs.Count > MaxLogRows) _logs.RemoveAt(_logs.Count - 1);
            LogCountText.Text = $"共 {_logs.Count} 条";
        }
        if (Dispatcher.CheckAccess()) Do();
        else Dispatcher.Invoke(Do);
    }

    private void CopyUrls_Click(object sender, RoutedEventArgs e)
    {
        string text = UrlsBox.Text;
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith("尚未"))
        {
            AppendHint("请先启动服务，再复制地址。");
            return;
        }
        try { System.Windows.Clipboard.SetText(text); AppendHint("访问地址已复制到剪贴板。"); }
        catch (Exception ex) { AppendHint("复制失败：" + ex.Message); }
    }

    private void OpenBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (_server?.IsRunning != true)
        {
            AppendHint("请先启动服务。");
            return;
        }
        string url = $"http://localhost:{_server.Port}/";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { AppendHint("打开浏览器失败：" + ex.Message); }
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        _logs.Clear();
        LogCountText.Text = "共 0 条";
    }

    private void AppendHint(string text) => HintText.Text = text;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void HttpServerWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_server?.IsRunning == true)
        {
            var result = MessageBox.Show("HTTP 服务正在运行，关闭窗口会同时停止服务。确定关闭吗？",
                "提示", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) { e.Cancel = true; return; }
        }
        StopServer();
    }
}
