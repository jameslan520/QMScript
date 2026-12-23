namespace QMScript.App;

/// <summary>
/// 热键设置页中的一行。Id 为全局热键注册用的唯一编号（0 表示窗口内按键，不占用系统热键）；
/// Key 为设置项标识；Value 为当前组合键文本（空字符串 = 未绑定 / 禁用）。
/// </summary>
public sealed class HotkeySlot : System.ComponentModel.INotifyPropertyChanged
{
    public int Id { get; init; }
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Group { get; init; } = "全局热键";
    private string _value = "";
    public string Value
    {
        get => _value;
        set { if (_value != value) { _value = value; OnPropertyChanged(); } }
    }
    public bool IsGlobal => Id > 0;

    private bool _registerFailed;
    public bool RegisterFailed
    {
        get => _registerFailed;
        set { if (_registerFailed != value) { _registerFailed = value; OnPropertyChanged(); } }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}
