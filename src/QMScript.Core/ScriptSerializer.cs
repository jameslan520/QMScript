using System.Text.Json;
using System.Text.Json.Serialization;

namespace QMScript.Core;

public static class ScriptSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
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
