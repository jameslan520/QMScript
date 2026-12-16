using System.Security.Cryptography;

namespace QMScript.Core;

/// <summary>“指定字符个数”作用的目标字符池。</summary>
public enum PasswordCountTarget
{
    /// <summary>内置特殊字符池（!@#$…）。</summary>
    Special = 0,
    /// <summary>自定义字符池。</summary>
    Custom = 1,
    /// <summary>内置特殊字符 + 自定义字符合并为一个池（混合）。</summary>
    Mixed = 2
}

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

    /// <summary>
    /// 指定每个密码中“恰好”包含的目标字符个数。0 表示不指定（由其它规则决定）。
    /// 目标池由 <see cref="CountTarget"/> 决定，可为内置特殊字符、自定义字符或两者混合。
    /// 超出密码长度时自动收敛到长度上限；目标池无可用字符时该值自动失效（不报错）。
    /// </summary>
    public int SpecialCount { get; init; }

    /// <summary><see cref="SpecialCount"/> 作用的字符池，默认内置特殊字符（保持向后兼容）。</summary>
    public PasswordCountTarget CountTarget { get; init; } = PasswordCountTarget.Special;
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

        var pools = BuildPools(options, out int specialPoolIndex, out int customPoolIndex);
        if (options.ExcludeAmbiguous)
        {
            for (int i = 0; i < pools.Count; i++)
                pools[i] = new string(pools[i].Where(c => !Ambiguous.Contains(c)).ToArray());
            // 去掉空池并同步修正两个目标池的索引
            var kept = new List<string>();
            int newSpecial = -1, newCustom = -1;
            for (int i = 0; i < pools.Count; i++)
            {
                if (pools[i].Length == 0) continue;
                if (i == specialPoolIndex) newSpecial = kept.Count;
                if (i == customPoolIndex) newCustom = kept.Count;
                kept.Add(pools[i]);
            }
            pools = kept;
            specialPoolIndex = newSpecial;
            customPoolIndex = newCustom;
            if (pools.Count == 0)
                throw new InvalidOperationException("排除易混淆字符后没有可用字符，请增加字符类型。");
        }

        // 目标池索引集合：由 CountTarget 决定“指定个数”作用于哪些池
        var targetIndices = new HashSet<int>();
        switch (options.CountTarget)
        {
            case PasswordCountTarget.Special:
                if (specialPoolIndex >= 0) targetIndices.Add(specialPoolIndex);
                break;
            case PasswordCountTarget.Custom:
                if (customPoolIndex >= 0) targetIndices.Add(customPoolIndex);
                break;
            case PasswordCountTarget.Mixed:
                if (specialPoolIndex >= 0) targetIndices.Add(specialPoolIndex);
                if (customPoolIndex >= 0) targetIndices.Add(customPoolIndex);
                break;
        }

        // 指定个数：目标池无可用字符时自动失效（宽容处理，不报错）
        int targetCount = Math.Clamp(options.SpecialCount, 0, 128);
        if (targetIndices.Count == 0) targetCount = 0;
        if (targetCount > effectiveLength) targetCount = effectiveLength;

        // “每种类型至少一个”与“指定目标字符个数”共同决定最小长度
        if (options.EnsureEachType)
        {
            // 非目标池各保底 1 个，目标池整体保底 targetCount 个（为 0 时目标池也各保底 1 个）
            int baseline = targetCount > 0
                ? pools.Count - targetIndices.Count + targetCount
                : pools.Count;
            if (baseline > effectiveLength) effectiveLength = baseline;
        }

        string targetPool = string.Concat(pools.Where((_, i) => targetIndices.Contains(i)));
        var passwords = new string[count];
        for (int i = 0; i < count; i++)
            passwords[i] = GenerateOne(pools, effectiveLength, options.EnsureEachType, targetIndices, targetPool, targetCount);
        return passwords;
    }

    private static List<string> BuildPools(PasswordOptions options, out int specialPoolIndex, out int customPoolIndex)
    {
        var pools = new List<string>();
        int specialIndex = -1, customIndex = -1;
        void Add(string chars, bool isSpecial = false, bool isCustom = false)
        {
            string pool = new string(chars.Distinct().ToArray());
            if (pool.Length > 0)
            {
                if (isSpecial) specialIndex = pools.Count;
                if (isCustom) customIndex = pools.Count;
                pools.Add(pool);
            }
        }

        if (options.Kinds.HasFlag(PasswordCharKind.Digits)) Add(Digits);
        if (options.Kinds.HasFlag(PasswordCharKind.Upper)) Add(Upper);
        if (options.Kinds.HasFlag(PasswordCharKind.Lower)) Add(Lower);
        if (options.Kinds.HasFlag(PasswordCharKind.Special)) Add(Special, isSpecial: true);
        if (options.Kinds.HasFlag(PasswordCharKind.Custom)) Add(options.CustomChars ?? "", isCustom: true);

        if (pools.Count == 0)
            throw new InvalidOperationException("没有可用的字符，请至少选择一种字符类型或填写自定义字符。");
        specialPoolIndex = specialIndex;
        customPoolIndex = customIndex;
        return pools;
    }

    private static string GenerateOne(IReadOnlyList<string> pools, int length, bool ensureEachType,
        IReadOnlySet<int> targetIndices, string targetPool, int targetCount)
    {
        var chars = new List<char>(length);
        if (ensureEachType)
        {
            bool targetPlaced = false;
            for (int p = 0; p < pools.Count; p++)
            {
                if (targetIndices.Contains(p))
                {
                    if (targetCount <= 0)
                        chars.Add(Pick(pools[p])); // 未指定个数：目标池也各保底 1 个
                    else if (!targetPlaced)
                    {
                        for (int k = 0; k < targetCount; k++) chars.Add(Pick(targetPool));
                        targetPlaced = true;
                    }
                    // 其余目标池索引跳过，避免重复保底
                }
                else
                {
                    chars.Add(Pick(pools[p])); // 非目标池保底 1 个
                }
            }
        }
        else if (targetCount > 0)
        {
            for (int k = 0; k < targetCount; k++) chars.Add(Pick(targetPool));
        }

        // 填充剩余字符：指定个数时只从非目标池取，保证“恰好 targetCount 个目标字符”
        string fillPool;
        if (targetCount > 0)
        {
            fillPool = string.Concat(pools.Where((_, idx) => !targetIndices.Contains(idx)));
            if (fillPool.Length == 0) fillPool = targetPool; // 全部都是目标池时的兜底
        }
        else
        {
            fillPool = string.Concat(pools);
        }
        while (chars.Count < length) chars.Add(Pick(fillPool));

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
