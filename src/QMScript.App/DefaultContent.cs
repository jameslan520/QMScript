using System.IO;
using System.Reflection;

namespace QMScript.App;

/// <summary>
/// 内置默认内容：示例脚本、使用说明文本、默认热键。
/// 这些内容在编译时嵌入程序集，"一键恢复默认设置"不依赖外部文件即可恢复。
/// </summary>
public static class DefaultContent
{
    private const string ExamplesPrefix = "QMScript.Examples.";
    private const string UsageResource = "QMScript.UsageText";

    /// <summary>内置示例脚本（文件名 → JSON 文本）。</summary>
    public static IReadOnlyDictionary<string, string> GetExampleScripts()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(ExamplesPrefix, StringComparison.Ordinal)) continue;
                string fileName = name[ExamplesPrefix.Length..];
                if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                using var stream = asm.GetManifestResourceStream(name);
                if (stream == null) continue;
                using var reader = new StreamReader(stream);
                result[fileName] = reader.ReadToEnd();
            }
        }
        catch { }
        return result;
    }

    /// <summary>内置使用说明文本；读取失败时返回简要提示。</summary>
    public static string GetUsageText()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(UsageResource);
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
        }
        catch { }
        return "QMScript 使用说明：菜单“帮助 → 使用帮助”查看完整帮助。";
    }
}
