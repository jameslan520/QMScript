using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace QMScript.Launcher
{
    /// <summary>
    /// QMScript 启动器：基于 .NET Framework 4.8（Windows 10/11 系统自带），不依赖 .NET 10 运行时。
    /// 负责检测 .NET 10 桌面运行时、提示安装并唤起运行时安装包、启动主程序。
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (RuntimeDetector.HasWindowsDesktop10())
            {
                LaunchApp(args);
                return;
            }

            Application.Run(new MissingRuntimeForm(args));
        }

        private static void LaunchApp(string[] args)
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string exe = Path.Combine(root, "App", "QMScript.App.exe");
            if (!File.Exists(exe))
            {
                MessageBox.Show("未找到主程序：App\\QMScript.App.exe\r\n请确认压缩包已完整解压。",
                    "QMScript", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = true
                };
                if (args != null && args.Length > 0)
                    psi.Arguments = string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "\\\"") + "\""));
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动主程序失败：" + ex.Message, "QMScript", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal static class RuntimeDetector
    {
        /// <summary>
        /// 检测系统是否安装了 .NET 10 桌面运行时（WPF/WinForms 所需）。
        /// 同时检查常见安装目录与 dotnet --list-runtimes 输出。
        /// </summary>
        public static bool HasWindowsDesktop10()
        {
            string[] roots =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "dotnet"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "dotnet")
            };

            foreach (string root in roots)
            {
                try
                {
                    string dir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
                    if (Directory.Exists(dir) &&
                        Directory.GetDirectories(dir).Any(d => Path.GetFileName(d).StartsWith("10.", StringComparison.Ordinal)))
                        return true;
                }
                catch { /* 忽略权限/路径异常 */ }
            }

            try
            {
                var psi = new ProcessStartInfo("dotnet", "--list-runtimes")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        string output = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(3000);
                        if (output.IndexOf("Microsoft.WindowsDesktop.App 10.", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
            }
            catch { /* dotnet 不在 PATH 或启动失败 */ }

            return false;
        }

        public static string FindInstaller()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string dir = Path.Combine(root, "RuntimeSetup");
            if (!Directory.Exists(dir)) return null;
            return Directory.GetFiles(dir, "windowsdesktop-runtime-10.*-win-x64.exe")
                            .OrderByDescending(f => f)
                            .FirstOrDefault();
        }
    }

    internal sealed class MissingRuntimeForm : Form
    {
        private readonly string[] _args;

        public MissingRuntimeForm(string[] args)
        {
            _args = args ?? Array.Empty<string>();
            Text = "QMScript - 缺少 .NET 运行时";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Width = 520;
            Height = 270;

            var intro = new Label
            {
                Left = 24, Top = 22, Width = 456, Height = 66,
                Text = "未检测到 .NET 10 桌面运行时（Microsoft.WindowsDesktop.App 10.x）。\r\n" +
                       "QMScript 需要该运行时才能启动。安装包已随绿色版一同提供，点击下方按钮即可打开安装界面。",
                Font = new System.Drawing.Font("Microsoft YaHei", 10f)
            };
            Controls.Add(intro);

            var tip = new Label
            {
                Left = 24, Top = 104, Width = 456, Height = 44,
                Text = "安装步骤：运行安装包 → 点击“安装” → 接受协议 → 等待完成 → 重新双击本程序。",
                ForeColor = System.Drawing.Color.DimGray,
                Font = new System.Drawing.Font("Microsoft YaHei", 9f)
            };
            Controls.Add(tip);

            string installer = RuntimeDetector.FindInstaller();
            var install = new Button
            {
                Left = 24, Top = 170, Width = 210, Height = 38,
                Text = installer == null ? "打开运行时下载页面" : "安装 .NET 10 运行时",
                Font = new System.Drawing.Font("Microsoft YaHei", 10f)
            };
            install.Click += Install_Click;
            Controls.Add(install);

            var quit = new Button
            {
                Left = 250, Top = 170, Width = 110, Height = 38,
                Text = "退出",
                Font = new System.Drawing.Font("Microsoft YaHei", 10f)
            };
            quit.Click += (s, e) => Close();
            Controls.Add(quit);

            var note = new Label
            {
                Left = 24, Top = 222, Width = 456, Height = 22,
                Text = installer == null
                    ? "当前发布包不含运行时安装包，请从微软官网下载并安装 .NET 10 Desktop Runtime (x64)。"
                    : "安装包位置：" + installer,
                ForeColor = System.Drawing.Color.DimGray,
                Font = new System.Drawing.Font("Microsoft YaHei", 8f)
            };
            Controls.Add(note);
        }

        private void Install_Click(object sender, EventArgs e)
        {
            string installer = RuntimeDetector.FindInstaller();
            if (installer == null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://dotnet.microsoft.com/download/dotnet/10.0")
                    {
                        UseShellExecute = true
                    });
                    MessageBox.Show("已打开 .NET 10 下载页面。请下载并安装 Desktop Runtime (x64)，安装完成后重新双击 QMScript.exe。",
                        "QMScript", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("打开下载页面失败：" + ex.Message + "\r\n请手动访问 https://dotnet.microsoft.com/download/dotnet/10.0",
                        "QMScript", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }

            try
            {
                var psi = new ProcessStartInfo(installer)
                {
                    WorkingDirectory = Path.GetDirectoryName(installer),
                    Verb = "runas",
                    UseShellExecute = true
                };
                Process.Start(psi);
                MessageBox.Show("已打开 .NET 10 运行时安装界面。\r\n安装完成后请重新双击本程序启动 QMScript。",
                    "QMScript", MessageBoxButtons.OK, MessageBoxIcon.Information);

                // 安装完成后，若运行时已就绪则直接启动主程序
                if (RuntimeDetector.HasWindowsDesktop10())
                {
                    Close();
                    string root = AppDomain.CurrentDomain.BaseDirectory;
                    string exe = Path.Combine(root, "App", "QMScript.App.exe");
                    if (File.Exists(exe))
                    {
                        var appPsi = new ProcessStartInfo(exe)
                        {
                            WorkingDirectory = Path.GetDirectoryName(exe),
                            UseShellExecute = true
                        };
                        if (_args.Length > 0)
                            appPsi.Arguments = string.Join(" ", _args.Select(a => "\"" + a.Replace("\"", "\\\"") + "\""));
                        Process.Start(appPsi);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动运行时安装包失败：" + ex.Message + "\r\n请手动进入 RuntimeSetup 目录运行安装包。",
                    "QMScript", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
