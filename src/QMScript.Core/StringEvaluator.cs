using System.Text.RegularExpressions;

namespace QMScript.Core;

/// <summary>
/// 字符串拼接求值器。把模板中的 {{变量}} 替换为变量当前值，与字面文本拼接。
/// 支持路径语法：{{list[0]}}、{{rows[1].name}}、{{dict.key}}。
/// 变量值转字符串时默认自动去除尾部空白字符（空格、制表符、换行等），
/// 可通过 trimValues 关闭。
/// </summary>
public static class StringEvaluator
{
    private static readonly Regex VariablePattern = new(@"\{\{\s*([^{}]+?)\s*\}\}", RegexOptions.Compiled);

    /// <summary>把模板中的 {{变量}} / {{变量[路径]}} 替换为变量值并与字面文本拼接。</summary>
    /// <param name="template">拼接模板，字面文本与 {{变量}} 可任意混合</param>
    /// <param name="resolveVariable">变量名（可能含路径）到值的解析函数</param>
    /// <param name="trimValues">是否自动去除变量值尾部空白，默认开启</param>
    public static string Concat(string? template, Func<string, string> resolveVariable, bool trimValues = true)
    {
        if (string.IsNullOrEmpty(template)) return "";
        return VariablePattern.Replace(template, match =>
        {
            string name = match.Groups[1].Value.Trim();
            string value = resolveVariable(name) ?? "";
            return trimValues ? value.TrimEnd() : value;
        });
    }
}
