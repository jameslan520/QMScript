using System.Windows;
using System.Windows.Controls;
using QMScript.Core;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

public partial class PasswordGeneratorWindow : Window
{
    private readonly AppSettings _settings;

    public PasswordGeneratorWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // 回填上次记住的自定义字符
            CustomCharsBox.Text = _settings.PasswordCustomChars ?? "";

            // 初始化日期格式预设
            foreach (var (_, format) in RandomDateTimeGenerator.Presets)
                DateFormatCombo.Items.Add(format);
            DateFormatCombo.SelectedIndex = 0;
            StartDatePicker.SelectedDate = new DateTime(2000, 1, 1);
            EndDatePicker.SelectedDate = new DateTime(2030, 12, 31);
            Generate_Click(this, new RoutedEventArgs());
        };
        // 关闭时记住自定义字符，下次打开自动回填
        Closing += (_, _) =>
        {
            _settings.PasswordCustomChars = CustomCharsBox.Text ?? "";
            _settings.Save();
        };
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

        // 目标字符池：特殊 / 自定义 / 混合
        string targetTag = (CountTargetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Special";
        PasswordCountTarget countTarget = targetTag switch
        {
            "Custom" => PasswordCountTarget.Custom,
            "Mixed" => PasswordCountTarget.Mixed,
            _ => PasswordCountTarget.Special
        };

        bool wantSpecialCount = SpecialCountCheck.IsChecked == true;
        string customChars = CustomCharsBox.Text ?? "";
        if (wantSpecialCount)
        {
            bool needSpecial = countTarget is PasswordCountTarget.Special or PasswordCountTarget.Mixed;
            bool needCustom = countTarget is PasswordCountTarget.Custom or PasswordCountTarget.Mixed;
            if (needSpecial && !kinds.HasFlag(PasswordCharKind.Special))
            {
                MessageBox.Show("目标包含“特殊字符”，请先在“字符类型”里勾选“特殊字符”。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (needCustom && (!kinds.HasFlag(PasswordCharKind.Custom) || string.IsNullOrEmpty(customChars)))
            {
                MessageBox.Show("目标包含“自定义字符”，请先勾选“自定义字符”并在输入框填写字符。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        var options = new PasswordOptions
        {
            Kinds = kinds,
            CustomChars = customChars,
            Length = length,
            Count = count,
            ExcludeAmbiguous = ExcludeAmbiguousCheck.IsChecked == true,
            EnsureEachType = EnsureEachCheck.IsChecked == true,
            SpecialCount = wantSpecialCount && int.TryParse(SpecialCountBox.Text.Trim(), out int sc) ? Math.Clamp(sc, 0, 128) : 0,
            CountTarget = countTarget
        };

        try
        {
            string[] passwords = PasswordGenerator.Generate(options, out int effectiveLength);
            ResultBox.Text = string.Join(Environment.NewLine, passwords);
            int typeCount = CountSelectedTypes(kinds, options.CustomChars);
            string note = effectiveLength != length
                ? $"已按字符类型数量把长度调整为 {effectiveLength}。"
                : "";
            string targetName = options.CountTarget switch
            {
                PasswordCountTarget.Custom => "自定义字符",
                PasswordCountTarget.Mixed => "特殊+自定义字符",
                _ => "特殊字符"
            };
            string specialNote = options.SpecialCount > 0 ? $"，每个含 {options.SpecialCount} 个{targetName}" : "";
            string summary = count == 1
                ? $"已生成 {effectiveLength} 位密码，字符类型 {typeCount} 种{specialNote}。"
                : $"已生成 {count} 个 {effectiveLength} 位密码，字符类型 {typeCount} 种{specialNote}。";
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

    private void GenerateDate_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(DateCountBox.Text.Trim(), out int count))
        {
            StatusText.Text = "批量个数必须是数字。";
            return;
        }
        DateTime start = StartDatePicker.SelectedDate ?? new DateTime(2000, 1, 1);
        DateTime end = EndDatePicker.SelectedDate ?? new DateTime(2030, 12, 31);
        if (end < start) (start, end) = (end, start);

        string format = DateFormatCombo.Text?.Trim() ?? "";
        var options = new RandomDateTimeOptions
        {
            StartDate = start,
            EndDate = end,
            IncludeTime = IncludeTimeCheck.IsChecked == true,
            Format = format,
            Count = Math.Clamp(count, 1, 1000),
            AllowDuplicate = AllowDupCheck.IsChecked == true
        };
        try
        {
            string[] values = RandomDateTimeGenerator.Generate(options);
            DateResultBox.Text = string.Join(Environment.NewLine, values);
            StatusText.Text = $"已生成 {values.Length} 个随机日期时间（{start:yyyy-MM-dd} 至 {end:yyyy-MM-dd}）。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "生成失败：" + ex.Message;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        bool isPasswordTab = MainTab.SelectedIndex == 0;
        string value = isPasswordTab ? ResultBox.Text : DateResultBox.Text;
        string what = isPasswordTab ? "密码" : "日期时间";
        if (value.Length == 0) { StatusText.Text = $"请先生成{what}。"; return; }
        try
        {
            System.Windows.Clipboard.SetText(value);
            int lineCount = value.Split('\n').Length;
            StatusText.Text = lineCount > 1
                ? $"已复制 {lineCount} 个{what}到剪贴板。"
                : $"{what}已复制到剪贴板。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "复制失败：" + ex.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
