using System.Windows;
using QMScript.Core;

namespace QMScript.App;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // C# 脚本 worker 模式：不创建任何 WPF 窗口，纯控制台式执行后退出
        if (e.Args.Length > 0 && e.Args[0] == "--script-worker")
        {
            CSharpScriptRunner.RunWorker();
            Shutdown(0);
            return;
        }

        // 脚本执行子进程模式：不创建任何 WPF 窗口，纯执行脚本后退出
        if (e.Args.Length > 0 && e.Args[0] == "--script-runner")
        {
            ScriptRunnerWorker.RunWorker();
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
