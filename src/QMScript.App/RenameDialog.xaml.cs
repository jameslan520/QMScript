using System.Windows;

namespace QMScript.App;

public partial class RenameDialog : Window
{
    public string ScriptName { get; private set; } = "";

    public RenameDialog(string current)
    {
        InitializeComponent();
        NameBox.Text = current;
        NameBox.SelectAll();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ScriptName = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(ScriptName))
        {
            System.Windows.MessageBox.Show("名称不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
        Close();
    }
}
