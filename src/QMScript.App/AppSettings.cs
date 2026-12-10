using System.IO;
using System.Text.Json;

namespace QMScript.App;

public sealed class AppSettings
{
    public string RecordHotkey { get; set; } = "Ctrl+Alt+Shift+R";
    public string RunHotkey { get; set; } = "Ctrl+Alt+Shift+S";
    public string StopHotkey { get; set; } = "Ctrl+Alt+Shift+Q";
    public string MeasureHotkey { get; set; } = "Ctrl+Alt+Shift+M";
    public string ColorHotkey { get; set; } = "Ctrl+Alt+Shift+C";
    public string ShowWindowHotkey { get; set; } = "Ctrl+Alt+Shift+W";

    /// <summary>是否在独立子进程中运行脚本（脚本卡死不拖垮界面）。默认开启；关闭则回退到进程内执行。</summary>
    public bool UseChildProcessRunner { get; set; } = true;
    /// <summary>是否定期压缩托管堆（含 LOH），降低长时间常驻后的内存占用。默认开启。</summary>
    public bool PeriodicGcCompact { get; set; } = true;
    /// <summary>GC 压缩间隔（分钟）。默认 10 分钟。</summary>
    public int GcCompactIntervalMinutes { get; set; } = 10;

    public List<string> ScriptGroups { get; set; } = new();
    public List<CodeTemplate> CodeTemplates { get; set; } = new();
    public List<TextSnippet> TextSnippets { get; set; } = new();
    public List<string> TextSnippetCategories { get; set; } = new();

    private static string SettingsPath => AppPaths.SettingsPath;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (settings != null) return settings;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
