using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

namespace QMScript.App;

public partial class MainWindow : Window, IRunProgress
{
    private const int HotkeyRecord = 1;
    private const int HotkeyRun = 2;
    private const int HotkeyStop = 3;
    private const int HotkeyMeasure = 4;

    private sealed class BranchTag
    {
        public string Branch { get; init; } = "";
    }

    private sealed class DragPayload
    {
        public List<ScriptCommand> Commands { get; init; } = new();
    }

    private readonly ObservableCollection<ScriptDocument> _scripts = new();
    private readonly InputRecorder _recorder = new();
    private readonly IFocusLocator _focusLocator = new FocusLocator();
    private readonly AppSettings _settings = AppSettings.Load();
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
    private WindowPickerWindow? _windowPicker;
    private readonly WindowManager _windowManager = new();
    private int _runIndex;
    private int _runTotal;
    private ScriptDocument? _current;
    private HotkeyManager? _hotkeys;
    private ForegroundTracker? _tracker;
    private NotifyIcon? _tray;
    private DispatcherTimer? _foregroundTimer;
    private CancellationTokenSource? _runCts;
    private bool _busy;
    private bool _suppressSync;
    private string _statusLog = "";
    private bool _exiting;

    public MainWindow()
    {
        InitializeComponent();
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

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "QMScript 自动化助手\n\n" +
            "Windows 平台宏 / 自动化工具：录制键盘鼠标、可视化编辑脚本、全局热键回放。\n\n" +
            "版本：1.0  绿色便携版 win-x64\n" +
            "脚本与设置全程本地保存，不联网。",
            "关于 QMScript", MessageBoxButton.OK, MessageBoxImage.Information);
    }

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

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        _tracker = new ForegroundTracker(hwnd);
        _hotkeys = new HotkeyManager(hwnd);
        _hotkeys.HotkeyPressed += OnHotkey;
        ApplyHotkeys();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

        _foregroundTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _foregroundTimer.Tick += (_, _) => _tracker.Refresh();
        _foregroundTimer.Start();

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
        menu.Items.Add("使用帮助", null, (_, _) => Dispatcher.Invoke(HelpMenuItem_Click, this, new RoutedEventArgs()));
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(ExitFromTray));
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "QMScript 自动化助手",
            Visible = true,
            ContextMenuStrip = menu
        };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(ToggleWindow);
    }

    private void ApplyHotkeys()
    {
        if (_hotkeys == null) return;
        var combos = new Dictionary<int, string>
        {
            [HotkeyRecord] = _settings.RecordHotkey,
            [HotkeyRun] = _settings.RunHotkey,
            [HotkeyStop] = _settings.StopHotkey,
            [HotkeyMeasure] = _settings.MeasureHotkey
        };
        var failed = _hotkeys.RegisterAll(combos);
        RecordHotkeyBox.Text = _settings.RecordHotkey;
        RunHotkeyBox.Text = _settings.RunHotkey;
        StopHotkeyBox.Text = _settings.StopHotkey;
        HotkeyHintText.Text = $"全局热键：{_settings.RecordHotkey} 录制 · {_settings.RunHotkey} 运行 · {_settings.StopHotkey} 停止 · {_settings.MeasureHotkey} 测距取点";
        HotkeyErrorText.Text = failed.Count > 0
            ? "注册失败，可能被其他软件占用：" + string.Join("、", failed.Values)
            : "";
        if (failed.Count > 0)
        {
            SetStatus("以下热键注册失败，可能被其他软件占用：" + string.Join("、", failed.Values));
        }
    }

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
        }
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
        SaveScripts();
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
        SaveScripts();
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
        SetRunBadge(true, $"运行中 0/{_runTotal}");
        if (_tray != null)
        {
            _tray.Text = "QMScript 运行中";
            _tray.Icon = SystemIcons.Warning;
        }

        try
        {
            var probe = new AppEnvironmentProbe(_tracker!, this);
            var injector = new AppInputInjector(this);
            var logger = new TextLogger(AppendLog);
            foreach (var document in runnable)
            {
                _runCts.Token.ThrowIfCancellationRequested();
                _runIndex++;
                SetRunBadge(true, $"运行中 {_runIndex}/{_runTotal}");
                SetStatus($"正在运行：{document.Name}（{_runIndex}/{_runTotal}）");
                var engine = new ScriptEngine(injector, probe, logger, this, focusLocator: _focusLocator, windowManager: _windowManager);
                var result = await engine.RunAsync(document, _runCts.Token).ConfigureAwait(true);
                SetStatus($"脚本 {document.Name} 结束：{result.Message}；执行 {result.Executed} 步，用时 {result.ElapsedMs} ms。");
            }
            SetStatus($"全部 {_runTotal} 个脚本运行结束。");
        }
        catch (OperationCanceledException)
        {
            SetStatus("运行已停止。");
        }
        finally
        {
            _statusWindow?.Close();
            _statusWindow = null;
            _runCts.Dispose();
            _runCts = null;
            _busy = false;
            SetRunBadge(false, "");
            if (_tray != null)
            {
                _tray.Text = "QMScript 自动化助手";
                _tray.Icon = SystemIcons.Application;
            }
            // 运行结束后不再显示 / 激活主窗口，保持目标应用的最后执行状态，
            // 避免抢走焦点破坏脚本执行结果。需要操作主窗口时可通过托盘图标或热键唤出。
        }
    }

    private void StopRun()
    {
        if (_runCts == null) return;
        _runCts.Cancel();
        SetStatus("已发出停止请求。");
    }

    public void Report(string scriptName, int executed, int round, int totalRounds)
    {
        Dispatcher.Invoke(() =>
        {
            _statusWindow?.Update(scriptName, executed, round, totalRounds);
            if (_tray != null) _tray.Text = $"QMScript 运行中：{scriptName} · 第 {Math.Max(1, round)}/{totalRounds} 轮";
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
                var doc = ScriptSerializer.FromJson(File.ReadAllText(file));
                if (doc != null) _scripts.Add(doc);
            }
            catch { }
        }
        if (_scripts.Count == 0)
        {
            _scripts.Add(new ScriptDocument
            {
                Name = "示例：批量录入",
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
            });
            SaveScripts();
        }
        ScriptList.ItemsSource = _scripts;
    }

    private void SaveScripts()
    {
        foreach (var script in _scripts)
        {
            string safe = string.Join("_", script.Name.Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrWhiteSpace(safe)) safe = "script";
            File.WriteAllText(Path.Combine(_scriptsDir, safe + ".json"), ScriptSerializer.ToJson(script));
        }
    }

    private void RefreshTree()
    {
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

    private void AddTreeItem(ItemCollection items, ScriptCommand command)
    {
        var item = new TreeViewItem { Header = Describe(command), Tag = command };
        items.Add(item);
        switch (command)
        {
            case LoopCommand loop:
                foreach (var child in loop.Body) AddTreeItem(item.Items, child);
                break;
            case IfCommand branch:
            {
                var thenNode = new TreeViewItem { Header = "条件成立", Tag = new BranchTag { Branch = "Then" } };
                foreach (var child in branch.Then) AddTreeItem(thenNode.Items, child);
                item.Items.Add(thenNode);
                var elseNode = new TreeViewItem { Header = "条件不成立", Tag = new BranchTag { Branch = "Else" } };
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
        SyncCodeEditor(target as ScriptBlockCommand, updateVisibility: true);
    }

    private void SyncCodeEditor(ScriptBlockCommand? block, bool updateVisibility = false)
    {
        _syncingCode = true;
        if (updateVisibility)
            CodeEditorPanel.Visibility = block == null ? Visibility.Collapsed : Visibility.Visible;
        CodeEditorBox.Text = block?.Code ?? "";
        CodeVarsHint.Text = string.IsNullOrWhiteSpace(block?.InputVars)
            ? "（无）"
            : string.Join("、", (block!.InputVars ?? "").Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0));
        _syncingCode = false;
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
        RefreshJson();
        SaveScripts();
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
    }

    private static string Describe(ScriptCommand command)
    {
        string detail = command switch
        {
            KeyCommand key => $"按键 {key.Key} ({key.Action})",
            HotkeyCommand hotkey => $"组合键 {string.Join("+", hotkey.Keys)}",
            TextCommand text => $"文本 \"{text.Value}\"",
            FocusMoveCommand focus => $"移到焦点({focus.Mode}) 偏移({focus.OffsetX},{focus.OffsetY})",
            MouseCommand mouse => mouse.Action switch
            {
                QMScript.Core.MouseAction.Move => $"鼠标移动到 ({mouse.X},{mouse.Y})",
                QMScript.Core.MouseAction.MoveRelative => $"鼠标相对移动 ({mouse.OffsetX},{mouse.OffsetY})",
                QMScript.Core.MouseAction.WheelUp or QMScript.Core.MouseAction.WheelDown => $"鼠标 {mouse.Action} x{mouse.WheelAmount}",
                _ => (mouse.X != 0 || mouse.Y != 0) ? $"鼠标 {mouse.Action} @({mouse.X},{mouse.Y})" : $"鼠标 {mouse.Action}（当前位置）"
            },
            DelayCommand delay => $"延时 {delay.Ms} ms",
            LoopCommand loop => $"循环 {loop.Count} 次",
            IfCommand branch => $"判断 {branch.Condition.Kind}",
            SetVarCommand set => $"变量 {set.Name} = {set.Expression}",
            IncVarCommand inc => $"变量 {inc.Name} += {inc.Step}",
            DecVarCommand dec => $"变量 {dec.Name} -= {dec.Step}",
            ConcatCommand concat => $"字符串 {concat.Name} = \"{concat.Template}\"",
            ScriptBlockCommand block => $"脚本块({block.Language}) → {block.OutputVar}",
            GotoCommand jump => $"跳转到 {jump.TargetLabel}",
            LabelCommand label => $"标签 {label.Name}",
            CaseCommand c => $"大小写 {c.Mode}（{c.Source}）→ {c.OutputVar}",
            BuildListCommand b => $"构建列表 {b.Name}（{(string.IsNullOrEmpty(b.Separator) ? "按行" : b.Separator)}）",
            ReadTextCommand r => $"读取文本 {r.FilePath} → {r.OutputVar}",
            ReadCsvCommand r => $"读取CSV {r.FilePath} → {r.OutputVar}（{r.OutputKind}）",
            GetItemCommand g => $"提取 {g.SourceVar}[{g.Path}] → {g.OutputVar}",
            WindowCommand w => $"窗口 {w.Action}（{w.TargetKind}）",
            SequenceCommand s => $"序列 {s.Base} {s.Start} 步长{s.Step} → {s.OutputVar}" + (s.EndMode == SequenceEndMode.ByCount ? $" ×{s.Count}" : $" 至{s.EndValue}"),
            StopCommand => "停止",
            _ => command.GetType().Name
        };
        return string.IsNullOrWhiteSpace(command.Label) ? detail : $"{command.Label} · {detail}";
    }

    private void RefreshJson()
    {
        if (_suppressSync) return;
        JsonEditor.Text = _current == null ? "" : ScriptSerializer.ToJson(_current);
    }

    private void ApplyJson(bool notify = true)
    {
        if (_current == null) return;
        var parsed = ScriptSerializer.FromJson(JsonEditor.Text);
        if (parsed == null)
        {
            if (notify) MessageBox.Show("JSON 格式不正确，请检查后重试。", "无法应用", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _suppressSync = true;
        _current.Name = parsed.Name;
        _current.Commands = parsed.Commands;
        RefreshTree();
        SaveScripts();
        _suppressSync = false;
        if (notify) SetStatus("文本编辑内容已应用到当前脚本。");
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
        20 => new WindowCommand(),
        21 => new SequenceCommand(),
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
            SaveScripts();
            SetStatus($"命令名称已修改为：{Describe(command)}");
        }
        box.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter) { Commit(); args.Handled = true; }
            else if (args.Key == Key.Escape) { item.Header = Describe(command); args.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit();
    }

    private void ScriptList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var added = e.AddedItems.Cast<object>().FirstOrDefault();
        if (ReferenceEquals(added, _current)) return;
        _current = added as ScriptDocument;
        RepeatCountBox.Text = (_current?.RepeatCount ?? 1).ToString();
        ShowProperties(null);
        RefreshTree();
        RefreshJson();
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
                SaveScripts();
                SetStatus($"脚本“{doc.Name}”已{(doc.IsSelected ? "勾选" : "取消勾选")}。");
            }
        }
        e.Handled = true;
    }

    // 点击脚本名称切换到该脚本进行编辑
    private void ScriptName_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is ScriptDocument doc)
        {
            if (!ReferenceEquals(ScriptList.SelectedItem, doc)) ScriptList.SelectedItem = doc;
            else SetStatus($"正在编辑脚本：{doc.Name}");
        }
        e.Handled = true;
    }

    private void ExpandCodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (PropertyGrid.SelectedObject is not ScriptBlockCommand block) return;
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
        SaveScripts();
        SetStatus($"脚本块代码已更新（{dialog.Code.Length} 字符）。");
    }

    private void NewScriptButton_Click(object sender, RoutedEventArgs e)
    {
        var doc = new ScriptDocument { Name = $"新脚本 {_scripts.Count + 1}" };
        _scripts.Add(doc);
        SaveScripts();
        ScriptList.SelectedItem = doc;
        SetStatus($"已创建脚本：{doc.Name}");
    }

    private void RenameScriptButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        string oldName = _current.Name;
        var dialog = new RenameDialog(oldName) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        string oldSafe = string.Join("_", oldName.Split(Path.GetInvalidFileNameChars()));
        try { File.Delete(Path.Combine(_scriptsDir, oldSafe + ".json")); }
        catch { }
        _current.Name = dialog.ScriptName;
        SaveScripts();
        ScriptList.Items.Refresh();
        RefreshJson();
        SetStatus($"脚本已重命名为：{_current.Name}");
    }

    private void CopyScriptButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null)
        {
            SetStatus("请先选择一个脚本再复制。");
            return;
        }
        try
        {
            if (EditorTabs.SelectedIndex == 1) ApplyJson(false);
            string json = ScriptSerializer.ToJson(_current);
            System.Windows.Clipboard.SetText(json);
            SetStatus($"已复制脚本“{_current.Name}”到剪贴板（JSON）。");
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
            MessageBox.Show("剪贴板内容不是有效的 QMScript 脚本 JSON。", "粘贴失败", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        _scripts.Add(doc);
        SaveScripts();
        ScriptList.SelectedItem = doc;
        SetStatus($"已粘贴脚本：{doc.Name}（{doc.Commands.Count} 条命令）。");
    }

    private void DeleteScriptButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        if (MessageBox.Show($"删除脚本“{_current.Name}”？", "确认", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        string safe = string.Join("_", _current.Name.Split(Path.GetInvalidFileNameChars()));
        _scripts.Remove(_current);
        try { File.Delete(Path.Combine(_scriptsDir, safe + ".json")); }
        catch { }
        _current = null;
        RefreshTree();
        RefreshJson();
        SaveScripts();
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

    private void CaptureHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        string slot = (sender as System.Windows.Controls.Button)?.Tag?.ToString() ?? "";
        var dialog = new KeyCaptureWindow(KeyCaptureMode.Combo, "请按下新的热键（修饰键 + 普通键）") { Owner = this };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.CapturedCombo)) return;
        switch (slot)
        {
            case "record": _settings.RecordHotkey = dialog.CapturedCombo!; break;
            case "run": _settings.RunHotkey = dialog.CapturedCombo!; break;
            case "stop": _settings.StopHotkey = dialog.CapturedCombo!; break;
        }
        RecordHotkeyBox.Text = _settings.RecordHotkey;
        RunHotkeyBox.Text = _settings.RunHotkey;
        StopHotkeyBox.Text = _settings.StopHotkey;
        SetStatus($"已捕获 {dialog.CapturedCombo}，点击“应用热键”后生效。");
    }

    private void ApplyHotkeysButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.RecordHotkey = RecordHotkeyBox.Text.Trim();
        _settings.RunHotkey = RunHotkeyBox.Text.Trim();
        _settings.StopHotkey = StopHotkeyBox.Text.Trim();
        _settings.Save();
        ApplyHotkeys();
        SetStatus("热键设置已保存并生效。");
    }

    private void RestoreDefaultsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "恢复默认设置将执行以下操作：\n\n" +
            "1. 全局热键恢复为默认值（录制 Ctrl+Alt+Shift+R / 运行 Ctrl+Alt+Shift+S / 停止 Ctrl+Alt+Shift+Q / 测距 Ctrl+Alt+Shift+M）\n" +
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
        ScriptList.Items.Refresh();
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
            e.Cancel = true;
            Hide();
            _tracker?.Refresh();
            SaveScripts();
            SetStatus("主窗口已收起到托盘；全局热键仍可使用。双击托盘图标或右键选择“显示 / 隐藏窗口”可重新打开，右键“退出”可彻底退出。");
            return;
        }

        CleanupOnExit();
    }

    private void ExitFromTray()
    {
        if (_exiting) return;
        _exiting = true;
        _runCts?.Cancel();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupOnExit()
    {
        _runCts?.Cancel();
        _statusWindow?.Close();
        _statusWindow = null;
        _foregroundTimer?.Stop();
        _hotkeys?.Dispose();
        _recorder.Dispose();
        _tray?.Dispose();
        SaveScripts();
    }
}
