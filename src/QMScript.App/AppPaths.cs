using System.IO;

namespace QMScript.App;

/// <summary>
/// 数据存储路径。程序目录下存在 portable 标记文件时启用绿色/便携模式：
/// 脚本与设置都放在程序目录的 Data 文件夹，随压缩包一起复制，不写入本机 AppData。
/// </summary>
public static class AppPaths
{
    private static readonly string AppDataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QMScript");

    /// <summary>
    /// 从程序目录逐级向上查找 portable 标记，支持主程序放在 App 子目录的绿色版布局。
    /// </summary>
    private static string? FindPortableRoot()
    {
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "portable"))) return dir.FullName;
                dir = dir.Parent;
            }
        }
        catch { /* 忽略路径异常 */ }
        return null;
    }

    public static bool IsPortable => FindPortableRoot() != null;

    private static string DataRoot => FindPortableRoot() is string root
        ? Path.Combine(root, "Data")
        : AppDataRoot;

    /// <summary>数据根目录（绿色版为程序目录 Data，安装版为 %AppData%\QMScript）。</summary>
    public static string DataDir => DataRoot;

    public static string ScriptsDir => Path.Combine(DataRoot, "Scripts");

    /// <summary>截图保存目录（绿色版随程序，安装版在 AppData）。</summary>
    public static string ScreenshotsDir => Path.Combine(DataRoot, "Screenshots");

    /// <summary>屏幕录制 GIF 保存目录（与 SnowAir 的 Data/Recordings 对应）。</summary>
    public static string RecordingsDir => Path.Combine(DataRoot, "Recordings");

    /// <summary>HTTP 文件服务器默认共享目录。</summary>
    public static string SharedDir => Path.Combine(DataRoot, "Share");

    public static string SettingsPath => Path.Combine(DataRoot, "settings.json");

    /// <summary>常用文本片段独立存储文件（明文 JSON，避免大量内容撑大 settings.json）。</summary>
    public static string TextSnippetsPath => Path.Combine(DataRoot, "TextSnippets.json");

    /// <summary>自定义代码模板独立存储文件（明文 JSON）。</summary>
    public static string CodeTemplatesPath => Path.Combine(DataRoot, "CodeTemplates.json");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(ScriptsDir);
        Directory.CreateDirectory(ScreenshotsDir);
        Directory.CreateDirectory(RecordingsDir);
        Directory.CreateDirectory(SharedDir);
    }
}
