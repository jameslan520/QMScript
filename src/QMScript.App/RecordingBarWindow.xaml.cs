using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace QMScript.App;

public partial class RecordingBarWindow : Window
{
    private readonly DispatcherTimer _timer;
    private readonly DateTime _start = DateTime.Now;
    public event Action? StopRequested;

    public RecordingBarWindow()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) =>
        {
            var ts = DateTime.Now - _start;
            InfoText.Text = $"{ts:mm\\:ss} · 点“停止”完成";
        };
        _timer.Start();
        Loaded += (_, _) =>
        {
            // 放到屏幕右上角
            var area = System.Windows.SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 20;
            Top = area.Top + 20;
        };
        Closing += (_, _) => _timer.Stop();
    }

    public void UpdateInfo(string text) => InfoText.Text = text;

    private void Bar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopRequested?.Invoke();
        DialogResult = true;
        Close();
    }
}
