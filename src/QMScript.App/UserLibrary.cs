using System.IO;
using System.Text;
using System.Text.Json;

namespace QMScript.App;

/// <summary>
/// 用户库独立存储：常用文本片段与自定义代码模板各自保存为单独的 JSON 文件，
/// 避免大量内容撑大 settings.json。首次运行（独立文件不存在）时自动从旧 settings.json
/// 迁移一次，并把旧字段清空后回写 settings.json，保证升级不丢数据且设置文件不再膨胀。
/// </summary>
public static class UserLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static void EnsureDir(string path) => Directory.CreateDirectory(Path.GetDirectoryName(path)!);

    private static string ReadIfExists(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : ""; }
        catch { return ""; }
    }

    private static void Write(string path, string json)
    {
        EnsureDir(path);
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    // ---------- 常用文本片段 ----------

    public static SnippetBundle LoadSnippets()
    {
        var path = AppPaths.TextSnippetsPath;
        if (File.Exists(path))
        {
            var text = ReadIfExists(path);
            if (SnippetBundle.TryParse(text, out var bundle) && bundle != null) return bundle;
            // 文件存在但损坏：返回空库，不用旧 settings 覆盖，避免误删用户已清空的库
            return new SnippetBundle();
        }

        // 首次运行：从旧 settings.json 迁移
        var settings = AppSettings.Load();
        var migrated = SnippetBundle.Create(settings.TextSnippetCategories, settings.TextSnippets);
        SaveSnippets(migrated);
        settings.TextSnippetCategories = new();
        settings.TextSnippets = new();
        settings.Save();
        return migrated;
    }

    public static void SaveSnippets(SnippetBundle bundle) => Write(AppPaths.TextSnippetsPath, bundle.ToJson());

    // ---------- 自定义代码模板 ----------

    public static CodeTemplateBundle LoadTemplates()
    {
        var path = AppPaths.CodeTemplatesPath;
        if (File.Exists(path))
        {
            var text = ReadIfExists(path);
            if (CodeTemplateBundle.TryParse(text, out var bundle) && bundle != null) return bundle;
            return new CodeTemplateBundle();
        }

        // 首次运行：从旧 settings.json 迁移
        var settings = AppSettings.Load();
        var migrated = CodeTemplateBundle.Create(settings.CodeTemplates);
        SaveTemplates(migrated);
        settings.CodeTemplates = new();
        settings.Save();
        return migrated;
    }

    public static void SaveTemplates(CodeTemplateBundle bundle) => Write(AppPaths.CodeTemplatesPath, bundle.ToJson());
}
