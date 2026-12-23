using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QMScript.Core;

public static class ScriptSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        // 不把中文等非 ASCII 字符转义成 \uXXXX，JSON 编辑区与磁盘文件都能直接阅读和修改
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ToJson(ScriptDocument document) => JsonSerializer.Serialize(document, Options);

    public static ScriptDocument? FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ScriptDocument>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static T? Clone<T>(T value)
    {
        if (value is null) return default;
        string json = JsonSerializer.Serialize(value, Options);
        return JsonSerializer.Deserialize<T>(json, Options);
    }
}
