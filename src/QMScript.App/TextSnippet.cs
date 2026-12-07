using System.Text.Encodings.Web;
using System.Text.Json;

namespace QMScript.App;

/// <summary>用户保存的常用文本片段，按 Category 分类管理。</summary>
public sealed class TextSnippet
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Category { get; set; } = "常用";
    public string Name { get; set; } = "";
    public string Content { get; set; } = "";
}

/// <summary>
/// 文本片段库的可迁移格式：用于文件导出/导入，以及剪贴板明文复制。
/// JSON 为 UTF-8 明文，中文不转义，可直接用记事本查看和编辑。
/// </summary>
public sealed class SnippetBundle
{
    public int Version { get; set; } = 1;
    public List<string> Categories { get; set; } = new();
    public List<TextSnippet> Snippets { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static SnippetBundle Create(IEnumerable<string> categories, IEnumerable<TextSnippet> snippets) => new()
    {
        Version = 1,
        Categories = categories
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
        Snippets = snippets.Select(s => new TextSnippet
        {
            Id = s.Id,
            Category = s.Category,
            Name = s.Name,
            Content = s.Content
        }).ToList()
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>解析导出文本；缺失字段自动补默认值，并把片段所属分类补进分类列表。</summary>
    public static bool TryParse(string? text, out SnippetBundle? bundle)
    {
        bundle = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<SnippetBundle>(text, JsonOptions);
            if (parsed?.Snippets == null) return false;
            parsed.Categories ??= new List<string>();
            foreach (var snippet in parsed.Snippets)
            {
                if (string.IsNullOrWhiteSpace(snippet.Id)) snippet.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(snippet.Category)) snippet.Category = "常用";
                if (string.IsNullOrWhiteSpace(snippet.Name)) snippet.Name = "未命名片段";
                snippet.Content ??= "";
                if (!parsed.Categories.Contains(snippet.Category, StringComparer.OrdinalIgnoreCase))
                    parsed.Categories.Add(snippet.Category);
            }
            if (!parsed.Categories.Contains("常用", StringComparer.OrdinalIgnoreCase))
                parsed.Categories.Insert(0, "常用");
            bundle = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
