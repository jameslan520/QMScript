using System.IO;
using System.Text.Json;

namespace QMScript.App;

public sealed class AppSettings
{
    public string RecordHotkey { get; set; } = "Ctrl+Alt+Shift+R";
    public string RunHotkey { get; set; } = "Ctrl+Alt+Shift+S";
    public string StopHotkey { get; set; } = "Ctrl+Alt+Shift+Q";
    public string MeasureHotkey { get; set; } = "Ctrl+Alt+Shift+M";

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
