using QMScript.Core;

namespace QMScript.App;

/// <summary>把独立文件保存的文本片段暴露给脚本引擎。用委托读取，管理窗口修改后立即生效。</summary>
public sealed class TextSnippetProvider : ITextSnippetProvider
{
    private readonly Func<IReadOnlyList<TextSnippet>> _getSnippets;

    public TextSnippetProvider(Func<IReadOnlyList<TextSnippet>> getSnippets) => _getSnippets = getSnippets;

    public string? Resolve(string id, string name)
    {
        IReadOnlyList<TextSnippet> snippets;
        try { snippets = _getSnippets() ?? new List<TextSnippet>(); }
        catch { return null; }

        if (!string.IsNullOrWhiteSpace(id))
        {
            var byId = snippets.FirstOrDefault(s =>
                string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId.Content ?? "";
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            var byName = snippets.FirstOrDefault(s =>
                string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName.Content ?? "";
        }

        return null;
    }
}
