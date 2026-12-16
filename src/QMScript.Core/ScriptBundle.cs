using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QMScript.Core;

/// <summary>
/// 脚本库的可迁移格式：用于批量导出/导入多个脚本及分组。
/// JSON 为 UTF-8 明文，中文不转义，可直接用记事本查看和编辑。
/// 一个文件即可携带多个脚本，便于备份、迁移或分享给他人。
/// </summary>
public sealed class ScriptBundle
{
    public int Version { get; set; } = 1;
    public List<string> Groups { get; set; } = new();
    public List<ScriptDocument> Scripts { get; set; } = new();

    // 必须与 ScriptSerializer.Options 对齐（尤其 JsonStringEnumConverter），
    // 否则 ScriptCommand 的多态子类型与枚举属性会反序列化失败。
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static ScriptBundle Create(IEnumerable<string> groups, IEnumerable<ScriptDocument> scripts) => new()
    {
        Version = 1,
        Groups = groups
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
        Scripts = scripts.Select(s => new ScriptDocument
        {
            Name = s.Name,
            Group = s.Group,
            IsSelected = s.IsSelected,
            RepeatCount = s.RepeatCount,
            Commands = s.Commands
        }).ToList()
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>
    /// 解析导出文本；缺失字段自动补默认值，并把脚本所属分组补进 Groups。
    /// </summary>
    public static bool TryParse(string? text, out ScriptBundle? bundle)
    {
        bundle = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<ScriptBundle>(text, JsonOptions);
            // 无参构造会让 Scripts 初始化为空表，故必须要求至少 1 个脚本，
            // 否则任意 JSON（如 {"foo":1}）都会被误判为有效脚本库。
            if (parsed?.Scripts == null || parsed.Scripts.Count == 0) return false;
            parsed.Groups ??= new List<string>();
            foreach (var script in parsed.Scripts)
            {
                if (string.IsNullOrWhiteSpace(script.Name)) script.Name = "未命名脚本";
                if (string.IsNullOrWhiteSpace(script.Group)) script.Group = "未分组";
                script.Commands ??= new List<ScriptCommand>();
                if (script.RepeatCount < 1) script.RepeatCount = 1;
                if (!parsed.Groups.Contains(script.Group, StringComparer.OrdinalIgnoreCase))
                    parsed.Groups.Add(script.Group);
            }
            if (!parsed.Groups.Contains("未分组", StringComparer.OrdinalIgnoreCase))
                parsed.Groups.Insert(0, "未分组");
            bundle = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
