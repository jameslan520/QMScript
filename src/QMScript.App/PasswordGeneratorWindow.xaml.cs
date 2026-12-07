using System.Windows;
using QMScript.Core;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class PasswordGeneratorWindow : Window
{

    public PasswordGeneratorWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => Generate_Click(this, new RoutedEventArgs());
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(LengthBox.Text.Trim(), out int length))
        {
            MessageBox.Show("密码长度必须是数字。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        length = Math.Clamp(length, 4, 128);
        LengthBox.Text = length.ToString();

        if (!int.TryParse(CountBox.Text.Trim(), out int count))
        {
            MessageBox.Show("批量个数必须是数字。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        count = Math.Clamp(count, 1, 1000);
        CountBox.Text = count.ToString();

        PasswordCharKind kinds = 0;
        if (DigitsCheck.IsChecked == true) kinds |= PasswordCharKind.Digits;
        if (UpperCheck.IsChecked == true) kinds |= PasswordCharKind.Upper;
        if (LowerCheck.IsChecked == true) kinds |= PasswordCharKind.Lower;
        if (SpecialCheck.IsChecked == true) kinds |= PasswordCharKind.Special;
        if (CustomCheck.IsChecked == true) kinds |= PasswordCharKind.Custom;

        var options = new PasswordOptions
        {
            Kinds = kinds,
            CustomChars = CustomCharsBox.Text ?? "",
            Length = length,
            Count = count,
            ExcludeAmbiguous = ExcludeAmbiguousCheck.IsChecked == true,
            EnsureEachType = EnsureEachCheck.IsChecked == true
        };

        try
        {
            string[] passwords = PasswordGenerator.Generate(options, out int effectiveLength);
            ResultBox.Text = string.Join(Environment.NewLine, passwords);
            int typeCount = CountSelectedTypes(kinds, options.CustomChars);
            string note = effectiveLength != length
                ? $"已按字符类型数量把长度调整为 {effectiveLength}。"
                : "";
            string summary = count == 1
                ? $"已生成 {effectiveLength} 位密码，字符类型 {typeCount} 种。"
                : $"已生成 {count} 个 {effectiveLength} 位密码，字符类型 {typeCount} 种。";
            StatusText.Text = string.IsNullOrEmpty(note) ? summary : note + " " + summary;
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private static int CountSelectedTypes(PasswordCharKind kinds, string customChars)
    {
        int count = 0;
        if (kinds.HasFlag(PasswordCharKind.Digits)) count++;
        if (kinds.HasFlag(PasswordCharKind.Upper)) count++;
        if (kinds.HasFlag(PasswordCharKind.Lower)) count++;
        if (kinds.HasFlag(PasswordCharKind.Special)) count++;
        if (kinds.HasFlag(PasswordCharKind.Custom) && !string.IsNullOrEmpty(customChars)) count++;
        return count;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        string value = ResultBox.Text;
        if (value.Length == 0) { StatusText.Text = "请先生成密码。"; return; }
        try
        {
            System.Windows.Clipboard.SetText(value);
            int lineCount = value.Split('\n').Length;
            StatusText.Text = lineCount > 1
                ? $"已复制 {lineCount} 个密码到剪贴板。"
                : "密码已复制到剪贴板。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "复制失败：" + ex.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
