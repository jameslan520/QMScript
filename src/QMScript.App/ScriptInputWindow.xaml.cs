using System.Windows;

namespace QMScript.App;

/// <summary>脚本运行时输入弹窗。返回 null 表示用户取消。</summary>
public partial class ScriptInputWindow : Window
{
    public string? ResultValue { get; private set; }

    public ScriptInputWindow(string title, string prompt, string defaultValue)
    {
        InitializeComponent();
        Title = string.IsNullOrWhiteSpace(title) ? "脚本输入" : title;
        PromptText.Text = prompt;
        InputBox.Text = defaultValue ?? "";
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ResultValue = InputBox.Text;
        DialogResult = true;
        Close();
    }
}
