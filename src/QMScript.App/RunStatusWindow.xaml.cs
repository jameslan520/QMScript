using System.Windows;
using System.Windows.Threading;

namespace QMScript.App;

public partial class RunStatusWindow : Window
{
    private readonly Action _stop;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _pulseTimer;
    private readonly DateTime _started = DateTime.Now;
    private string _detail = "";

    public RunStatusWindow(Action stop)
    {
        InitializeComponent();
        _stop = stop;
        var area = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea
                   ?? System.Windows.Forms.SystemInformation.VirtualScreen;
        Left = area.Right - Width - 16;
        Top = area.Bottom - Height - 16;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => RefreshText();
        _timer.Start();
        _pulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pulseTimer.Tick += (_, _) => Pulse.Opacity = Pulse.Opacity > 0.5 ? 0.25 : 1.0;
        _pulseTimer.Start();
        Closed += (_, _) => { _timer.Stop(); _pulseTimer.Stop(); };
    }

    public void Update(string scriptName, int executed, int round, int totalRounds)
    {
        Dispatcher.Invoke(() =>
        {
            TitleText.Text = round == 0 ? $"准备运行：{scriptName}" : $"运行中：{scriptName}";
            _detail = totalRounds <= 1
                ? $"已执行 {executed} 步 · 用时 {Elapsed}"
                : $"第 {round}/{totalRounds} 轮 · 已执行 {executed} 步 · 用时 {Elapsed}";
            RefreshText();
        });
    }

    private string Elapsed
    {
        get
        {
            var span = DateTime.Now - _started;
            return $"{span.TotalSeconds:0.0}s";
        }
    }

    private void RefreshText() => DetailText.Text = _detail + (string.IsNullOrEmpty(_detail) ? "" : " · 运行中");

    private void StopButton_Click(object sender, RoutedEventArgs e) => _stop();
}
