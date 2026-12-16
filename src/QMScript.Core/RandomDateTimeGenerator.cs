using System.Globalization;
using System.Security.Cryptography;

namespace QMScript.Core;

/// <summary>
/// 随机日期/时间生成参数，供随机密码工具窗口使用。
/// </summary>
public sealed class RandomDateTimeOptions
{
    /// <summary>起始日期（含），yyyy-MM-dd。</summary>
    public DateTime StartDate { get; set; } = new DateTime(2000, 1, 1);

    /// <summary>结束日期（含），yyyy-MM-dd。</summary>
    public DateTime EndDate { get; set; } = new DateTime(2030, 12, 31);

    /// <summary>是否包含随机“时分秒”。关闭时每个日期的时间部分为 00:00:00。</summary>
    public bool IncludeTime { get; set; } = true;

    /// <summary>
    /// 输出格式：自定义 .NET 日期格式字符串，如 yyyy-MM-dd、yyyyMMdd、yyyy-MM-dd HH:mm:ss。
    /// 留空使用默认格式（IncludeTime 时带时分秒，否则仅日期）。
    /// </summary>
    public string Format { get; set; } = "";

    /// <summary>生成个数，范围 1-1000。</summary>
    public int Count { get; set; } = 1;

    /// <summary>是否允许重复（关闭时结果尽量不重复，范围不足时仍可能重复）。</summary>
    public bool AllowDuplicate { get; set; } = true;
}

/// <summary>
/// 使用密码学安全随机数，在指定范围内生成随机日期时间字符串。
/// </summary>
public static class RandomDateTimeGenerator
{
    public const string DefaultDateFormat = "yyyy-MM-dd";
    public const string DefaultDateTimeFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>生成一批随机日期时间字符串。</summary>
    public static string[] Generate(RandomDateTimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        DateTime start = options.StartDate.Date;
        DateTime end = options.EndDate.Date;
        if (end < start) (start, end) = (end, start);

        int count = Math.Clamp(options.Count, 1, 1000);
        string format = string.IsNullOrWhiteSpace(options.Format)
            ? (options.IncludeTime ? DefaultDateTimeFormat : DefaultDateFormat)
            : options.Format!;

        long minTicks = start.Ticks;
        // 含结束日：若包含时间，上界为结束日 23:59:59.999...；否则为结束日整天起点
        long maxTicks = options.IncludeTime
            ? end.AddDays(1).Ticks - 1
            : end.Ticks;
        if (maxTicks < minTicks) maxTicks = minTicks;
        long span = maxTicks - minTicks + 1;

        var results = new string[count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string text;
            int guard = 0;
            do
            {
                // 两次 31 位随机组合成 62 位，覆盖大日期范围取模到 span
                long rand = ((long)RandomNumberGenerator.GetInt32(0, int.MaxValue) << 31)
                            | (uint)RandomNumberGenerator.GetInt32(0, int.MaxValue);
                long ticks = minTicks + (rand % span);
                DateTime value = new DateTime(ticks, DateTimeKind.Unspecified);
                text = value.ToString(format, CultureInfo.InvariantCulture);
                guard++;
            }
            while (!options.AllowDuplicate && seen.Contains(text) && guard < 100 && span > 1);
            seen.Add(text);
            results[i] = text;
        }
        return results;
    }

    /// <summary>常用日期格式预设（显示名 → 格式串）。</summary>
    public static (string Name, string Format)[] Presets => new[]
    {
        ("yyyy-MM-dd", "yyyy-MM-dd"),
        ("yyyy/MM/dd", "yyyy/MM/dd"),
        ("yyyyMMdd", "yyyyMMdd"),
        ("yyyy年MM月dd日", "yyyy年MM月dd日"),
        ("yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss"),
        ("yyyyMMddHHmmss", "yyyyMMddHHmmss"),
        ("MM/dd/yyyy", "MM/dd/yyyy"),
        ("dd-MM-yyyy", "dd-MM-yyyy"),
        ("yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm"),
        ("yyMMdd", "yyMMdd")
    };
}
