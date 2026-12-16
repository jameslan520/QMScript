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

    // ---- 截图 / 录屏 / 画布 / 贴图 / 图片编辑（默认值参考 SnowAir）----
    /// <summary>截图：全屏框选并进入标注。空字符串表示未绑定（禁用）。</summary>
    public string ScreenshotHotkey { get; set; } = "Ctrl+Alt+Shift+A";
    /// <summary>屏幕录制：区域录制为 GIF。</summary>
    public string VideoHotkey { get; set; } = "Ctrl+Alt+Shift+V";
    /// <summary>演示画布：全屏标注。</summary>
    public string CanvasHotkey { get; set; } = "Ctrl+Alt+Shift+D";
    /// <summary>贴图 / 贴屏：把图片或文本钉在屏幕上。</summary>
    public string PinHotkey { get; set; } = "Ctrl+Alt+Shift+P";
    /// <summary>图片编辑：打开图片进行标注 / 裁剪 / 格式转换。</summary>
    public string EditHotkey { get; set; } = "Ctrl+Alt+Shift+E";
    /// <summary>HTTP 文件服务器：在指定目录开启上传/下载服务。</summary>
    public string HttpServerHotkey { get; set; } = "Ctrl+Alt+Shift+H";

    /// <summary>截图 / 图片编辑窗口内：保存（默认 Ctrl+S）。</summary>
    public string ShotSaveKey { get; set; } = "Ctrl+S";
    /// <summary>截图 / 图片编辑窗口内：复制到剪贴板（默认 Enter）。</summary>
    public string ShotCopyKey { get; set; } = "Enter";
    /// <summary>截图 / 图片编辑窗口内：放弃并退出（默认 Esc）。</summary>
    public string ShotExitKey { get; set; } = "Esc";
    /// <summary>演示画布窗口内：退出标注（默认 Esc）。</summary>
    public string CanvasExitKey { get; set; } = "Esc";

    /// <summary>随机密码工具：上次输入的自定义字符，重新打开时自动回填。</summary>
    public string PasswordCustomChars { get; set; } = "";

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

    /// <summary>生成热键设置页所需的全部槽位（全局热键 + 工具内按键）。</summary>
    public List<HotkeySlot> GetHotkeySlots() => new()
    {
        new HotkeySlot { Id = 1,  Key = "record",     Label = "开始 / 停止录制", Value = RecordHotkey },
        new HotkeySlot { Id = 2,  Key = "run",        Label = "运行脚本",         Value = RunHotkey },
        new HotkeySlot { Id = 3,  Key = "stop",       Label = "紧急停止",         Value = StopHotkey },
        new HotkeySlot { Id = 4,  Key = "measure",    Label = "测距取点",         Value = MeasureHotkey },
        new HotkeySlot { Id = 5,  Key = "color",      Label = "屏幕取色",         Value = ColorHotkey },
        new HotkeySlot { Id = 6,  Key = "showwindow", Label = "显示主窗口",       Value = ShowWindowHotkey },
        new HotkeySlot { Id = 7,  Key = "screenshot", Label = "截图",             Value = ScreenshotHotkey, Group = "工具热键" },
        new HotkeySlot { Id = 8,  Key = "video",      Label = "屏幕录制",         Value = VideoHotkey,      Group = "工具热键" },
        new HotkeySlot { Id = 9,  Key = "canvas",     Label = "演示画布",         Value = CanvasHotkey,     Group = "工具热键" },
        new HotkeySlot { Id = 10, Key = "pin",        Label = "贴图 / 贴屏",      Value = PinHotkey,        Group = "工具热键" },
        new HotkeySlot { Id = 11, Key = "edit",       Label = "图片编辑",         Value = EditHotkey,       Group = "工具热键" },
        new HotkeySlot { Id = 12, Key = "httpserver", Label = "HTTP 文件服务器",  Value = HttpServerHotkey, Group = "工具热键" },
        new HotkeySlot { Id = 0,  Key = "shotsave",   Label = "截图内：保存",     Value = ShotSaveKey,  Group = "工具内按键" },
        new HotkeySlot { Id = 0,  Key = "shotcopy",   Label = "截图内：复制",     Value = ShotCopyKey,  Group = "工具内按键" },
        new HotkeySlot { Id = 0,  Key = "shotexit",   Label = "截图内：退出",     Value = ShotExitKey,  Group = "工具内按键" },
        new HotkeySlot { Id = 0,  Key = "canvasexit", Label = "画布内：退出",     Value = CanvasExitKey, Group = "工具内按键" },
    };

    /// <summary>把设置页槽位的值写回设置对象。</summary>
    public void ApplyHotkeySlots(IEnumerable<HotkeySlot> slots)
    {
        foreach (var s in slots)
        {
            string v = (s.Value ?? "").Trim();
            switch (s.Key)
            {
                case "record": RecordHotkey = v; break;
                case "run": RunHotkey = v; break;
                case "stop": StopHotkey = v; break;
                case "measure": MeasureHotkey = v; break;
                case "color": ColorHotkey = v; break;
                case "showwindow": ShowWindowHotkey = v; break;
                case "screenshot": ScreenshotHotkey = v; break;
                case "video": VideoHotkey = v; break;
                case "canvas": CanvasHotkey = v; break;
                case "pin": PinHotkey = v; break;
                case "edit": EditHotkey = v; break;
                case "httpserver": HttpServerHotkey = v; break;
                case "shotsave": ShotSaveKey = v; break;
                case "shotcopy": ShotCopyKey = v; break;
                case "shotexit": ShotExitKey = v; break;
                case "canvasexit": CanvasExitKey = v; break;
            }
        }
    }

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
