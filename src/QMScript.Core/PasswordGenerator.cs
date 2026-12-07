using System.Security.Cryptography;

namespace QMScript.Core;

/// <summary>密码生成参数，供随机密码工具窗口与脚本命令共用。</summary>
public sealed class PasswordOptions
{
    public PasswordCharKind Kinds { get; init; } =
        PasswordCharKind.Digits | PasswordCharKind.Upper | PasswordCharKind.Lower;

    public string CustomChars { get; init; } = "";
    public int Length { get; init; } = 16;
    public int Count { get; init; } = 1;
    public bool ExcludeAmbiguous { get; init; }
    public bool EnsureEachType { get; init; } = true;
}

/// <summary>使用密码学安全随机数生成密码；工具窗口与脚本命令共用，避免行为不一致。</summary>
public static class PasswordGenerator
{
    public const string Digits = "0123456789";
    public const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    public const string Lower = "abcdefghijklmnopqrstuvwxyz";
    public const string Special = "!@#$%^&*()-_=+[]{};:,.?/\\|~";
    public const string Ambiguous = "0O1lI|";

    /// <summary>生成一批密码。effectiveLength 返回实际长度（可能因“每种类型至少一个”而自动加长）。</summary>
    public static string[] Generate(PasswordOptions options, out int effectiveLength)
    {
        ArgumentNullException.ThrowIfNull(options);

        effectiveLength = Math.Clamp(options.Length, 4, 128);
        int count = Math.Clamp(options.Count, 1, 1000);

        var pools = BuildPools(options);
        if (options.ExcludeAmbiguous)
        {
            for (int i = 0; i < pools.Count; i++)
                pools[i] = new string(pools[i].Where(c => !Ambiguous.Contains(c)).ToArray());
            pools = pools.Where(p => p.Length > 0).ToList();
            if (pools.Count == 0)
                throw new InvalidOperationException("排除易混淆字符后没有可用字符，请增加字符类型。");
        }

        if (options.EnsureEachType && pools.Count > effectiveLength)
            effectiveLength = pools.Count;

        var passwords = new string[count];
        for (int i = 0; i < count; i++)
            passwords[i] = GenerateOne(pools, effectiveLength, options.EnsureEachType);
        return passwords;
    }

    private static List<string> BuildPools(PasswordOptions options)
    {
        var pools = new List<string>();
        void Add(string chars)
        {
            string pool = new string(chars.Distinct().ToArray());
            if (pool.Length > 0) pools.Add(pool);
        }

        if (options.Kinds.HasFlag(PasswordCharKind.Digits)) Add(Digits);
        if (options.Kinds.HasFlag(PasswordCharKind.Upper)) Add(Upper);
        if (options.Kinds.HasFlag(PasswordCharKind.Lower)) Add(Lower);
        if (options.Kinds.HasFlag(PasswordCharKind.Special)) Add(Special);
        if (options.Kinds.HasFlag(PasswordCharKind.Custom)) Add(options.CustomChars ?? "");

        if (pools.Count == 0)
            throw new InvalidOperationException("没有可用的字符，请至少选择一种字符类型或填写自定义字符。");
        return pools;
    }

    private static string GenerateOne(IReadOnlyList<string> pools, int length, bool ensureEachType)
    {
        var chars = new List<char>(length);
        if (ensureEachType)
            foreach (string pool in pools) chars.Add(Pick(pool));

        string all = string.Concat(pools);
        while (chars.Count < length) chars.Add(Pick(all));

        // Fisher-Yates 洗牌，避免各类型字符位置固定
        for (int i = chars.Count - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars.ToArray());
    }

    private static char Pick(string chars) => chars[RandomNumberGenerator.GetInt32(chars.Length)];
}
