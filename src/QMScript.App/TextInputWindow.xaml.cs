using System.Windows;

namespace QMScript.App;

public partial class TextInputWindow : Window
{
    public string InputText => InputBox.Text;

    public TextInputWindow(string prompt)
    {
        InitializeComponent();
        PromptText.Text = prompt;
        Loaded += (_, _) => InputBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
