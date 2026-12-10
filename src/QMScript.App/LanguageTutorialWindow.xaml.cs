using System.Windows;

namespace QMScript.App;

/// <summary>独立的 JavaScript / C# 编程语言基础教程窗口（含 S7 地址示例）。</summary>
public partial class LanguageTutorialWindow : Window
{
    public LanguageTutorialWindow()
    {
        InitializeComponent();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
