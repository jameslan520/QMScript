using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QMScript.Core;
using QMScript.Native;
using MessageBox = System.Windows.MessageBox;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Point = System.Windows.Point;
using SystemColors = System.Windows.SystemColors;
using TreeView = System.Windows.Controls.TreeView;
using TextBox = System.Windows.Controls.TextBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace QMScript.App;

public partial class MainWindow : Window, IRunProgress
{
    private const int HotkeyRecord = 1;
    private const int HotkeyRun = 2;
    private const int HotkeyStop = 3;
    private const int HotkeyMeasure = 4;
    private const int HotkeyColor = 5;
    private const int HotkeyShowWindow = 6;
    private const int HotkeyScreenshot = 7;
    private const int HotkeyVideo = 8;
    private const int HotkeyCanvas = 9;
    private const int HotkeyPin = 10;
    private const int HotkeyEdit = 11;
    private const int HotkeyHttpServer = 12;

    private readonly ObservableCollection<HotkeySlot> _hotkeySlots = new();

    private sealed class BranchTag
    {
        public string Branch { get; init; } = "";
        public string OwnerId { get; init; } = ""; // 所属 IfCommand 的 Id，用于保持展开状态
    }

    private sealed class DragPayload
    {
        public List<ScriptCommand> Commands { get; init; } = new();
    }

    private const string Ungrouped = "未分组";
    private const string ExampleGroup = "示例";
    private const string FilterAll = "全部";
    private const string FilterChecked = "已勾选";
    private const string FilterUnchecked = "未勾选";
    private readonly ObservableCollection<ScriptDocument> _scripts = new();
    // 每个脚本上次从磁盘载入或写入的规范 JSON 快照：既是增量写盘依据，
    // 也是判断“哪些脚本有未保存修改”的基准；编辑操作只改内存，不写盘。
    private readonly Dictionary<ScriptDocument, string> _lastSavedJson = new();
    private readonly ObservableCollection<object> _scriptRows = new();
    private readonly HashSet<string> _collapsedGroups = new(StringComparer.OrdinalIgnoreCase);
    // 命令树节点的展开状态（key = 命令 Id，If 分支用 "Id|Then"/"Id|Else"），RefreshTree 全量重建时保留
    private readonly HashSet<string> _expandedNodeIds = new(StringComparer.Ordinal);
    private bool _treeExpansionCaptured; // 捕获是否来自当前脚本（否则沿用默认全展开）
    private bool _syncingScriptList;
    private bool _syncingGroup;
    private bool _syncingFilter;
    private bool _syncingTemplate;
    private bool _syncingSnippet;
    private ScriptDocument? _contextTarget; // 右键菜单当前指向的脚本
    private readonly InputRecorder _recorder = new();
    private readonly IFocusLocator _focusLocator = new FocusLocator();
    private readonly AppSettings _settings = AppSettings.Load();
    private SnippetBundle _snippetBundle = UserLibrary.LoadSnippets();
    private CodeTemplateBundle _templateBundle = UserLibrary.LoadTemplates();
    private readonly string _scriptsDir;
    private readonly HashSet<ScriptCommand> _multiSelected = new();
    private ScriptCommand? _selectionAnchor;
    private List<ScriptCommand>? _commandClipboard;
    private Point _dragStart;
    private bool _dragging;
    private bool _dragSuppressed;
    private bool _syncingSelection;
    private RunStatusWindow? _statusWindow;
    private MouseMeasureWindow? _measureWindow;
    private ColorPickerWindow? _colorPicker;
    private WindowPickerWindow? _windowPicker;
    private PasswordGeneratorWindow? _passwordWindow;
    private HttpServerWindow? _httpServerWindow;
    private readonly WindowManager _windowManager = new();
    private readonly ScreenColorProbe _colorProbe = new();
    private readonly GridCellLocator _gridCellLocator = new();
    private readonly TextSnippetProvider _snippetProvider;
    private int _runIndex;
    private int _runTotal;
    private ScriptDocument? _current;
    private HotkeyManager? _hotkeys;
    private ForegroundTracker? _tracker;
    private NotifyIcon? _tray;
    private DispatcherTimer? _foregroundTimer;
    private DispatcherTimer? _gcTimer;
    private CancellationTokenSource? _runCts;
    private ScriptRunnerClient? _runnerClient;
    private bool _busy;
    private bool _suppressSync;
    private string _statusLog = "";
    private bool _exiting;

    public MainWindow()
    {
        InitializeComponent();
        _snippetProvider = new TextSnippetProvider(() => _snippetBundle.Snippets);
        ScriptGroupBox.SelectionChanged += ScriptGroupBox_SelectionChanged;
        GroupFilterBox.SelectionChanged += GroupFilterBox_SelectionChanged;
        InlineTemplateBox.SelectionChanged += InlineTemplateBox_SelectionChanged;
        SnippetPickerBox.SelectionChanged += SnippetPickerBox_SelectionChanged;
        // 初始尺寸不超过当前屏幕工作区，避免小屏幕上窗口内容被挤出可视范围
        var work = SystemParameters.WorkArea;
        double maxWidth = Math.Max(640, work.Width - 24);
        double maxHeight = Math.Max(480, work.Height - 24);
        MinWidth = Math.Min(MinWidth, maxWidth);
        MinHeight = Math.Min(MinHeight, maxHeight);
        Width = Math.Min(Width, maxWidth);
        Height = Math.Min(Height, maxHeight);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _scriptsDir = AppPaths.ScriptsDir;
        AppPaths.EnsureDirectories();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        LoadScripts();
    }

    private HelpWindow? _helpWindow;

    private void HelpMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_helpWindow == null || !_helpWindow.IsLoaded)
        {
            _helpWindow = new HelpWindow { Owner = this };
            _helpWindow.Closed += (_, _) => _helpWindow = null;
        }
        _helpWindow.Show();
        _helpWindow.Activate();
    }

    private LanguageTutorialWindow? _tutorialWindow;

    private void LanguageTutorialMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_tutorialWindow == null || !_tutorialWindow.IsLoaded)
        {
            _tutorialWindow = new LanguageTutorialWindow { Owner = this };
            _tutorialWindow.Closed += (_, _) => _tutorialWindow = null;
        }
        _tutorialWindow.Show();
        _tutorialWindow.Activate();
    }

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        // 版本号从程序集动态读取，避免与发布版本不一致；同时区分绿色版/安装版。
        var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        var versionText = ver != null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "未知";
        var edition = AppPaths.IsPortable ? "绿色便携版" : "安装版";
        MessageBox.Show(
            "键鼠精灵\n\n" +
            "Windows 平台宏 / 自动化工具：录制键盘鼠标、可视化编辑脚本、全局热键回放。\n\n" +
            $"版本：{versionText}  {edition}  win-x64\n" +
            "脚本与设置全程本地保存，不联网。",
            "关于键鼠精灵", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ScreenshotMenuItem_Click(object sender, RoutedEventArgs e) => StartScreenshot();
    private void VideoMenuItem_Click(object sender, RoutedEventArgs e) => ToggleScreenRecording();
    private void CanvasMenuItem_Click(object sender, RoutedEventArgs e) => StartDemoCanvas();
    private void PinMenuItem_Click(object sender, RoutedEventArgs e) => PinFromClipboard();
    private void ImageEditorMenuItem_Click(object sender, RoutedEventArgs e) => OpenImageEditor();
    private void HttpServerMenuItem_Click(object sender, RoutedEventArgs e) => OpenHttpServer();

    private void MeasureMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_measureWindow == null || !_measureWindow.IsVisible)
        {
            _measureWindow = new MouseMeasureWindow(_settings.MeasureHotkey) { Owner = this };
            _measureWindow.OffsetsReady += MeasureWindow_OffsetsReady;
            _measureWindow.Closed += (_, _) => _measureWindow = null;
            _measureWindow.Show();
        }
        else
        {
            _measureWindow.Activate();
        }
    }

    private void ColorPickerMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_colorPicker == null || !_colorPicker.IsVisible)
        {
            _colorPicker = new ColorPickerWindow(_settings.ColorHotkey) { Owner = this };
            _colorPicker.InsertRequested += ColorPicker_InsertRequested;
            _colorPicker.Closed += (_, _) => _colorPicker = null;
            _colorPicker.Show();
        }
        else
        {
            _colorPicker.Activate();
        }
    }

    private void WindowPickerMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_windowPicker == null || !_windowPicker.IsVisible)
        {
            _windowPicker = new WindowPickerWindow { Owner = this };
            _windowPicker.InsertRequested += WindowPicker_InsertRequested;
            _windowPicker.Closed += (_, _) => _windowPicker = null;
            _windowPicker.Show();
        }
        else
        {
            _windowPicker.Activate();
        }
    }

    private void PasswordGeneratorMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_passwordWindow == null || !_passwordWindow.IsVisible)
        {
            _passwordWindow = new PasswordGeneratorWindow(_settings) { Owner = this };
            _passwordWindow.Closed += (_, _) => _passwordWindow = null;
            _passwordWindow.Show();
        }
        else
        {
            _passwordWindow.Activate();
        }
    }

    private void OpenHttpServer()
    {
        if (_httpServerWindow == null || !_httpServerWindow.IsVisible)
        {
            _httpServerWindow = new HttpServerWindow { Owner = this };
            _httpServerWindow.Closed += (_, _) => _httpServerWindow = null;
            _httpServerWindow.Show();
        }
        else
        {
            _httpServerWindow.Activate();
        }
    }

    private void OpenDataDirMenuItem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dataDir = AppPaths.DataDir;
            Directory.CreateDirectory(dataDir);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{dataDir}\"",
                UseShellExecute = true
            });
            SetStatus($"已打开数据目录：{dataDir}");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"打开数据目录失败：{ex.Message}", "键鼠精灵",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => ExitFromTray();

    private void ColorPicker_InsertRequested(GetColorCommand command)
    {
        InsertCommandAtSelection(command);
        SetStatus($"已插入取色命令：{Describe(command)}");
    }

    private void WindowPicker_InsertRequested(WindowCommand command)
    {
        InsertCommandAtSelection(command);
        SetStatus($"已插入窗口操作命令：{Describe(command)}");
    }

    private void OpenOrCaptureMeasure()
    {
        if (_measureWindow == null || !_measureWindow.IsVisible)
        {
            MeasureMenuItem_Click(this, new RoutedEventArgs());
            SetStatus($"鼠标测距已打开；当前光标位置已记为起点，按 {_settings.MeasureHotkey} 记录终点。");
        }
        _measureWindow?.CapturePoint();
    }

    private void OpenOrCaptureColor()
    {
        if (_colorPicker == null || !_colorPicker.IsVisible)
        {
            ColorPickerMenuItem_Click(this, new RoutedEventArgs());
            SetStatus($"颜色拾取已打开；光标下的颜色已取样，按 {_settings.ColorHotkey} 可重新取样。");
        }
        _colorPicker?.Capture();
    }

    private void MeasureWindow_OffsetsReady(int dx, int dy)
    {
        InsertCommandAtSelection(new MouseCommand
        {
            Action = QMScript.Core.MouseAction.MoveRelative,
            OffsetX = dx,
            OffsetY = dy,
            Label = $"相对移动 ({dx},{dy})"
        });
        SetStatus($"已插入相对移动命令：ΔX={dx}，ΔY={dy}。");
    }

    /// <summary>
    /// 定期压缩托管堆（含大对象堆 LOH）。长时间常驻后，录制/编辑产生的大量临时对象
    /// 会让堆产生碎片并抬高工作集；压缩可回收碎片、把空闲页退还系统。脚本运行中跳过，
    /// 避免全阻塞式 GC 干扰脚本时序。
    /// </summary>
    private void SetupGcCompaction()
    {
        if (!_settings.PeriodicGcCompact) return;
        int minutes = Math.Clamp(_settings.GcCompactIntervalMinutes, 1, 240);
        _gcTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
        _gcTimer.Tick += (_, _) =>
        {
            if (_busy) return; // 脚本运行中不做全阻塞 GC
            try
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode =
                    System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                SetStatus("已执行定期内存整理（托管堆压缩）。");
            }
            catch { /* 整理失败不影响主流程 */ }
        };
        _gcTimer.Start();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        _tracker = new ForegroundTracker(hwnd);
        _hotkeys = new HotkeyManager(hwnd);
        _hotkeys.HotkeyPressed += OnHotkey;
        foreach (var slot in _settings.GetHotkeySlots()) _hotkeySlots.Add(slot);
        HotkeyItems.ItemsSource = _hotkeySlots;
        ApplyHotkeys();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

        _foregroundTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _foregroundTimer.Tick += (_, _) => _tracker.Refresh();
        _foregroundTimer.Start();

        SetupGcCompaction();

        SetupTray();
        if (ScriptList.Items.Count > 0) ScriptList.SelectedIndex = 0;
        SetStatus("就绪。选择脚本后按运行热键即可在当前窗口运行；菜单“帮助 → 使用帮助”可查看说明。");
    }

    private void SetupTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("显示 / 隐藏窗口", null, (_, _) => ToggleWindow());
        menu.Items.Add("开始 / 停止录制", null, (_, _) => ToggleRecord());
        menu.Items.Add("运行勾选脚本", null, (_, _) => _ = RunCheckedScriptsAsync());
        menu.Items.Add("紧急停止", null, (_, _) => StopRun());
        menu.Items.Add("-", null, null);
        menu.Items.Add("截图", null, (_, _) => Dispatcher.Invoke(StartScreenshot));
        menu.Items.Add("屏幕录制", null, (_, _) => Dispatcher.Invoke(ToggleScreenRecording));
        menu.Items.Add("演示画布", null, (_, _) => Dispatcher.Invoke(StartDemoCanvas));
        menu.Items.Add("贴图（剪贴板）", null, (_, _) => Dispatcher.Invoke(PinFromClipboard));
        menu.Items.Add("图片编辑", null, (_, _) => Dispatcher.Invoke(OpenImageEditor));
        menu.Items.Add("HTTP 文件服务器", null, (_, _) => Dispatcher.Invoke(OpenHttpServer));
        menu.Items.Add("-", null, null);
        menu.Items.Add("使用帮助", null, (_, _) => Dispatcher.Invoke(HelpMenuItem_Click, this, new RoutedEventArgs()));
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(ExitFromTray));
        _tray = new NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "键鼠精灵",
            Visible = true,
            ContextMenuStrip = menu
        };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(ToggleWindow);
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("QMScript.AppIcon");
            if (stream != null)
                return new System.Drawing.Icon(stream);
        }
        catch { /* 资源不可用时回退到程序图标 */ }

        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon != null) return icon;
            }
        }
        catch { /* 单文件进程可能不支持提取 */ }

        return SystemIcons.Application;
    }

    private void ApplyHotkeys(bool syncSlots = true)
    {
        if (_hotkeys == null) return;
        var combos = new Dictionary<int, string>
        {
            [HotkeyRecord] = _settings.RecordHotkey,
            [HotkeyRun] = _settings.RunHotkey,
            [HotkeyStop] = _settings.StopHotkey,
            [HotkeyMeasure] = _settings.MeasureHotkey,
            [HotkeyColor] = _settings.ColorHotkey,
            [HotkeyShowWindow] = _settings.ShowWindowHotkey,
            [HotkeyScreenshot] = _settings.ScreenshotHotkey,
            [HotkeyVideo] = _settings.VideoHotkey,
            [HotkeyCanvas] = _settings.CanvasHotkey,
            [HotkeyPin] = _settings.PinHotkey,
            [HotkeyEdit] = _settings.EditHotkey,
            [HotkeyHttpServer] = _settings.HttpServerHotkey
        };
        var failed = _hotkeys.RegisterAll(combos);
        if (syncSlots) RefreshHotkeySlotsFromSettings();
        HotkeyHintText.Text = BuildHotkeyHint();
        var failedIds = failed.Keys.ToHashSet();
        foreach (var slot in _hotkeySlots)
            slot.RegisterFailed = failedIds.Contains(slot.Id);
        HotkeyErrorText.Text = failed.Count > 0
            ? "以下热键注册失败，可能被其他软件占用：" + string.Join("、", failed.Values)
            : "";
        if (failed.Count > 0)
            SetStatus("以下热键注册失败，可能被其他软件占用：" + string.Join("、", failed.Values));
    }

    /// <summary>把设置值同步到热键设置页的数据源（不写回、不注册）。</summary>
    private void RefreshHotkeySlotsFromSettings()
    {
        foreach (var slot in _hotkeySlots)
        {
            string v = slot.Key switch
            {
                "record" => _settings.RecordHotkey,
                "run" => _settings.RunHotkey,
                "stop" => _settings.StopHotkey,
                "measure" => _settings.MeasureHotkey,
                "color" => _settings.ColorHotkey,
                "showwindow" => _settings.ShowWindowHotkey,
                "screenshot" => _settings.ScreenshotHotkey,
                "video" => _settings.VideoHotkey,
                "canvas" => _settings.CanvasHotkey,
                "pin" => _settings.PinHotkey,
                "edit" => _settings.EditHotkey,
                "httpserver" => _settings.HttpServerHotkey,
                "shotsave" => _settings.ShotSaveKey,
                "shotcopy" => _settings.ShotCopyKey,
                "shotexit" => _settings.ShotExitKey,
                "canvasexit" => _settings.CanvasExitKey,
                _ => slot.Value
            };
            slot.Value = v;
        }
    }

    private static string Desc(string combo) => string.IsNullOrWhiteSpace(combo) ? "未绑定" : combo;

    private string BuildHotkeyHint() =>
        $"录制 {Desc(_settings.RecordHotkey)} · 运行 {Desc(_settings.RunHotkey)} · 停止 {Desc(_settings.StopHotkey)} · " +
        $"测距 {Desc(_settings.MeasureHotkey)} · 取色 {Desc(_settings.ColorHotkey)} · 显示 {Desc(_settings.ShowWindowHotkey)} · " +
        $"截图 {Desc(_settings.ScreenshotHotkey)} · 录屏 {Desc(_settings.VideoHotkey)} · 画布 {Desc(_settings.CanvasHotkey)} · " +
        $"贴图 {Desc(_settings.PinHotkey)} · 编辑 {Desc(_settings.EditHotkey)} · 文件服务 {Desc(_settings.HttpServerHotkey)}";

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY)
        {
            _hotkeys?.HandleMessage(wParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case HotkeyRecord: ToggleRecord(); break;
            case HotkeyRun: _ = RunCheckedScriptsAsync(); break;
            case HotkeyStop: StopRun(); break;
            case HotkeyMeasure: OpenOrCaptureMeasure(); break;
            case HotkeyColor: OpenOrCaptureColor(); break;
            case HotkeyShowWindow: ShowMainWindow(); break;
            case HotkeyScreenshot: StartScreenshot(); break;
            case HotkeyVideo: ToggleScreenRecording(); break;
            case HotkeyCanvas: StartDemoCanvas(); break;
            case HotkeyPin: PinFromClipboard(); break;
            case HotkeyEdit: OpenImageEditor(); break;
            case HotkeyHttpServer: OpenHttpServer(); break;
        }
    }

    /// <summary>全局热键：把主窗口显示到前台（若隐藏到托盘或最小化则恢复）。</summary>
    private void ShowMainWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            _tracker?.Refresh();
        });
    }

    private void ToggleWindow()
    {
        if (IsVisible)
        {
            Hide();
            _tracker?.Refresh();
        }
        else
        {
            Show();
            Activate();
        }
    }

    private void ToggleRecord()
    {
        if (_recorder.IsRecording) StopRecording();
        else StartRecording();
    }

    private void StartRecording()
    {
        if (_busy || _recorder.IsRecording) return;
        _tracker?.EnsureTargetForeground();
        Hide();
        _recorder.Start();
        SetStatus($"录制中：在目标应用中操作，按 {_settings.RecordHotkey} 结束录制。");
    }

    private void StopRecording()
    {
        if (!_recorder.IsRecording) return;
        _recorder.MarkStop(_settings.RecordHotkey.Split('+', StringSplitOptions.TrimEntries));
        var document = _recorder.Stop();
        _scripts.Add(document);
        SaveScript(document);
        ScriptList.SelectedItem = document;
        Show();
        Activate();
        SetStatus($"录制完成：{document.Commands.Count} 条命令，已加入脚本列表。");
    }

    private void SyncCurrentRepeat()
    {
        if (_current == null) return;
        if (EditorTabs.SelectedIndex == 1) ApplyJson(false);
        if (!int.TryParse(RepeatCountBox.Text, out int repeat))
        {
            SetStatus("运行次数必须是整数。");
            return;
        }
        _current.RepeatCount = repeat;
    }

    private async Task RunCheckedScriptsAsync()
    {
        SyncCurrentRepeat();
        var checkedScripts = _scripts.Where(s => s.IsSelected).ToList();
        if (checkedScripts.Count == 0 && _current != null)
        {
            checkedScripts.Add(_current);
            SetStatus("未勾选脚本，改为运行当前选中脚本。");
        }
        await RunScriptsAsync(checkedScripts);
    }

    private async Task RunScriptAsync()
    {
        SyncCurrentRepeat();
        if (_current != null) await RunScriptsAsync(new[] { _current });
    }

    private async Task RunScriptsAsync(IReadOnlyList<ScriptDocument> scripts)
    {
        if (_busy) return;
        var runnable = scripts.Where(s => s.Commands.Count > 0).ToList();
        if (runnable.Count == 0)
        {
            SetStatus("没有可运行的脚本（脚本为空或未勾选）。");
            return;
        }

        _busy = true;
        _runTotal = runnable.Count;
        _runIndex = 0;
        _runCts = new CancellationTokenSource();
        _tracker?.EnsureTargetForeground();
        var target = _tracker?.GetTarget() ?? IntPtr.Zero;
        string title = target == IntPtr.Zero ? "未知窗口" : Win32.GetWindowTitle(target);
        SetStatus($"开始运行 {runnable.Count} 个脚本，目标窗口：{title}");
        Hide();
        _statusWindow = new RunStatusWindow(StopRun);
        _statusWindow.Show();
        // 锁定本次运行的目标窗口：弹窗期间以它为准恢复前台与焦点
        ScriptDialogFocus.BeginRun(target, this, _statusWindow);
        SetRunBadge(true, $"运行中 0/{_runTotal}");
        if (_tray != null)
        {
            _tray.Text = "键鼠精灵 运行中";
            _tray.Icon = LoadTrayIcon();
        }

        try
        {
            if (_settings.UseChildProcessRunner)
            {
                // 子进程模式：脚本在独立进程执行，卡死可直接 Kill，不拖垮界面
                SetStatus($"正在运行 {_runTotal} 个脚本（独立执行进程）…");
                _runnerClient = new ScriptRunnerClient();
                bool anyFailure = await _runnerClient.RunAsync(
                    runnable,
                    _snippetBundle.Snippets,
                    title,
                    msg => Dispatcher.Invoke(() => SetStatus(msg)),
                    (name, executed, round, total) => Dispatcher.Invoke(() =>
                    {
                        _statusWindow?.Update(name, executed, round, total);
                        if (_tray != null) _tray.Text = $"键鼠精灵 运行中：{name} · 第 {Math.Max(1, round)}/{total} 轮";
                    }),
                    (title, prompt, def) => Dispatcher.Invoke(() =>
                    {
                        // 不设 Owner：主窗口已隐藏，避免模态框关闭时被重新显示/置前；
                        // 关闭后的前台与焦点还原由 ScriptDialogFocus 统一处理。
                        return ScriptDialogFocus.Show(() =>
                        {
                            var dlg = new ScriptInputWindow(title, prompt, def);
                            dlg.ShowDialog();
                            return dlg.ResultValue;
                        });
                    }),
                    _runCts.Token).ConfigureAwait(true);
                SetStatus(anyFailure
                    ? $"全部 {_runTotal} 个脚本运行结束（部分脚本报告失败）。"
                    : $"全部 {_runTotal} 个脚本运行结束。");
            }
            else
            {
                // 进程内模式（可回退）：保留原有执行路径
                var probe = new AppEnvironmentProbe(_tracker!, this);
                var injector = new AppInputInjector(this);
                var logger = new TextLogger(AppendLog);
                foreach (var document in runnable)
                {
                    _runCts.Token.ThrowIfCancellationRequested();
                    _runIndex++;
                    SetRunBadge(true, $"运行中 {_runIndex}/{_runTotal}");
                    SetStatus($"正在运行：{document.Name}（{_runIndex}/{_runTotal}）");
                    var engine = new ScriptEngine(injector, probe, logger, this, focusLocator: _focusLocator, windowManager: _windowManager, colorProbe: _colorProbe, textSnippetProvider: _snippetProvider, gridCellLocator: _gridCellLocator, userInput: new AppUserInput(this));
                    var result = await engine.RunAsync(document, _runCts.Token).ConfigureAwait(true);
                    SetStatus($"脚本 {document.Name} 结束：{result.Message}；执行 {result.Executed} 步，用时 {result.ElapsedMs} ms。");
                }
                SetStatus($"全部 {_runTotal} 个脚本运行结束。");
            }
        }
        catch (OperationCanceledException)
        {
            SetStatus("运行已停止。");
        }
        finally
        {
            ScriptDialogFocus.EndRun();
            _statusWindow?.Close();
            _statusWindow = null;
            _runnerClient?.Stop();
            _runnerClient = null;
            _runCts.Dispose();
            _runCts = null;
            _busy = false;
            SetRunBadge(false, "");
            if (_tray != null)
            {
                _tray.Text = "键鼠精灵";
                _tray.Icon = LoadTrayIcon();
            }
            // 运行结束后不再显示 / 激活主窗口，保持目标应用的最后执行状态，
            // 避免抢走焦点破坏脚本执行结果。需要操作主窗口时可通过托盘图标或热键唤出。
        }
    }

    private void StopRun()
    {
        // 子进程模式下 CancellationToken 无法跨进程，必须直接 Kill 执行进程
        _runnerClient?.Stop();
        if (_runCts == null) return;
        _runCts.Cancel();
        SetStatus("已发出停止请求。");
    }

    public void Report(string scriptName, int executed, int round, int totalRounds)
    {
        Dispatcher.Invoke(() =>
        {
            _statusWindow?.Update(scriptName, executed, round, totalRounds);
            if (_tray != null) _tray.Text = $"键鼠精灵 运行中：{scriptName} · 第 {Math.Max(1, round)}/{totalRounds} 轮";
        });
    }

    private void SetRunBadge(bool running, string text)
    {
        RunBadge.Background = running ? System.Windows.Media.Brushes.OrangeRed : System.Windows.Media.Brushes.LightGray;
        RunBadgeText.Foreground = running ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.DimGray;
        RunBadgeText.Text = running ? text : "空闲";
    }

    private void AppendLog(string message) => Dispatcher.Invoke(() => SetStatus(message));

    private void SetStatus(string message)
    {
        _statusLog = message + "\n" + _statusLog;
        if (_statusLog.Split('\n').Length > 4)
            _statusLog = string.Join("\n", _statusLog.Split('\n').Take(4));
        StatusText.Text = _statusLog;
    }

    private void LoadScripts()
    {
        foreach (var file in Directory.GetFiles(_scriptsDir, "*.json"))
        {
            try
            {
                string json = File.ReadAllText(file);
                var doc = ScriptSerializer.FromJson(json);
                if (doc == null) continue;
                // 记录来源文件：文件名与显示名解耦，改名/删除始终围绕该真实文件
                doc.SourceFile = Path.GetFileName(file);
                // 旧版内置示例没有 group 字段，首次加载时归入“示例”分组（用户调整过的不覆盖）
                if (!json.Contains("\"group\"", StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileNameWithoutExtension(file).StartsWith("示例_", StringComparison.Ordinal))
                    doc.Group = ExampleGroup;
                _scripts.Add(doc);
                // 用“补 group 之后”的最终内容建立快照，避免启动时把历史文件重写一遍
                _lastSavedJson[doc] = ScriptSerializer.ToJson(doc);
            }
            catch { }
        }
        if (_scripts.Count == 0)
        {
            var defaultDoc = new ScriptDocument
            {
                Name = "示例：批量录入",
                Group = ExampleGroup,
                IsSelected = true,
                Commands = new List<ScriptCommand>
                {
                    new HotkeyCommand { Keys = new[] { "Ctrl", "A" }, Label = "全选当前输入框" },
                    new TextCommand { Value = "编号 ", Label = "输入前缀" },
                    new LoopCommand
                    {
                        Count = 3,
                        IndexVar = "i",
                        Label = "循环三次",
                        Body = new List<ScriptCommand>
                        {
                            new TextCommand { Value = "{{i}}" },
                            new KeyCommand { Key = "Tab" },
                            new DelayCommand { Ms = 100 }
                        }
                    }
                }
            };
            _scripts.Add(defaultDoc);
            SaveScript(defaultDoc);
        }
        RefreshGroupBox();
    }

    /// <summary>
    /// 从脚本目录增量加载外部新增的 .json 脚本（程序启动后手动放进目录的文件）。
    /// 按脚本名去重：内存中已存在的同名脚本不覆盖，避免丢失正在编辑的内容。
    /// </summary>
    private void RefreshScriptsFromDisk()
    {
        int added = 0;
        var known = new HashSet<string>(_scripts.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(_scriptsDir, "*.json"))
        {
            try
            {
                string json = File.ReadAllText(file);
                var doc = ScriptSerializer.FromJson(json);
                if (doc == null) continue;
                // 记录来源文件：刷新载入的脚本同样按真实文件身份管理
                doc.SourceFile = Path.GetFileName(file);
                if (string.IsNullOrWhiteSpace(doc.Name)) doc.Name = Path.GetFileNameWithoutExtension(file);
                if (known.Contains(doc.Name)) continue;
                if (!json.Contains("\"group\"", StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileNameWithoutExtension(file).StartsWith("示例_", StringComparison.Ordinal))
                    doc.Group = ExampleGroup;
                _scripts.Add(doc);
                _lastSavedJson[doc] = ScriptSerializer.ToJson(doc);
                known.Add(doc.Name);
                added++;
            }
            catch { }
        }
        RefreshGroupBox();
        RefreshScriptList();
        SetStatus(added > 0
            ? $"已从脚本目录载入 {added} 个新脚本。"
            : "脚本目录无新增文件（已存在的脚本不会被覆盖）。");
    }

    private void RefreshScriptsButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshScriptsFromDisk();
    }

    private static string SafeScriptFileName(string name)
    {
        string safe = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
        return (string.IsNullOrWhiteSpace(safe) ? "script" : safe) + ".json";
    }

    /// <summary>
    /// 返回脚本应写入的实际文件名：优先沿用加载时的来源文件（文件名与显示名解耦，
    /// 改名不会产生孤儿）；来源为空（新建/导入脚本）时按当前名字生成并记录。
    /// </summary>
    private string ResolveScriptFile(ScriptDocument script)
    {
        if (!string.IsNullOrWhiteSpace(script.SourceFile))
            return script.SourceFile!;
        string fileName = SafeScriptFileName(script.Name);
        // 真正的新脚本（来源为空）不应覆盖磁盘上任何已存在的文件，同名时追加序号
        string baseName = Path.GetFileNameWithoutExtension(fileName);
        int n = 1;
        while (File.Exists(Path.Combine(_scriptsDir, fileName)))
            fileName = $"{baseName}_{n++}.json";
        script.SourceFile = fileName;
        return fileName;
    }

    /// <summary>
    /// 只保存指定脚本，且仅当其序列化内容与上次载入/保存快照不同时才写盘。
    /// 新建、复制、重命名、导入等一次性文档操作调用本方法，避免连带保存其他脚本的未保存改动。
    /// 返回是否真正写盘。
    /// </summary>
    private bool SaveScript(ScriptDocument script)
    {
        string fileName = ResolveScriptFile(script);
        string json = ScriptSerializer.ToJson(script);
        if (_lastSavedJson.TryGetValue(script, out string? prev) &&
            string.Equals(prev, json, StringComparison.Ordinal) &&
            File.Exists(Path.Combine(_scriptsDir, fileName)))
            return false; // 内容未变且文件仍在 → 跳过写入
        File.WriteAllText(Path.Combine(_scriptsDir, fileName), json);
        _lastSavedJson[script] = json;
        return true;
    }

    /// <summary>保存所有内容相对快照已变化的脚本（用户点“保存”或确认保存时调用）。</summary>
    private int SaveScripts()
    {
        int count = 0;
        foreach (var script in _scripts)
            if (SaveScript(script)) count++;
        return count;
    }

    /// <summary>返回内容相对上次载入/保存快照已变化的脚本名列表。</summary>
    private List<string> DirtyScriptNames()
    {
        var names = new List<string>();
        foreach (var script in _scripts)
        {
            if (!_lastSavedJson.TryGetValue(script, out string? prev)) continue;
            string json = ScriptSerializer.ToJson(script);
            if (!string.Equals(prev, json, StringComparison.Ordinal))
                names.Add(script.Name);
        }
        return names;
    }

    /// <summary>
    /// 收起到托盘 / 退出前列出未保存的脚本并询问是否保存。
    /// 返回 false 表示取消本次收起/退出；选“否”时保留内存改动且不写盘。
    /// 不设 MessageBoxOwner：主窗口隐藏时避免把隐藏窗口重新显示出来。
    /// </summary>
    private bool ConfirmUnsavedScripts()
    {
        // 若 JSON 编辑区有尚未应用的文本，先应用到内存再判断脏状态（不写盘）
        if (EditorTabs.SelectedIndex == 1 && !ApplyJson(false))
        {
            MessageBox.Show("JSON 编辑区内容格式不正确，请修正后再收起或退出。",
                "无法应用 JSON", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        var dirty = DirtyScriptNames();
        if (dirty.Count == 0) return true;

        var text = new System.Text.StringBuilder();
        text.Append($"以下 {dirty.Count} 个脚本有未保存的修改：\n");
        for (int i = 0; i < dirty.Count; i++)
        {
            if (i >= 8)
            {
                text.Append($"  … 等共 {dirty.Count} 个\n");
                break;
            }
            text.Append($"  • {dirty[i]}\n");
        }
        text.Append("\n是否保存这些修改？\n是：保存后继续\n否：不保存，直接继续\n取消：返回程序");
        var answer = MessageBox.Show(text.ToString(), "有未保存的脚本",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes)
        {
            return true;
        }
        return answer == MessageBoxResult.No;
    }

    private void RefreshTree()
    {
        CaptureTreeExpansion();
        var keep = _multiSelected.Where(c => CommandExists(c)).ToList();
        CommandTree.Items.Clear();
        if (_current == null)
        {
            _multiSelected.Clear();
            return;
        }
        foreach (var command in _current.Commands) AddTreeItem(CommandTree.Items, command);
        _multiSelected.Clear();
        foreach (var command in keep) _multiSelected.Add(command);
        _selectionAnchor = keep.LastOrDefault();
        ApplySelectionVisual();
    }

    /// <summary>
    /// 重建命令树前记录所有展开节点的 Id，避免粘贴/删除/插入后循环块被折叠。
    /// 仅当树上现有节点仍属于当前脚本时才捕获（首次加载 / 切换脚本时列表为空或属于旧脚本，
    /// 此时不恢复、让节点按 XAML 默认全展开）。
    /// </summary>
    private void CaptureTreeExpansion()
    {
        _expandedNodeIds.Clear();
        _treeExpansionCaptured = false;
        if (_current == null || CommandTree.Items.Count == 0) return;

        // 树上第一个命令若不属于当前脚本，说明是切换脚本场景，跳过捕获
        var first = EnumerateTreeItems(CommandTree.Items)
            .Select(i => i.Tag).OfType<ScriptCommand>().FirstOrDefault();
        if (first == null || !FindListAndIndex(_current.Commands, first, out _, out _)) return;

        foreach (var item in EnumerateTreeItems(CommandTree.Items))
        {
            if (!item.IsExpanded) continue;
            if (item.Tag is ScriptCommand cmd)
                _expandedNodeIds.Add(cmd.Id);
            else if (item.Tag is BranchTag bt && !string.IsNullOrEmpty(bt.OwnerId))
                _expandedNodeIds.Add(bt.OwnerId + "|" + bt.Branch);
        }
        _treeExpansionCaptured = true;
    }

    private static IEnumerable<TreeViewItem> EnumerateTreeItems(ItemCollection items)
    {
        foreach (var obj in items)
        {
            if (obj is not TreeViewItem item) continue;
            yield return item;
            foreach (var child in EnumerateTreeItems(item.Items)) yield return child;
        }
    }

    private IEnumerable<TreeViewItem> CommandItems() =>
        EnumerateTreeItems(CommandTree.Items).Where(i => i.Tag is ScriptCommand);

    private TreeViewItem? FindItem(ScriptCommand command) =>
        CommandItems().FirstOrDefault(i => ReferenceEquals(i.Tag, command));

    private bool CommandExists(ScriptCommand command) =>
        _current != null && FindListAndIndex(_current.Commands, command, out _, out _);

    private void ApplySelectionVisual()
    {
        foreach (var item in CommandItems())
        {
            bool selected = _multiSelected.Contains((ScriptCommand)item.Tag!);
            item.Background = selected ? new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb(90, 38, 120, 216)) : System.Windows.Media.Brushes.Transparent;
            item.Foreground = selected ? System.Windows.Media.Brushes.White
                : SystemColors.ControlTextBrush;
        }
    }

    // 计算节点是否展开：有有效的捕获状态时精确恢复，否则默认全展开
    private bool NodeExpanded(string id) => !_treeExpansionCaptured || _expandedNodeIds.Contains(id);

    private void AddTreeItem(ItemCollection items, ScriptCommand command)
    {
        var item = new TreeViewItem { Header = Describe(command), Tag = command };
        item.IsExpanded = NodeExpanded(command.Id);
        items.Add(item);
        switch (command)
        {
            case LoopCommand loop:
                foreach (var child in loop.Body) AddTreeItem(item.Items, child);
                break;
            case IfCommand branch:
            {
                var thenNode = new TreeViewItem
                {
                    Header = "条件成立",
                    Tag = new BranchTag { Branch = "Then", OwnerId = branch.Id },
                    IsExpanded = NodeExpanded(branch.Id + "|Then")
                };
                foreach (var child in branch.Then) AddTreeItem(thenNode.Items, child);
                item.Items.Add(thenNode);
                var elseNode = new TreeViewItem
                {
                    Header = "条件不成立",
                    Tag = new BranchTag { Branch = "Else", OwnerId = branch.Id },
                    IsExpanded = NodeExpanded(branch.Id + "|Else")
                };
                foreach (var child in branch.Else) AddTreeItem(elseNode.Items, child);
                item.Items.Add(elseNode);
                break;
            }
        }
    }

    private bool _syncingCode;

    private void ShowProperties(object? target)
    {
        PropertyGrid.SelectedObject = target;
        SyncCodeEditor(target as ScriptBlockCommand, target as ExternalScriptCommand, updateVisibility: true);
        SyncSnippetPicker(target as TextSnippetCommand, updateVisibility: true);
    }

    private void SyncCodeEditor(ScriptBlockCommand? block, ExternalScriptCommand? external = null, bool updateVisibility = false)
    {
        _syncingCode = true;
        bool hasCode = block != null || external != null;
        if (updateVisibility)
            CodeEditorPanel.Visibility = hasCode ? Visibility.Visible : Visibility.Collapsed;

        string? code = block?.Code ?? external?.Code;
        string? vars = block?.InputVars ?? external?.InputVars;
        CodeEditorBox.Text = code ?? "";
        CodeVarsHint.Text = string.IsNullOrWhiteSpace(vars)
            ? "（无）"
            : string.Join("、", (vars ?? "").Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0));

        // 外部脚本预设选择行
        ExternalPresetPanel.Visibility = external == null ? Visibility.Collapsed : Visibility.Visible;
        if (external != null)
        {
            _syncingPreset = true;
            ExternalPresetBox.SelectedIndex = (int)external.Preset;
            _syncingPreset = false;
            var def = ExternalScriptPresets.Get(external.Preset);
            ExternalPresetHint.Text = def?.Hint ?? "自定义：解释器/编码/结果模式完全由属性面板控制。";
        }
        _syncingCode = false;
        RefreshInlineTemplates(block, external);
    }

    private bool _syncingPreset;

    private void ExternalPresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPreset || PropertyGrid.SelectedObject is not ExternalScriptCommand ext) return;
        if (ExternalPresetBox.SelectedIndex < 0) return;
        var preset = (ExternalScriptPreset)ExternalPresetBox.SelectedIndex;
        string oldCode = ext.Code ?? "";
        ExternalScriptPresets.ApplyTo(ext, preset);
        _syncingCode = true;
        CodeEditorBox.Text = ext.Code;
        _syncingCode = false;
        var def = ExternalScriptPresets.Get(preset);
        ExternalPresetHint.Text = def?.Hint ?? "自定义：解释器/编码/结果模式完全由属性面板控制。";
        foreach (var item in CommandItems())
            if (item.Tag is ScriptCommand c) item.Header = Describe(c);
        RefreshJson();
        PropertyGrid.Refresh();
        SetStatus(oldCode == ext.Code
            ? $"已切换外部脚本预设：{preset}"
            : $"已切换外部脚本预设：{preset}，示例代码已更新（可再修改）。");
    }

    private void RefreshInlineTemplates(ScriptBlockCommand? block, ExternalScriptCommand? external = null)
    {
        _syncingTemplate = true;
        string lang = external != null
            ? (external.Preset switch
            {
                ExternalScriptPreset.Python => "Python",
                ExternalScriptPreset.PowerShell => "PowerShell",
                ExternalScriptPreset.VBScript => "VBScript",
                ExternalScriptPreset.Batch => "Batch",
                _ => "全部"
            })
            : (block?.Language == ScriptLanguage.CSharp ? "C#" : "JavaScript");
        var items = new List<string> { "— 插入模板 —" };
        foreach (var template in _templateBundle.Templates)
        {
            if (string.IsNullOrWhiteSpace(template.Name)) continue;
            if (template.Language != "全部" && !string.Equals(template.Language, lang, StringComparison.OrdinalIgnoreCase)) continue;
            items.Add(template.Name);
        }
        InlineTemplateBox.ItemsSource = items;
        InlineTemplateBox.SelectedIndex = 0;
        _syncingTemplate = false;
    }

    private void InlineTemplateBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTemplate || InlineTemplateBox.SelectedItem is not string name || name.StartsWith("—")) return;
        var template = _templateBundle.Templates.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
        if (template == null) return;
        int caret = CodeEditorBox.CaretIndex;
        CodeEditorBox.Text = CodeEditorBox.Text.Insert(caret, template.Content);
        CodeEditorBox.CaretIndex = Math.Min(caret + template.Content.Length, CodeEditorBox.Text.Length);
        CodeEditorBox.Focus();
        _syncingTemplate = true;
        InlineTemplateBox.SelectedIndex = 0;
        _syncingTemplate = false;
        SetStatus($"已将自定义模板“{name}”插入到光标位置。");
    }

    private void ManageTemplatesButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new TemplateManagerWindow(_templateBundle.Templates) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        _templateBundle = CodeTemplateBundle.Create(dialog.Templates);
        UserLibrary.SaveTemplates(_templateBundle);
        RefreshInlineTemplates(PropertyGrid.SelectedObject as ScriptBlockCommand, PropertyGrid.SelectedObject as ExternalScriptCommand);
        SetStatus($"代码模板已保存到 {AppPaths.CodeTemplatesPath}（{dialog.Templates.Count} 个）。");
    }

    private void SyncSnippetPicker(TextSnippetCommand? snippet, bool updateVisibility = false)
    {
        _syncingSnippet = true;
        if (updateVisibility)
            SnippetPanel.Visibility = snippet == null ? Visibility.Collapsed : Visibility.Visible;

        SnippetPickerBox.Items.Clear();
        SnippetPickerBox.Items.Add(new ComboBoxItem { Content = "— 选择片段 —", Tag = null });
        if (snippet != null)
        {
            foreach (var item in _snippetBundle.Snippets
                         .OrderBy(s => s.Category, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                SnippetPickerBox.Items.Add(new ComboBoxItem
                {
                    Content = $"{item.Category}/{item.Name}",
                    Tag = item
                });
            }
        }

        TextSnippet? current = null;
        if (snippet != null)
        {
            current = _snippetBundle.Snippets.FirstOrDefault(s =>
                !string.IsNullOrWhiteSpace(snippet.SnippetId) &&
                string.Equals(s.Id, snippet.SnippetId, StringComparison.OrdinalIgnoreCase));
            current ??= _snippetBundle.Snippets.FirstOrDefault(s =>
                string.Equals(s.Name, snippet.SnippetName, StringComparison.OrdinalIgnoreCase));
        }
        ComboBoxItem? selected = SnippetPickerBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => i.Tag != null && ReferenceEquals(i.Tag, current));
        SnippetPickerBox.SelectedItem = selected ?? SnippetPickerBox.Items[0];
        _syncingSnippet = false;
    }

    private void SnippetPickerBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSnippet || SnippetPickerBox.SelectedItem is not ComboBoxItem item ||
            item.Tag is not TextSnippet snippet) return;
        if (PropertyGrid.SelectedObject is not TextSnippetCommand command) return;

        _syncingSnippet = true;
        command.SnippetId = snippet.Id;
        command.SnippetName = snippet.Name;
        command.Category = snippet.Category;
        command.FallbackText = snippet.Content ?? "";
        _syncingSnippet = false;

        foreach (var treeItem in CommandItems())
            if (treeItem.Tag is ScriptCommand c) treeItem.Header = Describe(c);
        RefreshJson();
        SetStatus($"已选择文本片段：{snippet.Category}/{snippet.Name}（内容已写入脚本快照）。");
    }

    private void RefreshSnippetPicker_Click(object sender, RoutedEventArgs e)
    {
        SyncSnippetPicker(PropertyGrid.SelectedObject as TextSnippetCommand);
        SetStatus("常用文本片段列表已刷新。");
    }

    private void ManageSnippetsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new TextSnippetManagerWindow(_snippetBundle.Snippets, _snippetBundle.Categories) { Owner = this };
        dialog.ShowDialog();
        // 管理窗口内每次修改都已即时写入独立文件；关闭后无论“确定/取消/X”都从文件重新加载，
        // 保证脚本引擎、属性下拉与磁盘内容完全一致，避免关闭方式不同导致的旧数据残留。
        _snippetBundle = UserLibrary.LoadSnippets();
        SyncSnippetPicker(PropertyGrid.SelectedObject as TextSnippetCommand);
        SetStatus($"常用文本片段库已同步（{_snippetBundle.Snippets.Count} 个片段，{_snippetBundle.Categories.Count} 个分类）：{AppPaths.TextSnippetsPath}");
    }

    // 属性面板里的修改不会自动通知 WPF 树和 JSON 文本，这里统一同步
    private void PropertyGrid_PropertyValueChanged(object? sender, System.Windows.Forms.PropertyValueChangedEventArgs e)
    {
        if (PropertyGrid.SelectedObject is not ScriptCommand command) return;
        foreach (var item in CommandItems())
        {
            if (item.Tag is ScriptCommand c) item.Header = Describe(c);
        }
        if (command is ScriptBlockCommand block) SyncCodeEditor(block);
        if (command is ExternalScriptCommand extCommand) SyncCodeEditor(null, extCommand);
        if (command is TextSnippetCommand snippet) SyncSnippetPicker(snippet);
        RefreshJson();
        string property = e.ChangedItem?.PropertyDescriptor?.Name ?? "属性";
        SetStatus($"已修改命令属性 {property}：{Describe(command)}");
    }

    private void CodeEditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingCode) return;
        if (PropertyGrid.SelectedObject is ScriptBlockCommand block)
        {
            block.Code = CodeEditorBox.Text;
            RefreshJson();
        }
        else if (PropertyGrid.SelectedObject is ExternalScriptCommand ext)
        {
            ext.Code = CodeEditorBox.Text;
            RefreshJson();
        }
    }

    private static string Describe(ScriptCommand command)
    {
        string detail = command switch
        {
            KeyCommand key => $"按键 {key.Key} ({key.Action})",
            HotkeyCommand hotkey => $"组合键 {string.Join("+", hotkey.Keys)}",
            TextCommand text => $"文本 \"{text.Value}\"",
            FocusMoveCommand focus => $"移到焦点({focus.Mode}) 偏移({focus.OffsetX},{focus.OffsetY})",
            GridCellClickCommand grid => $"表格焦点点击 [{grid.ClickButton}] 标题“{grid.TableTitle}”{(grid.ClickButton == GridClickButton.None ? "（仅移动）" : $" 点击前延时{grid.DelayBeforeClickMs}ms{(grid.DownUpDelayMs > 0 ? $" 按住{grid.DownUpDelayMs}ms" : "")}")}",
            MouseCommand mouse => mouse.Action switch
            {
                QMScript.Core.MouseAction.Move => $"鼠标移动到 ({mouse.X},{mouse.Y})",
                QMScript.Core.MouseAction.MoveRelative => $"鼠标相对移动 ({mouse.OffsetX},{mouse.OffsetY})",
                QMScript.Core.MouseAction.WheelUp or QMScript.Core.MouseAction.WheelDown => $"鼠标 {mouse.Action} x{mouse.WheelAmount}",
                QMScript.Core.MouseAction.LeftDown or QMScript.Core.MouseAction.RightDown or QMScript.Core.MouseAction.MiddleDown or QMScript.Core.MouseAction.LeftUp or QMScript.Core.MouseAction.RightUp or QMScript.Core.MouseAction.MiddleUp =>
                    (mouse.X != 0 || mouse.Y != 0) ? $"鼠标 {mouse.Action} @({mouse.X},{mouse.Y})" : $"鼠标 {mouse.Action}（当前位置）",
                _ => (mouse.DownUpDelayMs > 0)
                    ? ((mouse.X != 0 || mouse.Y != 0) ? $"鼠标 {mouse.Action} @({mouse.X},{mouse.Y}) 按住{mouse.DownUpDelayMs}ms" : $"鼠标 {mouse.Action}（当前位置）按住{mouse.DownUpDelayMs}ms")
                    : ((mouse.X != 0 || mouse.Y != 0) ? $"鼠标 {mouse.Action} @({mouse.X},{mouse.Y})" : $"鼠标 {mouse.Action}（当前位置）")
            },
            DelayCommand delay => $"延时 {delay.Ms} ms",
            LoopCommand loop => $"循环 {loop.Count} 次",
            IfCommand branch => $"判断 {branch.Condition}",
            SetVarCommand set => $"变量 {set.Name} = {set.Expression}",
            IncVarCommand inc => $"变量 {inc.Name} += {inc.Step}",
            DecVarCommand dec => $"变量 {dec.Name} -= {dec.Step}",
            ConcatCommand concat => $"字符串 {concat.Name} = \"{concat.Template}\"",
            ScriptBlockCommand block => $"脚本块({block.Language}) → {block.OutputVar}",
            ExternalScriptCommand ext => $"外部脚本({ext.Preset}) → {ext.OutputVar}",
            GotoCommand jump => $"跳转到 {jump.TargetLabel}",
            LabelCommand label => $"标签 {label.Name}",
            CaseCommand c => $"大小写 {c.Mode}（{c.Source}）→ {c.OutputVar}",
            BuildListCommand b => $"构建列表 {b.Name}（{(string.IsNullOrEmpty(b.Separator) ? "按行" : b.Separator)}）",
            ReadTextCommand r => $"读取文本 {r.FilePath} → {r.OutputVar}",
            ReadCsvCommand r => $"读取CSV {r.FilePath} → {r.OutputVar}（{r.OutputKind}）",
            GetItemCommand g => $"提取 {g.SourceVar}[{g.Path}] → {g.OutputVar}",
            CountCommand c => $"取长度 {c.SourceVar}{(string.IsNullOrEmpty(c.Path) ? "" : "[" + c.Path + "]")} → {c.OutputVar}",
            WindowCommand w => $"窗口 {w.Action}（{w.TargetKind}）",
            SequenceCommand s => $"序列 {s.Base} {s.Start} 步长{s.Step} → {s.OutputVar}" + (s.EndMode == SequenceEndMode.ByCount ? $" ×{s.Count}" : $" 至{s.EndValue}"),
            GetColorCommand g => $"取色 {(g.UseCursor ? "当前光标" : $"({g.X},{g.Y})")} [{g.Format}] → {g.OutputVar}",
            PasswordCommand p => $"密码 ×{p.Count} 长度{p.Length} [{p.CharKinds}] → {p.OutputVar}",
            TextSnippetCommand s => $"片段 {s.Category}/{s.SnippetName} [{s.Method}]",
            InputCommand input => $"输入→{input.OutputVar} 提示\"{InlineText(input.Prompt)}\" 默认\"{InlineText(input.DefaultValue)}\"",
            StopCommand => "停止",
            _ => command.GetType().Name
        };
        return string.IsNullOrWhiteSpace(command.Label) ? detail : $"{command.Label} · {detail}";
    }

    /// <summary>命令列表头部只能显示单行：把多行文本里的换行折成箭头标记。</summary>
    private static string InlineText(string? text) =>
        (text ?? "").Replace("\r\n", " ⏎ ").Replace('\r', ' ').Replace('\n', ' ');

    private void RefreshJson()
    {
        if (_suppressSync) return;
        JsonEditor.Text = _current == null ? "" : ScriptSerializer.ToJson(_current);
    }

    private bool ApplyJson(bool notify = true)
    {
        if (_current == null) return true;
        var parsed = ScriptSerializer.FromJson(JsonEditor.Text);
        if (parsed == null)
        {
            if (notify) MessageBox.Show("JSON 格式不正确，请检查后重试。", "无法应用", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        _suppressSync = true;
        try
        {
            _current.Name = parsed.Name;
            _current.Commands = parsed.Commands;
            RefreshTree();
        }
        finally { _suppressSync = false; }
        if (notify) SetStatus("文本编辑内容已应用到当前脚本。");
        return true;
    }

    private ScriptCommand CreateCommand() => CommandKindBox.SelectedIndex switch
    {
        0 => new KeyCommand(),
        1 => new HotkeyCommand(),
        2 => new TextCommand(),
        3 => new MouseCommand(),
        4 => new FocusMoveCommand(),
        5 => new DelayCommand(),
        6 => new LoopCommand(),
        7 => new IfCommand(),
        8 => new SetVarCommand(),
        9 => new IncVarCommand(),
        10 => new DecVarCommand(),
        11 => new ConcatCommand(),
        12 => new ScriptBlockCommand(),
        13 => new GotoCommand(),
        14 => new LabelCommand(),
        15 => new CaseCommand(),
        16 => new BuildListCommand(),
        17 => new ReadTextCommand(),
        18 => new ReadCsvCommand(),
        19 => new GetItemCommand(),
        20 => new CountCommand(),
        21 => new WindowCommand(),
        22 => new SequenceCommand(),
        23 => new GetColorCommand(),
        24 => new PasswordCommand(),
        25 => new TextSnippetCommand(),
        26 => new GridCellClickCommand(),
        27 => new InputCommand(),
        28 => new ExternalScriptCommand(),
        29 => new StopCommand(),
        _ => new StopCommand()
    };

    private ScriptCommand? PrimaryCommand() => CommandTree.SelectedItem is TreeViewItem item
        ? item.Tag as ScriptCommand : null;

    private List<ScriptCommand> SelectedCommands()
    {
        if (_multiSelected.Count > 0) return _multiSelected.ToList();
        var primary = PrimaryCommand();
        return primary == null ? new List<ScriptCommand>() : new List<ScriptCommand> { primary };
    }

    private void SelectSingle(ScriptCommand command)
    {
        _multiSelected.Clear();
        _multiSelected.Add(command);
        _selectionAnchor = command;
        ApplySelectionVisual();
        var item = FindItem(command);
        if (item != null)
        {
            _syncingSelection = true;
            item.IsSelected = true;
            _syncingSelection = false;
        }
        ShowProperties(command);
    }

    private List<ScriptCommand> TargetList()
    {
        if (_current == null) return new List<ScriptCommand>();
        if (CommandTree.SelectedItem is TreeViewItem item)
        {
            if (item.Tag is LoopCommand loop) return loop.Body;
            if (item.Tag is IfCommand branch) return branch.Then;
        }
        return _current.Commands;
    }

    private void AddCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var command = CreateCommand();
        TargetList().Add(command);
        RefreshTree();
        RefreshJson();
        SelectSingle(command);
    }

    private void InsertCommandButton_Click(object sender, RoutedEventArgs e)
    {
        InsertCommandAtSelection(CreateCommand());
    }

    private void InsertCommandAtSelection(ScriptCommand command)
    {
        if (_current == null) return;
        var anchor = PrimaryCommand();
        List<ScriptCommand> list;
        int index;
        if (anchor == null)
        {
            list = _current.Commands;
            index = 0;
        }
        else if (anchor is LoopCommand loop)
        {
            list = loop.Body;
            index = 0;
        }
        else if (anchor is IfCommand branch)
        {
            list = branch.Then;
            index = 0;
        }
        else
        {
            list = FindParentList(anchor) ?? _current.Commands;
            index = Math.Max(0, list.IndexOf(anchor));
        }
        list.Insert(Math.Min(index, list.Count), command);
        RefreshTree();
        RefreshJson();
        SelectSingle(command);
        SetStatus($"已在选中位置插入命令：{Describe(command)}");
    }

    private void RemoveCommandButton_Click(object sender, RoutedEventArgs e)
    {
        var commands = SelectedCommands();
        if (commands.Count == 0) return;
        foreach (var command in commands)
        {
            var list = FindParentList(command);
            list?.Remove(command);
        }
        _multiSelected.Clear();
        _selectionAnchor = null;
        RefreshTree();
        RefreshJson();
        ShowProperties(null);
        SetStatus($"已删除 {commands.Count} 个命令。");
    }

    private List<ScriptCommand>? FindParentList(ScriptCommand target)
    {
        if (_current == null) return null;
        return FindListAndIndex(_current.Commands, target, out var list, out _) ? list : null;
    }

    private static bool FindListAndIndex(List<ScriptCommand> list, ScriptCommand target,
        out List<ScriptCommand>? foundList, out int index)
    {
        index = list.IndexOf(target);
        if (index >= 0)
        {
            foundList = list;
            return true;
        }
        foreach (var command in list)
        {
            if (command is LoopCommand loop && FindListAndIndex(loop.Body, target, out foundList, out index)) return true;
            if (command is IfCommand branch)
            {
                if (FindListAndIndex(branch.Then, target, out foundList, out index)) return true;
                if (FindListAndIndex(branch.Else, target, out foundList, out index)) return true;
            }
        }
        foundList = null;
        index = -1;
        return false;
    }

    private static bool FindOwner(List<ScriptCommand> list, ScriptCommand target,
        out List<ScriptCommand>? childList, out ScriptCommand? owner)
    {
        foreach (var command in list)
        {
            if (command is LoopCommand loop)
            {
                if (loop.Body.Contains(target)) { childList = loop.Body; owner = loop; return true; }
                if (FindOwner(loop.Body, target, out childList, out owner)) return true;
            }
            if (command is IfCommand branch)
            {
                if (branch.Then.Contains(target)) { childList = branch.Then; owner = branch; return true; }
                if (branch.Else.Contains(target)) { childList = branch.Else; owner = branch; return true; }
                if (FindOwner(branch.Then, target, out childList, out owner)) return true;
                if (FindOwner(branch.Else, target, out childList, out owner)) return true;
            }
        }
        childList = null;
        owner = null;
        return false;
    }

    private void MoveUpButton_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void MoveDownButton_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int offset)
    {
        var commands = SelectedCommands();
        if (commands.Count == 0) return;
        var groups = commands
            .Select(c => new { Command = c, List = FindParentList(c) })
            .Where(g => g.List != null)
            .GroupBy(g => g.List!);
        bool changed = false;
        foreach (var group in groups)
        {
            var list = group.Key;
            var ordered = group.Select(g => g.Command)
                .OrderBy(c => list.IndexOf(c))
                .ToList();
            if (offset < 0)
            {
                foreach (var command in ordered)
                {
                    int index = list.IndexOf(command);
                    if (index <= 0 || ReferenceEquals(list[index - 1], command)) continue;
                    list.RemoveAt(index);
                    list.Insert(index - 1, command);
                    changed = true;
                }
            }
            else
            {
                for (int i = ordered.Count - 1; i >= 0; i--)
                {
                    var command = ordered[i];
                    int index = list.IndexOf(command);
                    if (index < 0 || index >= list.Count - 1) continue;
                    list.RemoveAt(index);
                    list.Insert(index + 1, command);
                    changed = true;
                }
            }
        }
        if (!changed) return;
        RefreshTree();
        RefreshJson();
    }

    private void CommandTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_syncingSelection) return;
        var item = e.NewValue as TreeViewItem;
        if (item?.Tag is ScriptCommand command)
        {
            if (!_multiSelected.Contains(command))
            {
                _multiSelected.Clear();
                _multiSelected.Add(command);
                _selectionAnchor = command;
                ApplySelectionVisual();
            }
            ShowProperties(_multiSelected.Count == 1 ? command : null);
        }
        else if (e.NewValue == null)
        {
            _multiSelected.Clear();
            _selectionAnchor = null;
            ShowProperties(null);
        }
        RefreshJson();
    }

    private void CommandTree_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        // 滚动条（含上下箭头、滑块、轨道）的鼠标操作不能被拖拽命令逻辑抢占，
        // 否则滑块无法拖动，只能点箭头。
        if (IsScrollBarPart(e.OriginalSource as DependencyObject))
        {
            _dragSuppressed = true;
            _dragging = false;
            return;
        }
        _dragSuppressed = false;
        _dragStart = e.GetPosition(CommandTree);
        _dragging = false;
        var item = FindTreeViewItem(e.OriginalSource as DependencyObject);
        if (item == null || item.Tag is not ScriptCommand command) return;

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (shift && _selectionAnchor != null)
        {
            var all = CommandItems().ToList();
            int a = all.FindIndex(i => ReferenceEquals(i.Tag, _selectionAnchor));
            int b = all.FindIndex(i => ReferenceEquals(i.Tag, command));
            if (a >= 0 && b >= 0)
            {
                _multiSelected.Clear();
                for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++)
                    _multiSelected.Add((ScriptCommand)all[i].Tag!);
            }
        }
        else if (ctrl)
        {
            if (!_multiSelected.Add(command)) _multiSelected.Remove(command);
            _selectionAnchor = command;
        }
        else
        {
            _multiSelected.Clear();
            _multiSelected.Add(command);
            _selectionAnchor = command;
        }

        ApplySelectionVisual();
        _syncingSelection = true;
        item.IsSelected = true;
        _syncingSelection = false;
        ShowProperties(_multiSelected.Count == 1 ? command : null);
        if (_multiSelected.Count > 1) SetStatus($"已选中 {_multiSelected.Count} 个命令，可批量删除、移动、拖动或复制。");
    }

    private void CommandTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            RemoveCommandButton_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _multiSelected.Clear();
            _selectionAnchor = null;
            ApplySelectionVisual();
            ShowProperties(null);
            e.Handled = true;
        }
    }

    private static TreeViewItem? FindTreeViewItem(DependencyObject? obj)
    {
        while (obj != null)
        {
            if (obj is TreeViewItem item) return item;
            if (obj is TreeView) return null;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return null;
    }

    /// <summary>判断鼠标事件来源是否位于滚动条（滑块、轨道、上下箭头）上。</summary>
    private static bool IsScrollBarPart(DependencyObject? obj)
    {
        while (obj != null)
        {
            if (obj is System.Windows.Controls.Primitives.ScrollBar ||
                obj is System.Windows.Controls.Primitives.Thumb ||
                obj is System.Windows.Controls.Primitives.RepeatButton ||
                obj is System.Windows.Controls.Primitives.Track) return true;
            if (obj is TreeView) return false;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return false;
    }

    // ---------- 拖拽移动 ----------

    private void CommandTree_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragging || _dragSuppressed || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(CommandTree);
        if (Math.Abs(pos.X - _dragStart.X) < 5 && Math.Abs(pos.Y - _dragStart.Y) < 5) return;
        var commands = SelectedCommands();
        if (commands.Count == 0) return;
        _dragging = true;
        try
        {
            DragDrop.DoDragDrop(CommandTree, new DragPayload { Commands = commands }, DragDropEffects.Move);
        }
        finally
        {
            _dragging = false;
        }
    }

    private void CommandTree_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(DragPayload)))
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        var payload = (DragPayload)e.Data.GetData(typeof(DragPayload));
        if (!CanDrop(payload, e.OriginalSource as DependencyObject, e.GetPosition(CommandTree),
                out _, out _))
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void CommandTree_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(DragPayload))) return;
        e.Handled = true;
        var payload = (DragPayload)e.Data.GetData(typeof(DragPayload));
        if (!CanDrop(payload, e.OriginalSource as DependencyObject, e.GetPosition(CommandTree),
                out var targetList, out var insertIndex)) return;

        var commands = payload!.Commands.Where(c => CommandExists(c)).ToList();
        if (commands.Count == 0) return;
        foreach (var command in commands)
        {
            var sourceList = FindParentList(command);
            sourceList?.Remove(command);
            int currentIndex = targetList!.IndexOf(command);
            if (currentIndex >= 0 && currentIndex < insertIndex) insertIndex--;
        }
        insertIndex = Math.Max(0, Math.Min(insertIndex, targetList!.Count));
        foreach (var command in commands) targetList.Insert(insertIndex++, command);

        _multiSelected.Clear();
        foreach (var command in commands) _multiSelected.Add(command);
        _selectionAnchor = commands.Last();
        RefreshTree();
        RefreshJson();
        ApplySelectionVisual();
        SetStatus($"已移动 {commands.Count} 个命令。");
    }

    private bool CanDrop(DragPayload? payload, DependencyObject? source, Point treePoint,
        out List<ScriptCommand>? targetList, out int insertIndex)
    {
        targetList = null;
        insertIndex = 0;
        if (payload == null || payload.Commands.Count == 0 || _current == null) return false;

        var item = FindTreeViewItem(source) ?? CommandItems().LastOrDefault();
        if (item == null)
        {
            targetList = _current.Commands;
            insertIndex = targetList.Count;
            return true;
        }

        // 判断节点（条件成立/不成立）：放入对应分支列表末尾
        if (item.Tag is BranchTag tag)
        {
            var owner = FindParentCommandItem(item)?.Tag as IfCommand;
            if (owner == null) return false;
            if (payload.Commands.Any(c => IsAncestor(c, owner))) return false;
            targetList = tag.Branch == "Else" ? owner.Else : owner.Then;
            insertIndex = targetList.Count;
            return true;
        }

        if (item.Tag is not ScriptCommand target) return false;
        if (payload.Commands.Any(c => ReferenceEquals(c, target) || IsAncestor(c, target))) return false;

        targetList = FindParentList(target) ?? _current.Commands;
        int index = targetList.IndexOf(target);
        if (index < 0)
        {
            insertIndex = targetList.Count;
            return true;
        }
        // 鼠标位于目标项下半部分时插到其后，否则插到其前
        double relativeY = item.PointFromScreen(CommandTree.PointToScreen(treePoint)).Y;
        insertIndex = relativeY > item.ActualHeight / 2 ? index + 1 : index;
        return true;
    }

    private static TreeViewItem? FindParentCommandItem(DependencyObject item)
    {
        var parent = LogicalTreeHelper.GetParent(item);
        while (parent != null)
        {
            if (parent is TreeViewItem tvi && tvi.Tag is ScriptCommand) return tvi;
            parent = LogicalTreeHelper.GetParent(parent);
        }
        return null;
    }

    private static bool IsAncestor(ScriptCommand candidate, ScriptCommand node)
    {
        if (candidate is LoopCommand loop && ContainsCommand(loop.Body, node)) return true;
        if (candidate is IfCommand branch &&
            (ContainsCommand(branch.Then, node) || ContainsCommand(branch.Else, node))) return true;
        return false;
    }

    private static bool ContainsCommand(List<ScriptCommand> list, ScriptCommand node)
    {
        foreach (var command in list)
        {
            if (ReferenceEquals(command, node)) return true;
            if (command is LoopCommand loop && ContainsCommand(loop.Body, node)) return true;
            if (command is IfCommand branch &&
                (ContainsCommand(branch.Then, node) || ContainsCommand(branch.Else, node))) return true;
        }
        return false;
    }

    // ---------- 双击重命名 ----------

    private void CommandTreeItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeViewItem item || item.Tag is not ScriptCommand command) return;
        e.Handled = true;
        var box = new TextBox
        {
            Text = command.Label,
            MinWidth = 120,
            Padding = new Thickness(2, 0, 2, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        item.Header = box;
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        void Commit()
        {
            command.Label = box.Text.Trim();
            item.Header = Describe(command);
            RefreshJson();
            SetStatus($"命令名称已修改为：{Describe(command)}");
        }
        box.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter) { Commit(); args.Handled = true; }
            else if (args.Key == Key.Escape) { item.Header = Describe(command); args.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit();
    }

    private IEnumerable<string> AllGroupNames()
    {
        var groups = new List<string>();
        var custom = _settings.ScriptGroups.Where(g => !string.IsNullOrWhiteSpace(g) && g != Ungrouped)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // “示例”优先展示，其余自定义分组次之，“未分组”放最后
        if (custom.Contains(ExampleGroup, StringComparer.OrdinalIgnoreCase) ||
            _scripts.Any(s => string.Equals(s.Group, ExampleGroup, StringComparison.OrdinalIgnoreCase)))
            groups.Add(ExampleGroup);
        foreach (string g in custom)
            if (!groups.Contains(g, StringComparer.OrdinalIgnoreCase)) groups.Add(g);
        foreach (var script in _scripts)
        {
            string group = script.Group;
            if (string.IsNullOrWhiteSpace(group) || group == Ungrouped) continue;
            if (!groups.Contains(group, StringComparer.OrdinalIgnoreCase)) groups.Add(group);
        }
        if (!groups.Contains(Ungrouped, StringComparer.OrdinalIgnoreCase)) groups.Add(Ungrouped);
        return groups;
    }

    /// <summary>把分组头与脚本铺平成列表项，空分组也会显示分组头。</summary>
    private void RefreshScriptList()
    {
        _syncingScriptList = true;
        string filter = GroupFilterBox.SelectedItem as string ?? FilterAll;
        bool checkedFilter = string.Equals(filter, FilterChecked, StringComparison.OrdinalIgnoreCase);
        bool uncheckedFilter = string.Equals(filter, FilterUnchecked, StringComparison.OrdinalIgnoreCase);
        bool checkingFilter = checkedFilter || uncheckedFilter;
        var selected = ScriptList.SelectedItems.Cast<object>().OfType<ScriptDocument>().ToList();

        _scriptRows.Clear();
        foreach (string group in AllGroupNames())
        {
            // 勾选类筛选跨所有分组；分组类筛选只显示对应分组
            if (!checkingFilter && filter != FilterAll &&
                !string.Equals(group, filter, StringComparison.OrdinalIgnoreCase)) continue;

            var scripts = _scripts.Where(s => string.Equals(s.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
            if (checkedFilter) scripts = scripts.Where(s => s.IsSelected).ToList();
            else if (uncheckedFilter) scripts = scripts.Where(s => !s.IsSelected).ToList();

            // 分组筛选保留空分组标题，勾选筛选隐藏空分组
            if (checkingFilter && scripts.Count == 0) continue;
            bool expanded = !_collapsedGroups.Contains(group);
            _scriptRows.Add(new ScriptGroupHeader { Name = group, Count = scripts.Count, IsExpanded = expanded });
            if (expanded)
                foreach (var script in scripts) _scriptRows.Add(script);
        }
        ScriptList.ItemsSource = _scriptRows;
        foreach (var script in selected)
            if (_scriptRows.Contains(script)) ScriptList.SelectedItems.Add(script);

        _syncingScriptList = false;
    }

    private void RefreshGroupBox()
    {
        _syncingGroup = true;
        _syncingFilter = true;
        var groups = AllGroupNames().ToList();
        string? previousFilter = GroupFilterBox.SelectedItem as string;

        ScriptGroupBox.ItemsSource = groups;
        ScriptGroupBox.SelectedItem = _current?.Group ?? Ungrouped;

        var filters = new List<string> { FilterAll, FilterChecked, FilterUnchecked };
        filters.AddRange(groups);
        GroupFilterBox.ItemsSource = filters;
        GroupFilterBox.SelectedItem = filters.Contains(previousFilter ?? "", StringComparer.Ordinal)
            ? previousFilter : FilterAll;

        _syncingFilter = false;
        _syncingGroup = false;
        RefreshScriptList();
    }

    private void GroupFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingFilter) return;
        RefreshScriptList();
    }

    private void GroupHeader_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not ScriptGroupHeader header) return;
        if (header.IsExpanded) _collapsedGroups.Add(header.Name);
        else _collapsedGroups.Remove(header.Name);
        RefreshScriptList();
        e.Handled = true;
    }

    private List<ScriptDocument> SelectedScripts()
    {
        var scripts = ScriptList.SelectedItems.Cast<object>().OfType<ScriptDocument>().ToList();
        if (scripts.Count == 0 && _current != null) scripts.Add(_current);
        return scripts;
    }

    private void MoveScriptsToGroup(IEnumerable<ScriptDocument> scripts, string group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;
        var movedScripts = new List<ScriptDocument>();
        foreach (var script in scripts.ToList())
        {
            if (string.Equals(script.Group, group, StringComparison.Ordinal)) continue;
            script.Group = group;
            movedScripts.Add(script);
        }
        if (movedScripts.Count == 0) return;
        foreach (var script in movedScripts) SaveScript(script);
        int moved = movedScripts.Count;
        RefreshGroupBox();
        SetStatus($"已将 {moved} 个脚本移到分组“{group}”。");
    }

    private void ScriptGroupBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingGroup || ScriptGroupBox.SelectedItem is not string group) return;
        MoveScriptsToGroup(SelectedScripts(), group);
    }

    private void MoveToGroupButton_Click(object sender, RoutedEventArgs e)
    {
        string? group = ScriptGroupBox.SelectedItem as string;
        if (group == null) return;
        var scripts = SelectedScripts();
        if (scripts.Count == 0) { SetStatus("请先选择脚本，再选择要移入的分组。"); return; }
        MoveScriptsToGroup(scripts, group);
    }

    private void ScriptList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // 找到右键指向的脚本：从事件源向上查找 ListBoxItem
        _contextTarget = null;
        DependencyObject? dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not ListBoxItem)
            dep = VisualTreeHelper.GetParent(dep);
        if (dep is ListBoxItem item) _contextTarget = item.DataContext as ScriptDocument;

        // 右键目标若未被选中，则改为只选中它（保留已有多选时不打扰）
        if (_contextTarget != null && !ScriptList.SelectedItems.Contains(_contextTarget))
            ScriptList.SelectedItem = _contextTarget;

        bool hasTarget = _contextTarget != null;
        OpenScriptMenu.IsEnabled = hasTarget;
        RenameScriptMenu.IsEnabled = hasTarget;
        CopyScriptMenu.IsEnabled = hasTarget;
        DuplicateScriptMenu.IsEnabled = hasTarget;

        MoveToGroupMenu.Items.Clear();
        foreach (string group in AllGroupNames())
        {
            var menuItem = new System.Windows.Controls.MenuItem { Header = group, Tag = group };
            menuItem.Click += MoveScriptToGroupMenu_Click;
            MoveToGroupMenu.Items.Add(menuItem);
        }
    }

    private void OpenScriptMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_contextTarget != null) ScriptList.SelectedItem = _contextTarget;
    }

    private void RenameScriptMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_contextTarget != null) RenameScript(_contextTarget);
    }

    private void CopyScriptMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_contextTarget != null) CopyScriptToClipboard(_contextTarget);
    }

    private void DuplicateScriptMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_contextTarget == null) return;
        string baseName = string.IsNullOrWhiteSpace(_contextTarget.Name) ? "脚本" : _contextTarget.Name;
        string name = baseName;
        int n = 1;
        while (_scripts.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName}（副本{n++}）";
        var copy = ScriptSerializer.Clone(_contextTarget) ?? new ScriptDocument();
        copy.Name = name;
        copy.IsSelected = false;
        _scripts.Add(copy);
        SaveScript(copy);
        RefreshScriptList();
        ScriptList.SelectedItem = copy;
        SetStatus($"已创建副本：{copy.Name}");
    }

    private void MoveScriptToGroupMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem item && item.Tag is string group)
            MoveScriptsToGroup(SelectedScripts(), group);
    }

    private void MoveToUngrouped_Click(object sender, RoutedEventArgs e)
    {
        MoveScriptsToGroup(SelectedScripts(), Ungrouped);
    }

    private void ManageGroupsButton_Click(object sender, RoutedEventArgs e)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var script in _scripts)
        {
            counts.TryGetValue(script.Group, out int n);
            counts[script.Group] = n + 1;
        }
        var dialog = new GroupManagerWindow(_settings.ScriptGroups, counts) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var changedScripts = new List<ScriptDocument>();
        foreach (var pair in dialog.Renames)
        {
            foreach (var script in _scripts)
                if (string.Equals(script.Group, pair.Key, StringComparison.Ordinal))
                {
                    script.Group = pair.Value;
                    changedScripts.Add(script);
                }
        }
        foreach (string deleted in dialog.Deleted)
        {
            foreach (var script in _scripts)
                if (string.Equals(script.Group, deleted, StringComparison.Ordinal))
                {
                    script.Group = Ungrouped;
                    changedScripts.Add(script);
                }
        }
        _settings.ScriptGroups = dialog.Groups;
        _settings.Save();
        foreach (var script in changedScripts.Distinct()) SaveScript(script);
        RefreshGroupBox();
        SetStatus($"分组已更新：{dialog.Groups.Count} 个自定义分组。");
    }

    private void ScriptList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingScriptList) return;
        // 分组标题行不参与选中
        foreach (var header in ScriptList.SelectedItems.Cast<object>().OfType<ScriptGroupHeader>().ToList())
            ScriptList.SelectedItems.Remove(header);

        var added = e.AddedItems.Cast<object>().OfType<ScriptDocument>().FirstOrDefault()
                    ?? ScriptList.SelectedItems.Cast<object>().OfType<ScriptDocument>().FirstOrDefault();
        if (ReferenceEquals(added, _current)) return;
        _current = added;
        RepeatCountBox.Text = (_current?.RepeatCount ?? 1).ToString();
        ShowProperties(null);
        RefreshTree();
        RefreshJson();
        RefreshGroupBox();
        if (_current != null) SetStatus($"正在编辑脚本：{_current.Name}");
    }

    // 点击复选框只切换“热键是否执行该脚本”，不影响当前编辑对象
    private void ScriptCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox check)
        {
            check.IsChecked = !check.IsChecked;
            if (check.DataContext is ScriptDocument doc)
            {
                doc.IsSelected = check.IsChecked == true;
                RefreshListIfCheckingFilter();
                SetStatus($"脚本“{doc.Name}”已{(doc.IsSelected ? "勾选" : "取消勾选")}。");
            }
        }
        e.Handled = true;
    }

    // ---------- 批量勾选操作 ----------

    private bool IsCheckingFilter =>
        string.Equals(GroupFilterBox.SelectedItem as string, FilterChecked, StringComparison.Ordinal) ||
        string.Equals(GroupFilterBox.SelectedItem as string, FilterUnchecked, StringComparison.Ordinal);

    private void RefreshListIfCheckingFilter()
    {
        if (IsCheckingFilter) RefreshScriptList();
    }

    private void CheckAllScripts_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in _scripts) s.IsSelected = true;
        RefreshScriptList();
        SetStatus($"已勾选全部 {_scripts.Count} 个脚本。");
    }

    private void UncheckAllScripts_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in _scripts) s.IsSelected = false;
        RefreshScriptList();
        SetStatus("已取消全部脚本的勾选。");
    }

    private void InvertCheckScripts_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in _scripts) s.IsSelected = !s.IsSelected;
        RefreshScriptList();
        SetStatus($"已反选勾选，当前勾选 {_scripts.Count(s => s.IsSelected)} 个。");
    }

    private void CheckSelectedScripts_Click(object sender, RoutedEventArgs e)
    {
        var scripts = SelectedScripts();
        foreach (var s in scripts) s.IsSelected = true;
        RefreshScriptList();
        SetStatus($"已勾选选中的 {scripts.Count} 个脚本。");
    }

    private void UncheckSelectedScripts_Click(object sender, RoutedEventArgs e)
    {
        var scripts = SelectedScripts();
        foreach (var s in scripts) s.IsSelected = false;
        RefreshScriptList();
        SetStatus($"已取消勾选选中的 {scripts.Count} 个脚本。");
    }

    // 点击脚本名称：选择交给 ListBox 原生处理（SelectionMode=Extended 支持 Ctrl/Shift 多选），
    // 当前编辑对象的切换由 ScriptList_SelectionChanged 完成。
    // 切勿在此把 SelectedItem 强制设为 doc —— 给 SelectedItem 赋值会清空 SelectedItems 集合、
    // 只保留当前项，导致 Ctrl/Shift 多选被覆盖成单选（表现为“多选时灵时不灵”）。
    private void ScriptName_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is ScriptDocument doc &&
            ReferenceEquals(ScriptList.SelectedItem, doc))
            SetStatus($"正在编辑脚本：{doc.Name}");
        // 不改动 SelectedItems，也不 e.Handled，避免干扰原生选择
    }

    private void ExpandCodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (PropertyGrid.SelectedObject is ScriptBlockCommand block)
        {
            string hint =
                $"语言：{block.Language}  ·  输出变量：{block.OutputVar}  ·  超时：{block.TimeoutMs} ms\n" +
                $"输入变量：{(string.IsNullOrWhiteSpace(block.InputVars) ? "（无）" : block.InputVars)}\n" +
                "最后一行表达式或 return 的值作为结果；点“确定”后写回脚本。";
            var dialog = new CodeEditorWindow($"放大编辑 - {Describe(block)}", hint, block.Code, block.Language) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            if (string.Equals(block.Code, dialog.Code, StringComparison.Ordinal)) return;
            block.Code = dialog.Code;
            _syncingCode = true;
            CodeEditorBox.Text = dialog.Code;
            _syncingCode = false;
            RefreshJson();
            SetStatus($"脚本块代码已更新（{dialog.Code.Length} 字符）。");
            return;
        }

        if (PropertyGrid.SelectedObject is ExternalScriptCommand ext)
        {
            var def = ExternalScriptPresets.Get(ext.Preset);
            string hint =
                $"外部脚本：{ext.Preset}  ·  输出变量：{ext.OutputVar}  ·  超时：{ext.TimeoutMs} ms\n" +
                $"解释器：{ext.Interpreter}\n" +
                $"输入变量：{(string.IsNullOrWhiteSpace(ext.InputVars) ? "（无）" : ext.InputVars)}\n" +
                $"结果模式：{ext.ResultMode}；{def?.Hint ?? "自定义预设"}\n" +
                "点“确定”后写回脚本。";
            var dialog = new CodeEditorWindow($"放大编辑 - {Describe(ext)}", hint, ext.Code, ext.Preset) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            if (string.Equals(ext.Code, dialog.Code, StringComparison.Ordinal)) return;
            ext.Code = dialog.Code;
            _syncingCode = true;
            CodeEditorBox.Text = dialog.Code;
            _syncingCode = false;
            RefreshJson();
            SetStatus($"外部脚本代码已更新（{dialog.Code.Length} 字符）。");
        }
    }

    private void NewScriptButton_Click(object sender, RoutedEventArgs e)
    {
        string group = ScriptGroupBox.SelectedItem as string ?? Ungrouped;
        var doc = new ScriptDocument { Name = $"新脚本 {_scripts.Count + 1}", Group = group };
        _scripts.Add(doc);
        SaveScript(doc);
        RefreshScriptList();
        ScriptList.SelectedItem = doc;
        SetStatus($"已创建脚本：{doc.Name}");
    }

    private void RenameScript(ScriptDocument script)
    {
        string oldName = script.Name;
        var dialog = new RenameDialog(oldName) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        string newName = dialog.ScriptName;
        if (string.Equals(newName, oldName, StringComparison.Ordinal))
        {
            SetStatus($"脚本名称未变化：{oldName}");
            return;
        }

        string oldFile = script.SourceFile ?? "";
        string oldPath = string.IsNullOrWhiteSpace(oldFile) ? "" : Path.Combine(_scriptsDir, oldFile);
        string newFileName = AllocateRenamedScriptFile(newName, oldFile);
        string newPath = Path.Combine(_scriptsDir, newFileName);

        // 先把旧文件改名到新文件名（保留原数据），再让 SaveScripts 把新名字写回同一个文件，
        // 避免“删旧建新”或改名后磁盘残留旧文件名。
        try
        {
            if (!string.IsNullOrWhiteSpace(oldFile) && File.Exists(oldPath) &&
                !string.Equals(oldFile, newFileName, StringComparison.Ordinal))
            {
                if (string.Equals(oldFile, newFileName, StringComparison.OrdinalIgnoreCase))
                {
                    // 仅大小写不同：经临时文件名两步移动，兼容 Windows 文件系统
                    string tempPath = newPath + ".renaming";
                    File.Move(oldPath, tempPath);
                    File.Move(tempPath, newPath);
                }
                else
                {
                    File.Move(oldPath, newPath);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("重命名脚本文件失败：" + ex.Message, "重命名失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus($"重命名脚本失败，名称保持不变：{oldName}");
            return;
        }

        script.Name = newName;
        script.SourceFile = newFileName;
        _lastSavedJson.Remove(script); // 文件已改名/路径变化，强制按新名字写回新文件
        SaveScript(script);
        RefreshScriptList();
        if (ReferenceEquals(script, _current)) RefreshJson();
        string fileNameNote = string.Equals(Path.GetFileNameWithoutExtension(newFileName), newName, StringComparison.Ordinal)
            ? ""
            : $"（文件名：{newFileName}）";
        SetStatus($"脚本已重命名为：{script.Name}{fileNameNote}");
    }

    /// <summary>
    /// 按新脚本名分配磁盘文件名：与旧文件同名（含仅大小写不同）直接沿用；
    /// 若已被其它脚本或磁盘上的其它文件占用则追加序号，避免覆盖别人的数据。
    /// </summary>
    private string AllocateRenamedScriptFile(string newName, string oldFile)
    {
        string fileName = SafeScriptFileName(newName);
        if (!string.IsNullOrWhiteSpace(oldFile) &&
            string.Equals(fileName, oldFile, StringComparison.OrdinalIgnoreCase))
            return fileName;

        string baseName = Path.GetFileNameWithoutExtension(fileName);
        string candidate = fileName;
        int n = 1;
        while (IsScriptFileNameTaken(candidate, oldFile))
            candidate = $"{baseName}_{n++}.json";
        return candidate;
    }

    private bool IsScriptFileNameTaken(string fileName, string ownFile)
    {
        if (!string.IsNullOrWhiteSpace(ownFile) &&
            string.Equals(fileName, ownFile, StringComparison.OrdinalIgnoreCase))
            return false;
        if (_scripts.Any(s => !string.IsNullOrWhiteSpace(s.SourceFile) &&
                              string.Equals(s.SourceFile, fileName, StringComparison.OrdinalIgnoreCase)))
            return true;
        return File.Exists(Path.Combine(_scriptsDir, fileName));
    }

    private void CopyScriptToClipboard(ScriptDocument script)
    {
        try
        {
            if (EditorTabs.SelectedIndex == 1 && ReferenceEquals(script, _current)) ApplyJson(false);
            string json = ScriptSerializer.ToJson(script);
            System.Windows.Clipboard.SetText(json);
            SetStatus($"已复制脚本“{script.Name}”到剪贴板（JSON）。");
        }
        catch (Exception ex)
        {
            MessageBox.Show("复制到剪贴板失败：" + ex.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PasteScriptButton_Click(object sender, RoutedEventArgs e)
    {
        string json;
        try
        {
            if (!System.Windows.Clipboard.ContainsText()) { SetStatus("剪贴板中没有文本脚本内容。"); return; }
            json = System.Windows.Clipboard.GetText();
        }
        catch (Exception ex)
        {
            MessageBox.Show("读取剪贴板失败：" + ex.Message, "粘贴失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var doc = ScriptSerializer.FromJson(json);
        if (doc == null)
        {
            MessageBox.Show("剪贴板内容不是有效的键鼠精灵脚本 JSON。", "粘贴失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        // 避免重名覆盖：同名时追加 "（副本）" 直到唯一
        string baseName = string.IsNullOrWhiteSpace(doc.Name) ? "粘贴的脚本" : doc.Name;
        string name = baseName;
        int n = 1;
        while (_scripts.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"{baseName}（副本{n++}）";
        }
        doc.Name = name;
        doc.IsSelected = false;
        doc.Group = Ungrouped;
        _scripts.Add(doc);
        SaveScript(doc);
        RefreshScriptList();
        ScriptList.SelectedItem = doc;
        SetStatus($"已粘贴脚本：{doc.Name}（{doc.Commands.Count} 条命令）。");
    }

    // ---------- 脚本批量导入 / 导出 ----------

    private void ExportScriptsButton_Click(object sender, RoutedEventArgs e)
    {
        if (EditorTabs.SelectedIndex == 1) ApplyJson(false);

        // 勾选了多个则询问“仅导出勾选”还是“全部”，否则直接导出全部
        var checkedScripts = _scripts.Where(s => s.IsSelected).ToList();
        var toExport = checkedScripts;
        if (checkedScripts.Count > 1)
        {
            var answer = MessageBox.Show(
                $"当前勾选了 {checkedScripts.Count} 个脚本。\n\n" +
                "“是” = 仅导出勾选的脚本；\n“否” = 导出全部脚本；\n“取消” = 放弃导出。",
                "批量导出", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.No) toExport = _scripts.ToList();
        }
        else
        {
            toExport = _scripts.ToList();
        }

        if (toExport.Count == 0)
        {
            SetStatus("没有可导出的脚本。");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "脚本库 (*.json)|*.json|所有文件 (*.*)|*.*",
            DefaultExt = ".json",
            FileName = $"键鼠精灵脚本库_{DateTime.Now:yyyyMMdd_HHmm}.json"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var groups = toExport.Select(s => s.Group).Where(g => !string.IsNullOrWhiteSpace(g));
            string json = ScriptBundle.Create(groups, toExport).ToJson();
            File.WriteAllText(dialog.FileName, json, new System.Text.UTF8Encoding(false));
            SetStatus($"已导出 {toExport.Count} 个脚本到：{dialog.FileName}");
            MessageBox.Show($"已导出 {toExport.Count} 个脚本及分组到：\n{dialog.FileName}",
                "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出失败：" + ex.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportScriptsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "脚本库 (*.json)|*.json|所有文件 (*.*)|*.*",
            Multiselect = true,
            Title = "批量导入脚本库（可按 Ctrl/Shift 一次选择多个文件）"
        };
        if (dialog.ShowDialog() != true) return;

        var bundles = new List<ScriptBundle>();
        foreach (string file in dialog.FileNames)
        {
            try
            {
                if (ScriptBundle.TryParse(File.ReadAllText(file), out var b) && b != null)
                    bundles.Add(b);
            }
            catch { }
        }
        if (bundles.Count == 0)
        {
            MessageBox.Show("未能识别脚本数据。请确认选择的是由“批量导出”生成的脚本库 JSON。",
                "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int incoming = bundles.Sum(b => b.Scripts.Count);
        var incomingNames = bundles.SelectMany(b => b.Scripts).Select(s => s.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int dupCount = incomingNames.Count(n => _scripts.Any(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase)));
        var incomingGroups = bundles.SelectMany(b => b.Groups)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var answer = MessageBox.Show(
            $"从 {bundles.Count} 个文件读到 {incoming} 个脚本、{incomingGroups.Count} 个分组；" +
            $"其中 {dupCount} 个与现有脚本重名。\n\n" +
            "“是” = 替换同名脚本（用导入内容覆盖）；\n" +
            "“否” = 跳过同名脚本（仅追加新脚本）；\n" +
            "“取消” = 放弃导入。",
            "批量导入", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return;
        bool replace = answer == MessageBoxResult.Yes;

        int added = 0, replaced = 0, skipped = 0;
        var imported = new List<ScriptDocument>();
        foreach (var bundle in bundles)
        {
            foreach (var src in bundle.Scripts)
            {
                var existing = _scripts.FirstOrDefault(s => string.Equals(s.Name, src.Name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    if (!replace) { skipped++; continue; }
                    existing.Group = src.Group;
                    existing.IsSelected = src.IsSelected;
                    existing.RepeatCount = src.RepeatCount;
                    existing.Commands = src.Commands;
                    imported.Add(existing);
                    replaced++;
                }
                else
                {
                    _scripts.Add(src);
                    imported.Add(src);
                    added++;
                }
            }
            foreach (string g in bundle.Groups)
                if (!string.IsNullOrWhiteSpace(g) && !_settings.ScriptGroups.Contains(g, StringComparer.OrdinalIgnoreCase))
                    _settings.ScriptGroups.Add(g);
        }

        foreach (var script in imported) SaveScript(script);
        _settings.Save();
        RefreshGroupBox();
        RefreshScriptList();
        SetStatus($"批量导入完成：新增 {added}、替换 {replaced}、跳过 {skipped} 个脚本。");
        MessageBox.Show($"批量导入完成：新增 {added} 个、替换 {replaced} 个、跳过 {skipped} 个脚本。\n" +
            $"分组 {incomingGroups.Count} 个已合并。",
            "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void DeleteScriptsMenu_Click(object sender, RoutedEventArgs e)
    {
        // 右键目标若在选中集中，删除整个多选集合；否则只删右键目标
        var toDelete = ScriptList.SelectedItems.Cast<object>().OfType<ScriptDocument>().ToList();
        if (_contextTarget != null && !toDelete.Contains(_contextTarget))
            toDelete = new List<ScriptDocument> { _contextTarget };
        DeleteScripts(toDelete);
    }

    private void DeleteScripts(IReadOnlyList<ScriptDocument> scripts)
    {
        if (scripts.Count == 0) { SetStatus("请先选择要删除的脚本。"); return; }
        string prompt = scripts.Count == 1
            ? $"删除脚本“{scripts[0].Name}”？"
            : $"删除选中的 {scripts.Count} 个脚本？\n{string.Join("\n", scripts.Take(8).Select(s => "· " + s.Name))}{(scripts.Count > 8 ? "\n…" : "")}";
        if (MessageBox.Show(prompt, "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        foreach (var script in scripts.ToList())
        {
            // 按来源文件精准删除：文件名与显示名解耦后，按 Name 拼文件名会删错甚至删不掉
            string fileName = !string.IsNullOrWhiteSpace(script.SourceFile)
                ? script.SourceFile!
                : SafeScriptFileName(script.Name);
            _scripts.Remove(script);
            _lastSavedJson.Remove(script);
            try { File.Delete(Path.Combine(_scriptsDir, fileName)); }
            catch { }
        }
        if (_current != null && scripts.Contains(_current)) _current = null;
        RefreshScriptList();
        RefreshTree();
        RefreshJson();
        // 不再全量重存：删除只针对目标文件，其余脚本未被修改，脏检查保存也无内容可写
        SetStatus($"已删除 {scripts.Count} 个脚本。");
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (EditorTabs.SelectedIndex == 1) ApplyJson(false);
        SaveScripts();
        SetStatus("脚本已保存。");
    }

    private void ApplyJsonButton_Click(object sender, RoutedEventArgs e) => ApplyJson();

    private void FormatJsonButton_Click(object sender, RoutedEventArgs e)
    {
        var parsed = ScriptSerializer.FromJson(JsonEditor.Text);
        if (parsed == null)
        {
            MessageBox.Show("JSON 格式不正确。", "无法格式化", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        JsonEditor.Text = ScriptSerializer.ToJson(parsed);
    }

    private void RecordButton_Click(object sender, RoutedEventArgs e) => ToggleRecord();

    private async void RunButton_Click(object sender, RoutedEventArgs e) => await RunCheckedScriptsAsync();

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopRun();

    private HotkeySlot? FindSlot(string key) => _hotkeySlots.FirstOrDefault(s => s.Key == key);

    private void CaptureHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        string key = (sender as System.Windows.Controls.Button)?.Tag?.ToString() ?? "";
        var slot = FindSlot(key);
        if (slot == null) return;
        // 捕获期间先卸载全局热键，避免已注册组合（如 Ctrl+Alt+Shift+R）被系统抢先触发而打断捕获。
        _hotkeys?.UnregisterAll();
        try
        {
            var dialog = new KeyCaptureWindow(KeyCaptureMode.Combo,
                slot.IsGlobal ? "请按下新的热键（修饰键 + 普通键），Esc 取消" : "请按下按键（可只按单键，如 Enter / F1），Esc 取消") { Owner = this };
            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.CapturedCombo)) return;
            slot.Value = dialog.CapturedCombo!;
            slot.RegisterFailed = false;
            SetStatus($"已捕获 {dialog.CapturedCombo}，点击“应用热键”后生效。");
        }
        finally
        {
            // 只恢复当前已生效的注册，不同步槽位，避免把刚捕获但未应用的新值覆盖回旧值。
            ApplyHotkeys(syncSlots: false);
        }
    }

    private void ClearHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        string key = (sender as System.Windows.Controls.Button)?.Tag?.ToString() ?? "";
        var slot = FindSlot(key);
        if (slot == null) return;
        slot.Value = "";
        slot.RegisterFailed = false;
        // 清除全局热键后立即生效（解绑），工具内按键则在应用时生效。
        if (slot.IsGlobal)
        {
            _settings.ApplyHotkeySlots(_hotkeySlots);
            _settings.Save();
            ApplyHotkeys();
            SetStatus($"已清除“{slot.Label}”热键并立即生效。");
        }
        else
        {
            SetStatus($"已清除“{slot.Label}”，点击“应用热键”后生效。");
        }
    }

    private void ApplyHotkeysButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.ApplyHotkeySlots(_hotkeySlots);
        _settings.Save();
        ApplyHotkeys();
        SetStatus(HotkeyErrorText.Text.Length > 0
            ? "热键已保存，但部分全局热键注册失败（见上方提示）。"
            : "热键设置已保存并生效（未绑定项已禁用）。");
    }

    private void RestoreHotkeyDefaultsButton_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        var dslots = defaults.GetHotkeySlots();
        foreach (var slot in _hotkeySlots)
        {
            var d = dslots.FirstOrDefault(x => x.Key == slot.Key);
            if (d != null) slot.Value = d.Value;
            slot.RegisterFailed = false;
        }
        _settings.ApplyHotkeySlots(_hotkeySlots);
        _settings.Save();
        ApplyHotkeys();
        SetStatus("热键已恢复为默认值并生效。");
    }

    private void RestoreDefaultsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "恢复默认设置将执行以下操作：\n\n" +
            "1. 全局热键恢复为默认值（录制 Ctrl+Alt+Shift+R / 运行 Ctrl+Alt+Shift+S / 停止 Ctrl+Alt+Shift+Q / 测距 Ctrl+Alt+Shift+M / 显示主窗口 Ctrl+Alt+Shift+W）\n" +
            "2. 重新生成内置示例脚本（已存在的同名示例将被覆盖）\n" +
            "3. 恢复内置“使用说明.txt”\n\n" +
            "你自建的脚本不会被删除。是否继续？",
            "恢复默认设置", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        int restoredExamples = 0, failed = 0;

        // 1) 恢复默认热键
        _settings.RecordHotkey = "Ctrl+Alt+Shift+R";
        _settings.RunHotkey = "Ctrl+Alt+Shift+S";
        _settings.StopHotkey = "Ctrl+Alt+Shift+Q";
        _settings.MeasureHotkey = "Ctrl+Alt+Shift+M";
        _settings.ColorHotkey = "Ctrl+Alt+Shift+C";
        _settings.ShowWindowHotkey = "Ctrl+Alt+Shift+W";
        _settings.ScreenshotHotkey = "Ctrl+Alt+Shift+A";
        _settings.VideoHotkey = "Ctrl+Alt+Shift+V";
        _settings.CanvasHotkey = "Ctrl+Alt+Shift+D";
        _settings.PinHotkey = "Ctrl+Alt+Shift+P";
        _settings.EditHotkey = "Ctrl+Alt+Shift+E";
        _settings.HttpServerHotkey = "Ctrl+Alt+Shift+H";
        _settings.ShotSaveKey = "Ctrl+S";
        _settings.ShotCopyKey = "Enter";
        _settings.ShotExitKey = "Esc";
        _settings.CanvasExitKey = "Esc";
        _settings.ScriptGroups = new();
        _settings.Save();
        ApplyHotkeys();

        // 2) 恢复内置示例脚本（覆盖同名示例，不删除用户脚本）
        try
        {
            AppPaths.EnsureDirectories();
            foreach (var kv in DefaultContent.GetExampleScripts())
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                string safe = string.Join("_", Path.GetFileNameWithoutExtension(kv.Key).Split(Path.GetInvalidFileNameChars())) + ".json";
                File.WriteAllText(Path.Combine(_scriptsDir, safe), kv.Value);
                restoredExamples++;
            }
        }
        catch { failed++; }

        // 3) 恢复使用说明文本
        try
        {
            string? root = FindPortableRootForUsage();
            if (root != null) File.WriteAllText(Path.Combine(root, "使用说明.txt"), DefaultContent.GetUsageText());
            else failed++;
        }
        catch { failed++; }

        // 重新加载脚本列表，让恢复的示例立即显示
        _scripts.Clear();
        _current = null;
        LoadScripts();
        RefreshScriptList();
        RefreshTree();
        RefreshJson();
        if (ScriptList.Items.Count > 0) ScriptList.SelectedIndex = 0;
        SetStatus($"已恢复默认设置：热键已重置，示例脚本恢复 {restoredExamples} 个" + (failed > 0 ? $"（{failed} 项恢复失败）" : "") + "。");
    }

    private static string? FindPortableRootForUsage()
    {
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "portable"))) return dir.FullName;
                dir = dir.Parent;
            }
        }
        catch { }
        return null;
    }

    private void CaptureKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommandTree.SelectedItem is not TreeViewItem item || item.Tag is not KeyCommand key)
        {
            SetStatus("请先选中一个“按键”命令，再捕获按键。");
            return;
        }
        var dialog = new KeyCaptureWindow(KeyCaptureMode.Single, "请按下要记录的按键") { Owner = this };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.CapturedCombo)) return;
        key.Key = dialog.CapturedCombo!;
        ShowProperties(null);
        ShowProperties(key);
        RefreshTree();
        RefreshJson();
        SetStatus($"已将按键设置为 {key.Key}。");
    }

    private void CaptureComboButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommandTree.SelectedItem is not TreeViewItem item || item.Tag is not ScriptCommand selected)
        {
            SetStatus("请先选中一个“按键”或“组合键”命令，再捕获组合键。");
            return;
        }
        var dialog = new KeyCaptureWindow(KeyCaptureMode.Combo, "请按下组合键（修饰键 + 普通键）") { Owner = this };
        if (dialog.ShowDialog() != true || dialog.CapturedKeys == null) return;
        if (selected is HotkeyCommand hotkey)
        {
            hotkey.Keys = dialog.CapturedKeys;
            ShowProperties(null);
            ShowProperties(hotkey);
        }
        else if (selected is KeyCommand key)
        {
            var list = FindParentList(key);
            if (list == null) return;
            int index = list.IndexOf(key);
            var replacement = new HotkeyCommand { Keys = dialog.CapturedKeys, Label = key.Label, Comment = key.Comment };
            list[index] = replacement;
            ShowProperties(replacement);
        }
        RefreshTree();
        RefreshJson();
        SetStatus($"已捕获组合键 {string.Join("+", dialog.CapturedKeys)}。");
    }

    private void CopyCommandButton_Click(object sender, RoutedEventArgs e)
    {
        var commands = SelectedCommands();
        if (commands.Count == 0)
        {
            SetStatus("请先选中要复制的命令。");
            return;
        }
        _commandClipboard = commands
            .Select(c => ScriptSerializer.Clone<ScriptCommand>(c))
            .Where(c => c != null)
            .Select(c => c!)
            .ToList();
        SetStatus($"已复制 {_commandClipboard.Count} 个命令。");
    }

    private void PasteCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (_commandClipboard == null || _commandClipboard.Count == 0)
        {
            SetStatus("剪贴板中没有命令，请先复制。");
            return;
        }
        var copies = _commandClipboard
            .Select(c => ScriptSerializer.Clone<ScriptCommand>(c))
            .Where(c => c != null)
            .Select(c => c!)
            .ToList();
        if (copies.Count == 0) return;
        List<ScriptCommand> list;
        int index;
        if (CommandTree.SelectedItem is TreeViewItem item && item.Tag is ScriptCommand selected)
        {
            if (selected is LoopCommand loop) { list = loop.Body; index = loop.Body.Count; }
            else if (selected is IfCommand branch) { list = branch.Then; index = branch.Then.Count; }
            else
            {
                list = FindParentList(selected) ?? _current!.Commands;
                index = list.IndexOf(selected) + 1;
            }
        }
        else
        {
            list = _current?.Commands ?? new List<ScriptCommand>();
            index = list.Count;
        }
        index = Math.Min(index, list.Count);
        foreach (var copy in copies) list.Insert(index++, copy);
        RefreshTree();
        RefreshJson();
        _multiSelected.Clear();
        foreach (var copy in copies) _multiSelected.Add(copy);
        _selectionAnchor = copies.Last();
        ApplySelectionVisual();
        SetStatus($"已粘贴 {copies.Count} 个命令。");
    }

    private void IndentButton_Click(object sender, RoutedEventArgs e)
    {
        var commands = SelectedCommands();
        if (commands.Count == 0) return;
        int moved = 0;
        foreach (var command in commands)
        {
            var list = FindParentList(command);
            if (list == null) continue;
            int index = list.IndexOf(command);
            if (index <= 0) continue;
            ScriptCommand previous = list[index - 1];
            List<ScriptCommand>? target = previous switch
            {
                LoopCommand loop => loop.Body,
                IfCommand branch => branch.Then,
                _ => null
            };
            if (target == null || ContainsCommand(target, command)) continue;
            list.RemoveAt(index);
            target.Add(command);
            moved++;
        }
        if (moved == 0) { SetStatus("所选命令上方没有可容纳子命令的循环或判断。"); return; }
        RefreshTree();
        RefreshJson();
        SetStatus($"已将 {moved} 个命令降级为子级。");
    }

    private void OutdentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var commands = SelectedCommands();
        if (commands.Count == 0) return;
        int moved = 0;
        foreach (var command in commands)
        {
            if (!FindOwner(_current.Commands, command, out var childList, out var owner)
                || childList == null || owner == null) continue;
            if (!FindListAndIndex(_current.Commands, owner, out var parentList, out int parentIndex)
                || parentList == null) continue;
            childList.Remove(command);
            parentList.Insert(Math.Min(parentIndex + 1, parentList.Count), command);
            moved++;
        }
        if (moved == 0) { SetStatus("所选命令已经是顶层命令。"); return; }
        RefreshTree();
        RefreshJson();
        SetStatus($"已将 {moved} 个命令提升到上一级。");
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_exiting)
        {
            // 点主窗口 × 只收起到托盘：保留托盘图标、全局热键与脚本运行状态。
            // 不直接写盘，先列出未保存修改的脚本由用户决定是否保存。
            e.Cancel = true;
            if (!ConfirmUnsavedScripts()) return;
            Hide();
            _tracker?.Refresh();
            SetStatus("主窗口已收起到托盘；全局热键仍可使用。双击托盘图标或右键选择“显示 / 隐藏窗口”可重新打开，右键“退出”可彻底退出。");
            return;
        }

        CleanupOnExit();
    }

    private void ExitFromTray()
    {
        if (_exiting) return;
        if (!ConfirmUnsavedScripts()) return;
        _exiting = true;
        _runCts?.Cancel();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupOnExit()
    {
        _runCts?.Cancel();
        _runnerClient?.Stop();
        CSharpScriptRunner.KillAllWorkers();
        ExternalScriptRunner.KillAllWorkers();
        _statusWindow?.Close();
        _statusWindow = null;
        _helpWindow?.Close();
        _helpWindow = null;
        _measureWindow?.Close();
        _measureWindow = null;
        _colorPicker?.Close();
        _colorPicker = null;
        _windowPicker?.Close();
        _windowPicker = null;
        _passwordWindow?.Close();
        _passwordWindow = null;
        _httpServerWindow?.Close();
        _httpServerWindow = null;
        // 工具窗口：截图/画布/贴图/录制浮条
        try { _recordingBar?.Close(); } catch { }
        _recordingBar = null;
        try { _demoCanvas?.Close(); } catch { }
        _demoCanvas = null;
        if (_screenRecorder?.IsRecording == true)
        {
            try { _screenRecorder.Stop(System.IO.Path.Combine(AppPaths.RecordingsDir, $"录屏_{DateTime.Now:yyyyMMdd_HHmmss}.gif")); } catch { }
        }
        _screenRecorder = null;
        _foregroundTimer?.Stop();
        _gcTimer?.Stop();
        _hotkeys?.Dispose();
        _recorder.Dispose();
        _tray?.Dispose();
    }
}
