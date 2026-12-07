namespace QMScript.App;

/// <summary>脚本列表中显式显示的分组标题行，空分组也会保留。</summary>
public sealed class ScriptGroupHeader
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
    public bool IsExpanded { get; set; } = true;
}
