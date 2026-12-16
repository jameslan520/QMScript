using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QMScript.Core;

/// <summary>
/// 结构化变量工具：列表/数组/字典以 JSON 文本形式存入普通字符串变量表，
/// 通过 DataPath 语法（如 rows[0].name）从中提取元素，保持与现有变量系统完全兼容。
/// </summary>
public static class DataValues
{
    private static readonly Regex PathPart = new(@"([A-Za-z_][A-Za-z0-9_]*)|\[\s*(\d+)\s*\]", RegexOptions.Compiled);

    /// <summary>把分隔文本拆成 JSON 数组字符串。元素为字符串或数字。</summary>
    public static string BuildList(IEnumerable<string> items, DataElementType elementType)
    {
        var values = new List<JsonElement>();
        foreach (var item in items)
        {
            if (elementType == DataElementType.Number &&
                double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                values.Add(JsonSerializer.SerializeToElement(number));
            }
            else
            {
                values.Add(JsonSerializer.SerializeToElement(item));
            }
        }
        return JsonSerializer.Serialize(values);
    }

    /// <summary>解析 CSV 文本，返回每行字段列表（支持引号包裹与 "" 转义）。</summary>
    public static List<List<string>> ParseCsv(string text, string delimiter, bool skipEmptyRows, int maxRows)
    {
        char sep = NormalizeDelimiter(delimiter);
        var rows = new List<List<string>>();
        var current = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        void FinishField()
        {
            current.Add(field.ToString());
            field.Clear();
        }
        void FinishRow()
        {
            FinishField();
            if (!skipEmptyRows || current.Any(f => f.Length > 0)) rows.Add(current);
            current = new List<string>();
            if (maxRows > 0 && rows.Count >= maxRows) inQuotes = false;
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else
            {
                if (c == '"' && field.Length == 0) inQuotes = true;
                else if (c == sep) FinishField();
                else if (c == '\n') { if (field.Length > 0 && field[^1] == '\r') field.Length--; FinishRow(); }
                else field.Append(c);
            }
            if (maxRows > 0 && rows.Count >= maxRows && !inQuotes) break;
        }
        if (field.Length > 0 || current.Count > 0) FinishRow();
        return rows;
    }

    /// <summary>把 CSV 行转换为二维数组或字典列表的 JSON 字符串。</summary>
    public static string CsvToJson(List<List<string>> rows, CsvOutputKind kind, bool hasHeader)
    {
        if (kind == CsvOutputKind.Array2D)
        {
            var array = rows.Select(r => r.Select(v => JsonSerializer.SerializeToElement(v)).ToArray()).ToArray();
            return JsonSerializer.Serialize(array);
        }

        var list = new List<Dictionary<string, string>>();
        if (rows.Count == 0) return "[]";
        List<string> headers = hasHeader ? rows[0] : Enumerable.Range(1, rows[0].Count).Select(i => "列" + i).ToList();
        int start = hasHeader ? 1 : 0;
        for (int i = start; i < rows.Count; i++)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < headers.Count; c++)
            {
                string key = string.IsNullOrWhiteSpace(headers[c]) ? "列" + (c + 1) : headers[c];
                string value = c < rows[i].Count ? rows[i][c] : "";
                dict[key] = value;
            }
            list.Add(dict);
        }
        return JsonSerializer.Serialize(list);
    }

    /// <summary>按路径从 JSON 文本中提取值，返回 null 表示未找到。</summary>
    public static string? GetByPath(string? json, string? path)
    {
        if (string.IsNullOrEmpty(json)) return null;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch { return null; }

        using (doc)
        {
            JsonElement current = doc.RootElement;
            if (string.IsNullOrWhiteSpace(path)) return ElementToText(current);

            foreach (var part in ParsePath(path!))
            {
                if (part.IsIndex)
                {
                    if (current.ValueKind != JsonValueKind.Array) return null;
                    if (part.Index < 0 || part.Index >= current.GetArrayLength()) return null;
                    current = current[part.Index];
                }
                else
                {
                    if (current.ValueKind != JsonValueKind.Object) return null;
                    if (!current.TryGetProperty(part.Name!, out current)) return null;
                }
            }
            return ElementToText(current);
        }
    }

    /// <summary>
    /// 取 JSON 数据在指定路径处的元素个数：数组返回长度，对象返回属性数，标量返回 1。
    /// path 用法同 GetByPath（如留空取根、rows[0].items）。返回 -1 表示数据无效或路径不存在。
    /// </summary>
    public static int GetLength(string? json, string? path)
    {
        if (string.IsNullOrEmpty(json)) return -1;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch { return -1; }

        using (doc)
        {
            JsonElement current = doc.RootElement;
            if (!string.IsNullOrWhiteSpace(path))
            {
                foreach (var part in ParsePath(path!))
                {
                    if (part.IsIndex)
                    {
                        if (current.ValueKind != JsonValueKind.Array) return -1;
                        if (part.Index < 0 || part.Index >= current.GetArrayLength()) return -1;
                        current = current[part.Index];
                    }
                    else
                    {
                        if (current.ValueKind != JsonValueKind.Object) return -1;
                        if (!current.TryGetProperty(part.Name!, out current)) return -1;
                    }
                }
            }
            return current.ValueKind switch
            {
                JsonValueKind.Array => current.GetArrayLength(),
                JsonValueKind.Object => current.EnumerateObject().Count(),
                JsonValueKind.Undefined or JsonValueKind.Null => 0,
                _ => 1
            };
        }
    }

    /// <summary>解析路径（如 rows[0].name 或 1,2），返回键名或索引序列。</summary>
    public static List<PathSegment> ParsePath(string path)
    {
        var result = new List<PathSegment>();
        string text = (path ?? "").Trim();
        if (text.Length == 0) return result;

        // 逗号分隔的纯索引（如 1,2）按多级索引处理
        if (Regex.IsMatch(text, @"^\s*\d+\s*,\s*\d+(\s*,\s*\d+)*\s*$"))
        {
            foreach (var piece in text.Split(','))
                result.Add(new PathSegment(true, null, int.Parse(piece.Trim(), CultureInfo.InvariantCulture)));
            return result;
        }

        // 去掉根变量名：rows[0].name -> [0].name；dict.key -> .key
        var first = PathPart.Match(text);
        if (first.Success && first.Index == 0 && !text.StartsWith("["))
            text = text[first.Length..];

        foreach (Match match in PathPart.Matches(text))
        {
            if (match.Groups[2].Success)
                result.Add(new PathSegment(true, null, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)));
            else
                result.Add(new PathSegment(false, match.Groups[1].Value, 0));
        }
        return result;
    }

    public readonly record struct PathSegment(bool IsIndex, string? Name, int Index);

    private static string ElementToText(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "",
        _ => element.GetRawText()
    };

    private static char NormalizeDelimiter(string delimiter)
    {
        string d = (delimiter ?? "").Trim();
        if (d.Length == 0) return ',';
        if (d == "\\t" || d == "\t") return '\t';
        return d[0];
    }
}
