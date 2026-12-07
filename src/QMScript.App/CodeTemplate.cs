using System.Text.Encodings.Web;
using System.Text.Json;

namespace QMScript.App;

/// <summary>用户自定义代码模板。Language 为“全部”时在 JavaScript / C# 编辑器中都显示。</summary>
public sealed class CodeTemplate
{
    public string Name { get; set; } = "";
    public string Language { get; set; } = "全部";
    public string Content { get; set; } = "";
}

/// <summary>
/// 代码模板库的可迁移格式：既是独立存储文件的格式，也用于文件/剪贴板导出导入。
/// JSON 为 UTF-8 明文、中文不转义，可直接用记事本查看编辑。
/// </summary>
public sealed class CodeTemplateBundle
{
    public int Version { get; set; } = 1;
    public List<CodeTemplate> Templates { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static CodeTemplateBundle Create(IEnumerable<CodeTemplate> templates) => new()
    {
        Version = 1,
        Templates = templates.Select(t => new CodeTemplate
        {
            Name = t.Name ?? "",
            Language = string.IsNullOrWhiteSpace(t.Language) ? "全部" : t.Language,
            Content = t.Content ?? ""
        }).ToList()
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>解析导出文本；缺失字段自动补默认值。</summary>
    public static bool TryParse(string? text, out CodeTemplateBundle? bundle)
    {
        bundle = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<CodeTemplateBundle>(text, JsonOptions);
            if (parsed?.Templates == null) return false;
            foreach (var t in parsed.Templates)
            {
                t.Name ??= "";
                t.Language = string.IsNullOrWhiteSpace(t.Language) ? "全部" : t.Language;
                t.Content ??= "";
            }
            bundle = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
