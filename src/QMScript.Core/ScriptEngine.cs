using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace QMScript.Core;

public interface IInputInjector
{
    void KeyDown(string key);
    void KeyUp(string key);
    void Press(string key);
    void Hotkey(string[] keys);
    void TypeText(string text, TextMethod method);
    void Mouse(MouseCommand command);
    /// <summary>按下鼠标按键（不弹起），用于单独 Down 动作或自定义按住时长的点击。</summary>
    void MouseButtonDown(string button);
    /// <summary>弹起鼠标按键，用于单独 Up 动作或自定义按住时长的点击。</summary>
    void MouseButtonUp(string button);
}

public interface IEnvironmentProbe
{
    string GetForegroundTitle();
    string GetForegroundProcess();
    string GetClipboardText();
    void SetClipboardText(string text);
}

/// <summary>窗口操作能力（由 Windows 原生层实现）。</summary>
public interface IWindowManager
{
    bool Activate(IntPtr handle);
    bool Close(IntPtr handle);
    bool Minimize(IntPtr handle);
    bool Maximize(IntPtr handle);
    bool Restore(IntPtr handle);
    bool Move(IntPtr handle, int x, int y, int width, int height);
    bool Hide(IntPtr handle);
    bool Show(IntPtr handle);
    IntPtr FindByHandle(string handleText);
    IntPtr FindByTitle(string keyword);
    IntPtr FindByProcess(string keyword);
    IntPtr Foreground();
}

/// <summary>获取键盘焦点元素在屏幕上的位置（由 Windows UI Automation 实现）。</summary>
public interface IFocusLocator
{
    bool TryGetFocusPoint(FocusMoveMode mode, int timeoutMs, out int x, out int y);
}

/// <summary>定位自绘表格当前选中单元格的屏幕中心（由 Windows GDI + 窗口枚举实现）。</summary>
public interface IGridCellLocator
{
    /// <summary>按标题关键词定位表格窗格，截图识别选中框，返回其屏幕中心。message 返回诊断信息。viewClass 为数据视图类名关键词（默认 AfxWnd）。</summary>
    bool TryLocate(string titleKeyword, out int x, out int y, out string message, string viewClass = "AfxWnd");

    /// <summary>点击前复查：把表格面板恢复到前台并把键盘焦点还给数据视图，避免点击落到遮挡窗口上。</summary>
    void EnsureForeground();
}

/// <summary>读取屏幕像素颜色（由 Windows GDI 实现）。</summary>
public interface IColorProbe
{
    (int R, int G, int B) GetPixel(int x, int y);
    (int R, int G, int B) GetCursorPixel();
}

/// <summary>按 ID 或名称从用户保存的“常用文本片段”库中取出内容。</summary>
public interface ITextSnippetProvider
{
    string? Resolve(string id, string name);
}

/// <summary>
/// 运行时交互式输入：由宿主（主进程 UI 或子进程 IPC）弹出输入框。
/// 返回 null 表示用户取消；非 null 为用户输入的文本。
/// </summary>
public interface IUserInput
{
    string? Prompt(string title, string message, string defaultValue);
}

public interface IRunLogger
{
    void Log(string message);
}

public interface IRunProgress
{
    void Report(string scriptName, int executed, int round, int totalRounds);
}

public sealed class RunResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public int Executed { get; set; }
    public long ElapsedMs { get; set; }
}

public sealed class ScriptEngine
{
    private readonly IInputInjector _injector;
    private readonly IEnvironmentProbe _probe;
    private readonly IRunLogger _logger;
    private readonly IRunProgress? _progress;
    private readonly IFocusLocator? _focusLocator;
    private readonly IWindowManager? _windowManager;
    private readonly IColorProbe? _colorProbe;
    private readonly IGridCellLocator? _gridCellLocator;
    private readonly ITextSnippetProvider? _textSnippetProvider;
    private readonly IUserInput? _userInput;
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ScriptLanguage, IScriptBlockRunner> _runners;
    private readonly IExternalScriptRunner _externalRunner;
    private int _executed;
    private string _scriptName = "";
    private int _round;
    private int _totalRounds;

    public ScriptEngine(IInputInjector injector, IEnvironmentProbe probe, IRunLogger logger,
        IRunProgress? progress = null, IEnumerable<IScriptBlockRunner>? runners = null,
        IFocusLocator? focusLocator = null, IWindowManager? windowManager = null,
        IColorProbe? colorProbe = null, ITextSnippetProvider? textSnippetProvider = null,
        IGridCellLocator? gridCellLocator = null, IUserInput? userInput = null,
        IExternalScriptRunner? externalRunner = null)
    {
        _injector = injector;
        _probe = probe;
        _logger = logger;
        _progress = progress;
        _focusLocator = focusLocator;
        _windowManager = windowManager;
        _colorProbe = colorProbe;
        _gridCellLocator = gridCellLocator;
        _textSnippetProvider = textSnippetProvider;
        _userInput = userInput;
        _runners = (runners ?? new IScriptBlockRunner[]
        {
            new JavaScriptScriptRunner(),
            new CSharpScriptRunner()
        }).ToDictionary(r => r.Language);
        _externalRunner = externalRunner ?? new ExternalScriptRunner();
    }

    public async Task<RunResult> RunAsync(ScriptDocument document, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        _executed = 0;
        try
        {
            int repeat = document.RepeatCount <= 0 ? 100000 : document.RepeatCount;
            _scriptName = document.Name;
            _totalRounds = repeat;
            _round = 0;
            _progress?.Report(_scriptName, 0, 0, repeat);
            _logger.Log($"开始运行：{document.Name}；重复 {document.RepeatCount} 次；目标窗口：{_probe.GetForegroundTitle()}");
            FlowSignal signal = FlowSignal.Next();
            for (int round = 1; round <= repeat; round++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _round = round;
                _variables.Clear();
                _variables["i"] = "0";
                if (repeat > 1) _logger.Log($"第 {round}/{repeat} 轮");
                signal = await ExecuteBlockAsync(document.Commands, cancellationToken).ConfigureAwait(false);
                if (signal.Kind == FlowKind.Stop) break;
            }
            sw.Stop();
            if (signal.Kind == FlowKind.Stop)
            {
                return new RunResult { Success = true, Message = "脚本已手动停止", Executed = _executed, ElapsedMs = sw.ElapsedMilliseconds };
            }
            return new RunResult { Success = true, Message = "运行完成", Executed = _executed, ElapsedMs = sw.ElapsedMilliseconds };
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new RunResult { Success = false, Message = "已取消", Executed = _executed, ElapsedMs = sw.ElapsedMilliseconds };
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.Log($"运行异常：{ex.Message}");
            return new RunResult { Success = false, Message = ex.Message, Executed = _executed, ElapsedMs = sw.ElapsedMilliseconds };
        }
    }

    private async Task<FlowSignal> ExecuteBlockAsync(List<ScriptCommand> block, CancellationToken ct)
    {
        for (int i = 0; i < block.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var command = block[i];
            if (!command.Enabled) continue;

            if (command is LabelCommand label)
            {
                _logger.Log($"标签：{label.Name}");
                continue;
            }

            var signal = await ExecuteCommandAsync(command, ct).ConfigureAwait(false);
            if (signal.Kind == FlowKind.Stop) return signal;
            if (signal.Kind == FlowKind.Goto)
            {
                int target = FindLabel(block, signal.Label!);
                if (target >= 0)
                {
                    i = target - 1;
                    continue;
                }
                return signal;
            }
        }
        return FlowSignal.Next();
    }

    private async Task<FlowSignal> ExecuteCommandAsync(ScriptCommand command, CancellationToken ct)
    {
        _executed++;
        _progress?.Report(_scriptName, _executed, _round, _totalRounds);
        if (!string.IsNullOrWhiteSpace(command.Label)) _logger.Log(command.Label);

        switch (command)
        {
            case KeyCommand key:
                if (key.Action == KeyAction.Down) _injector.KeyDown(key.Key);
                else if (key.Action == KeyAction.Up) _injector.KeyUp(key.Key);
                else _injector.Press(key.Key);
                break;
            case HotkeyCommand hotkey:
                _injector.Hotkey(hotkey.Keys);
                break;
            case TextCommand text:
                _injector.TypeText(StringEvaluator.Concat(text.Value, GetVar, text.TrimVariables), text.Method);
                break;
            case TextSnippetCommand snippet:
                ExecuteTextSnippet(snippet);
                break;
            case InputCommand input:
                if (ExecuteInput(input)) return FlowSignal.Stop();
                break;
            case MouseCommand mouse:
                await ExecuteMouseAsync(mouse, ct).ConfigureAwait(false);
                break;
            case FocusMoveCommand focus:
            {
                if (_focusLocator == null ||
                    !_focusLocator.TryGetFocusPoint(focus.Mode, focus.TimeoutMs, out int fx, out int fy))
                {
                    _logger.Log("焦点定位失败：未获取到有效的焦点位置，已跳过。");
                    break;
                }
                int tx = fx + focus.OffsetX;
                int ty = fy + focus.OffsetY;
                _injector.Mouse(new MouseCommand { Action = MouseAction.Move, X = tx, Y = ty });
                _logger.Log($"焦点定位 → ({tx},{ty})");
                break;
            }
            case GridCellClickCommand gridClick:
            {
                string title = StringEvaluator.Concat(gridClick.TableTitle, GetVar, false);
                string viewClass = StringEvaluator.Concat(gridClick.ViewClass, GetVar, false);
                if (string.IsNullOrWhiteSpace(viewClass)) viewClass = "AfxWnd";
                int gx = 0, gy = 0;
                string gmsg = "未初始化表格焦点定位器";
                if (_gridCellLocator == null ||
                    !_gridCellLocator.TryLocate(title, out gx, out gy, out gmsg, viewClass))
                {
                    _logger.Log($"表格焦点定位失败：{gmsg}（标题“{title}”）。");
                    if (!gridClick.ContinueOnError) throw new InvalidOperationException(gmsg);
                    break;
                }
                // 先把鼠标移到选中框，稍作停顿让目标窗口（如 MFC 自绘表格）处理 WM_MOUSEMOVE，
                // 否则首次从远处瞬移后立刻点击会落在旧位置，导致表格选中框丢失、焦点跑掉。
                _injector.Mouse(new MouseCommand { Action = MouseAction.Move, X = gx, Y = gy });
                int delay = Math.Max(0, gridClick.DelayBeforeClickMs);
                if (gridClick.ClickButton != GridClickButton.None && delay > 0)
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                if (gridClick.ClickButton == GridClickButton.None)
                {
                    _logger.Log($"表格焦点定位 → ({gx},{gy}) 仅移动未点击（标题“{title}”：{gmsg}）");
                }
                else
                {
                    // 定位到点击之间若有延时（或弹窗刚关闭），前台可能被其它窗口抢走；
                    // 点击前再复查一次前台与数据视图焦点，保证点击落在目标表格上。
                    _gridCellLocator.EnsureForeground();
                    var click = gridClick.ClickButton switch
                    {
                        GridClickButton.Right => MouseAction.RightClick,
                        GridClickButton.Double => MouseAction.DoubleClick,
                        _ => MouseAction.LeftClick
                    };
                    // X/Y 保持 0：Click 内部便不再二次瞬移，直接在刚移动到的当前位置点击。
                    int hold = Math.Max(0, gridClick.DownUpDelayMs);
                    if (hold > 0)
                    {
                        string gridButton = gridClick.ClickButton == GridClickButton.Right ? "Right" : "Left";
                        int times = gridClick.ClickButton == GridClickButton.Double ? 2 : 1;
                        for (int n = 0; n < times; n++)
                        {
                            _injector.MouseButtonDown(gridButton);
                            await DelayAsync(hold, ct).ConfigureAwait(false);
                            _injector.MouseButtonUp(gridButton);
                        }
                    }
                    else
                    {
                        _injector.Mouse(new MouseCommand { Action = click, X = 0, Y = 0 });
                    }
                    _logger.Log($"表格焦点定位 → ({gx},{gy}) 已{click}{(hold > 0 ? $"（按住 {hold}ms）" : "")}（标题“{title}”：{gmsg}）");
                }
                break;
            }
            case DelayCommand delay:
            {
                int ms = delay.Ms;
                if (!string.IsNullOrWhiteSpace(delay.MsExpression))
                {
                    try
                    {
                        ms = (int)Math.Round(ExpressionEvaluator.EvaluateNumber(delay.MsExpression, GetVar));
                    }
                    catch (Exception ex)
                    {
                        _logger.Log($"延时表达式计算失败：{ex.Message}，改用 Ms = {delay.Ms}");
                        ms = delay.Ms;
                    }
                }
                await DelayAsync(Math.Max(0, ms), ct).ConfigureAwait(false);
                break;
            }
            case SetVarCommand setVar:
                _variables[setVar.Name] = ExpressionEvaluator.Evaluate(setVar.Expression, GetVar);
                _logger.Log($"变量 {setVar.Name} = {_variables[setVar.Name]}");
                break;
            case IncVarCommand inc:
            {
                double step = ExpressionEvaluator.EvaluateNumber(inc.Step, GetVar);
                double current = ExpressionEvaluator.NumberOf(GetVar(inc.Name), inc.Name);
                _variables[inc.Name] = ExpressionEvaluator.Format(current + step);
                _logger.Log($"变量 {inc.Name} += {step} = {_variables[inc.Name]}");
                break;
            }
            case DecVarCommand dec:
            {
                double step = ExpressionEvaluator.EvaluateNumber(dec.Step, GetVar);
                double current = ExpressionEvaluator.NumberOf(GetVar(dec.Name), dec.Name);
                _variables[dec.Name] = ExpressionEvaluator.Format(current - step);
                _logger.Log($"变量 {dec.Name} -= {step} = {_variables[dec.Name]}");
                break;
            }
            case ConcatCommand concat:
                _variables[concat.Name] = StringEvaluator.Concat(concat.Template, GetVar, concat.TrimValues);
                _logger.Log($"字符串 {concat.Name} = \"{_variables[concat.Name]}\"");
                break;
            case ScriptBlockCommand block:
                RunScriptBlock(block, ct);
                break;
            case ExternalScriptCommand externalBlock:
                RunExternalScript(externalBlock, ct);
                break;
            case LoopCommand loop:
            {
                int count = loop.Count;
                if (!string.IsNullOrWhiteSpace(loop.CountExpression))
                {
                    try
                    {
                        count = (int)Math.Round(ExpressionEvaluator.EvaluateNumber(loop.CountExpression, GetVar));
                    }
                    catch (Exception ex)
                    {
                        _logger.Log($"循环次数表达式计算失败：{ex.Message}，改用 Count = {loop.Count}");
                        count = loop.Count;
                    }
                }
                if (count <= 0) count = 100000;
                for (int i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    _variables[loop.IndexVar] = i.ToString();
                    var inner = await ExecuteBlockAsync(loop.Body, ct).ConfigureAwait(false);
                    if (inner.Kind != FlowKind.Next) return inner;
                    if (loop.WaitMs > 0) await DelayAsync(loop.WaitMs, ct).ConfigureAwait(false);
                }
                break;
            }
            case IfCommand branch:
            {
                bool result = EvaluateCondition(branch.Condition);
                _logger.Log($"判断结果：{result}");
                var target = result ? branch.Then : branch.Else;
                var inner = await ExecuteBlockAsync(target, ct).ConfigureAwait(false);
                if (inner.Kind != FlowKind.Next) return inner;
                break;
            }
            case GotoCommand jump:
                return FlowSignal.Goto(jump.TargetLabel);
            case CaseCommand caseCommand:
                ExecuteCase(caseCommand);
                break;
            case BuildListCommand buildList:
                ExecuteBuildList(buildList);
                break;
            case ReadTextCommand readText:
                ExecuteReadText(readText);
                break;
            case ReadCsvCommand readCsv:
                ExecuteReadCsv(readCsv);
                break;
            case GetItemCommand getItem:
                ExecuteGetItem(getItem);
                break;
            case CountCommand count:
                ExecuteCount(count);
                break;
            case WindowCommand windowCommand:
                ExecuteWindowCommand(windowCommand);
                break;
            case SequenceCommand sequence:
                ExecuteSequence(sequence);
                break;
            case GetColorCommand getColor:
                ExecuteGetColor(getColor);
                break;
            case PasswordCommand password:
                ExecuteGeneratePassword(password);
                break;
            case StopCommand:
                return FlowSignal.Stop();
        }
        return FlowSignal.Next();
    }

    /// <summary>
    /// 执行鼠标命令。单独的按下/弹起动作，以及“点击时按下与弹起之间的延时”在此编排。
    /// 延时使用可取消的异步等待，避免阻塞 UI 线程导致“停止”按钮无响应。
    /// </summary>
    private async Task ExecuteMouseAsync(MouseCommand command, CancellationToken ct)
    {
        // 鼠标命令日志带上前台窗口：点击失效时能立刻区分“焦点跑掉”还是“落点不对”。
        void TraceMouse(string detail)
        {
            string fg = "";
            try { fg = _probe.GetForegroundTitle(); } catch { }
            _logger.Log($"鼠标 {detail}｜前台：{(string.IsNullOrWhiteSpace(fg) ? "未知" : fg)}");
        }

        static string? ButtonOf(MouseAction action) => action switch
        {
            MouseAction.LeftDown or MouseAction.LeftUp => "Left",
            MouseAction.RightDown or MouseAction.RightUp => "Right",
            MouseAction.MiddleDown or MouseAction.MiddleUp => "Middle",
            _ => null
        };

        bool hasPosition = command.X != 0 || command.Y != 0;
        string? button = ButtonOf(command.Action);
        if (button != null)
        {
            // 填了 X/Y 就先移动到该位置再按下/弹起；X/Y 均为 0 则直接在当前光标位置操作。
            if (hasPosition)
                _injector.Mouse(new MouseCommand { Action = MouseAction.Move, X = command.X, Y = command.Y });
            bool down = command.Action is MouseAction.LeftDown or MouseAction.RightDown or MouseAction.MiddleDown;
            if (down) _injector.MouseButtonDown(button);
            else _injector.MouseButtonUp(button);
            TraceMouse($"{button} {(down ? "按下" : "弹起")}{(hasPosition ? $" @({command.X},{command.Y})" : "（当前位置）")}");
            return;
        }

        // 带按下/弹起延时的点击：Down → 延时 → Up（双击重复两次）。
        int delay = Math.Max(0, command.DownUpDelayMs);
        bool isClick = command.Action is MouseAction.LeftClick or MouseAction.RightClick
            or MouseAction.MiddleClick or MouseAction.DoubleClick;
        if (isClick && delay > 0)
        {
            string clickButton = command.Action switch
            {
                MouseAction.RightClick => "Right",
                MouseAction.MiddleClick => "Middle",
                _ => "Left"
            };
            int times = command.Action == MouseAction.DoubleClick ? 2 : 1;
            if (hasPosition)
                _injector.Mouse(new MouseCommand { Action = MouseAction.Move, X = command.X, Y = command.Y });
            for (int n = 0; n < times; n++)
            {
                _injector.MouseButtonDown(clickButton);
                await DelayAsync(delay, ct).ConfigureAwait(false);
                _injector.MouseButtonUp(clickButton);
            }
            TraceMouse($"{command.Action} {(hasPosition ? $"@({command.X},{command.Y})" : "（当前位置）")} 按下/弹起间隔 {delay}ms");
            return;
        }

        // 其余动作（含延时为 0 的点击，保持原有行为）交给注入器执行。
        _injector.Mouse(command);
        if (command.Action is MouseAction.LeftClick or MouseAction.RightClick or MouseAction.MiddleClick or MouseAction.DoubleClick)
            TraceMouse($"{command.Action} {(hasPosition ? $"@({command.X},{command.Y})" : "（当前位置）")}（立即弹起）");
    }

    private void ExecuteCase(CaseCommand command)
    {
        string source = command.Source switch
        {
            CaseSourceKind.Variable => GetVar(command.VariableName),
            CaseSourceKind.Literal => StringEvaluator.Concat(command.Literal, GetVar, false),
            _ => _probe.GetClipboardText()
        };
        string result = command.Mode switch
        {
            TextCaseMode.Upper => source.ToUpperInvariant(),
            TextCaseMode.Lower => source.ToLowerInvariant(),
            TextCaseMode.Title => ToTitleCase(source),
            _ => source
        };
        if (!string.IsNullOrEmpty(command.OutputVar)) _variables[command.OutputVar] = result;
        if (command.Source == CaseSourceKind.Clipboard && command.PasteBack)
        {
            if (!command.KeepClipboard) _probe.SetClipboardText(result);
            _injector.Hotkey(new[] { "Ctrl", "V" });
        }
        else if (!command.KeepClipboard)
        {
            _probe.SetClipboardText(result);
        }
        _logger.Log($"大小写转换（{command.Mode}）→ {(command.OutputVar.Length > 0 ? command.OutputVar + " = " : "")}\"{Truncate(result)}\"");
    }

    private static string ToTitleCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        bool newWord = true;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c)) { sb.Append(c); newWord = true; }
            else if (newWord) { sb.Append(char.ToUpperInvariant(c)); newWord = false; }
            else sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private void ExecuteBuildList(BuildListCommand command)
    {
        IEnumerable<string> items;
        if (!string.IsNullOrEmpty(command.Source))
        {
            string raw = StringEvaluator.Concat(command.Source, GetVar, false);
            items = string.IsNullOrEmpty(command.Separator)
                ? raw.Split(new[] { '\r', '\n' }, StringSplitOptions.None)
                : raw.Split(new[] { NormalizeDelimiter(command.Separator) }, StringSplitOptions.None);
        }
        else
        {
            items = command.Lines ?? Array.Empty<string>();
        }
        if (command.TrimItems) items = items.Select(s => s.Trim());
        if (command.SkipEmpty) items = items.Where(s => s.Length > 0);
        var materialized = items.ToList();
        _variables[command.Name] = DataValues.BuildList(materialized, command.ElementType);
        _logger.Log($"列表 {command.Name} 已构建，元素数 = {materialized.Count}");
    }

    private void ExecuteSequence(SequenceCommand command)
    {
        try
        {
            long start = (long)Math.Round(ExpressionEvaluator.EvaluateNumber(command.Start, GetVar));
            long step = (long)Math.Round(ExpressionEvaluator.EvaluateNumber(command.Step, GetVar));
            if (step == 0)
            {
                _logger.Log($"序列 {command.OutputVar} 生成失败：步长不能为 0。");
                return;
            }

            int count;
            if (command.EndMode == SequenceEndMode.ByEnd)
            {
                long end = (long)Math.Round(ExpressionEvaluator.EvaluateNumber(command.EndValue, GetVar));
                if ((step > 0 && end < start) || (step < 0 && end > start))
                {
                    _logger.Log($"序列 {command.OutputVar} 生成 0 项：结束值与起始值/步长方向不一致。");
                    _variables[command.OutputVar] = DataValues.BuildList(new List<string>(), DataElementType.String);
                    return;
                }
                long span = (end - start) / step;
                if (span < 0) span = 0;
                if (span > int.MaxValue - 1) span = int.MaxValue - 1;
                count = (int)span + 1;
            }
            else
            {
                count = command.Count;
                if (!string.IsNullOrWhiteSpace(command.CountExpression))
                {
                    try
                    {
                        count = (int)Math.Round(ExpressionEvaluator.EvaluateNumber(command.CountExpression, GetVar));
                    }
                    catch (Exception ex)
                    {
                        _logger.Log($"序列数量表达式计算失败：{ex.Message}，改用 Count = {command.Count}");
                        count = command.Count;
                    }
                }
            }
            if (count < 0) count = 0;
            if (count > 100000) count = 100000; // 防止误操作生成过多

            string prefix = StringEvaluator.Concat(command.Prefix ?? "", GetVar, false);
            string suffix = StringEvaluator.Concat(command.Suffix ?? "", GetVar, false);
            var values = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                long v = start + step * i;
                string num = command.Base switch
                {
                    SequenceBase.Octal => Convert.ToString(v, 8),
                    SequenceBase.Hexadecimal => (command.UppercaseHex ? Convert.ToString(v, 16).ToUpperInvariant() : Convert.ToString(v, 16).ToLowerInvariant()),
                    _ => v.ToString()
                };
                values.Add(prefix + num + suffix);
            }
            _variables[command.OutputVar] = DataValues.BuildList(values, DataElementType.String);
            _logger.Log($"序列 {command.OutputVar} 已生成 {count} 项（{command.Base}，{prefix}…{suffix}）：{string.Join(", ", values.Take(5))}{(count > 5 ? " …" : "")}");
        }
        catch (Exception ex)
        {
            _logger.Log($"序列 {command.OutputVar} 生成失败：{ex.Message}");
        }
    }

    private void ExecuteTextSnippet(TextSnippetCommand command)
    {
        string? content = _textSnippetProvider?.Resolve(command.SnippetId, command.SnippetName);
        bool fromLibrary = content != null;
        if (!fromLibrary)
        {
            content = command.FallbackText ?? "";
            if (content.Length == 0)
            {
                _logger.Log($"文本片段 [{command.Category}/{command.SnippetName}] 未找到，且脚本内没有内容快照，已跳过。");
                return;
            }
        }

        string text = StringEvaluator.Concat(content, GetVar, command.TrimVariables);
        _injector.TypeText(text, command.Method);
        _logger.Log($"文本片段 [{command.Category}/{command.SnippetName}] 已输出（{(fromLibrary ? "片段库" : "脚本快照")}，{command.Method}）：\"{Truncate(text)}\"");
    }

    /// <summary>弹出输入提示，把结果写入变量。返回 true 表示用户取消且要求停止脚本。</summary>
    private bool ExecuteInput(InputCommand command)
    {
        string title = StringEvaluator.Concat(command.Title ?? "", GetVar, false);
        string prompt = StringEvaluator.Concat(command.Prompt ?? "", GetVar, false);
        string defaultValue = StringEvaluator.Concat(command.DefaultValue ?? "", GetVar, false);

        string? value;
        try
        {
            value = _userInput?.Prompt(title, prompt, defaultValue);
        }
        catch (Exception ex)
        {
            value = null;
            _logger.Log($"输入弹窗异常：{ex.Message}");
        }

        if (value == null)
        {
            // 用户取消（或宿主不支持输入）：按 OnCancel 决定写入默认值还是停止脚本
            _logger.Log($"输入已取消：{prompt}");
            if (command.OnCancel == InputCancelBehavior.StopScript) return true;
            _variables[command.OutputVar] = defaultValue;
            _logger.Log($"输入 {command.OutputVar} 采用默认值 \"{defaultValue}\"");
            return false;
        }

        if (command.TrimValue) value = value.Trim();
        _variables[command.OutputVar] = value;
        _logger.Log($"输入 {command.OutputVar} = \"{value}\"");
        return false;
    }

    private void ExecuteGeneratePassword(PasswordCommand command)
    {
        try
        {
            var options = new PasswordOptions
            {
                Kinds = command.CharKinds,
                CustomChars = StringEvaluator.Concat(command.CustomChars ?? "", GetVar, false),
                Length = command.Length,
                Count = command.Count,
                ExcludeAmbiguous = command.ExcludeAmbiguous,
                EnsureEachType = command.EnsureEachType,
                SpecialCount = command.SpecialCount,
                CountTarget = command.CountTarget
            };
            string[] passwords = PasswordGenerator.Generate(options, out int effectiveLength);
            if (!string.IsNullOrEmpty(command.OutputVar))
                _variables[command.OutputVar] = DataValues.BuildList(passwords, DataElementType.String);
            string preview = string.Join(", ", passwords.Take(3));
            _logger.Log($"密码 {command.OutputVar} 已生成 {passwords.Length} 个（长度 {effectiveLength}，类型 {options.Kinds}）：{preview}{(passwords.Length > 3 ? " …" : "")}");
        }
        catch (Exception ex)
        {
            _logger.Log($"密码 {command.OutputVar} 生成失败：{ex.Message}");
        }
    }

    private void ExecuteGetColor(GetColorCommand command)
    {
        if (_colorProbe == null)
        {
            _logger.Log($"取色 {command.OutputVar} 失败：当前环境不支持屏幕取色。");
            return;
        }
        try
        {
            int x = 0, y = 0;
            (int R, int G, int B) pixel;
            if (command.UseCursor)
            {
                pixel = _colorProbe.GetCursorPixel();
            }
            else
            {
                x = (int)Math.Round(ExpressionEvaluator.EvaluateNumber(command.X, GetVar));
                y = (int)Math.Round(ExpressionEvaluator.EvaluateNumber(command.Y, GetVar));
                pixel = _colorProbe.GetPixel(x, y);
            }
            var (r, g, b) = pixel;
            string value = command.Format switch
            {
                ColorValueFormat.Rgb => $"{r},{g},{b}",
                ColorValueFormat.DecimalRgb => (r * 65536 + g * 256 + b).ToString(CultureInfo.InvariantCulture),
                ColorValueFormat.Bgr => (b * 65536 + g * 256 + r).ToString(CultureInfo.InvariantCulture),
                _ => $"#{r:X2}{g:X2}{b:X2}"
            };
            _variables[command.OutputVar] = value;
            string where = command.UseCursor ? "当前光标" : $"({x},{y})";
            _logger.Log($"取色 {where} = #{r:X2}{g:X2}{b:X2}，已写入变量 {command.OutputVar} = {value}");
        }
        catch (Exception ex)
        {
            _logger.Log($"取色 {command.OutputVar} 失败：{ex.Message}");
        }
    }

    private static char NormalizeDelimiter(string delimiter)
    {
        string d = (delimiter ?? "").Trim();
        if (d.Length == 0) return ',';
        return d == "\\t" || d == "\t" ? '\t' : d[0];
    }

    private void ExecuteReadText(ReadTextCommand command)
    {
        try
        {
            string path = StringEvaluator.Concat(command.FilePath, GetVar, false);
            var lines = new List<string>();
            foreach (string raw in File.ReadLines(path))
            {
                if (command.MaxLines > 0 && lines.Count >= command.MaxLines) break;
                string line = command.TrimLines ? raw.Trim() : raw;
                if (command.SkipEmptyLines && string.IsNullOrWhiteSpace(line)) continue;
                lines.Add(line);
            }
            _variables[command.OutputVar] = DataValues.BuildList(lines, DataElementType.String);
            _logger.Log($"读取文本 {Path.GetFileName(path)} → {command.OutputVar}，共 {lines.Count} 行");
        }
        catch (Exception ex)
        {
            _logger.Log($"读取文本失败：{ex.Message}");
            if (!command.ContinueOnError) throw;
        }
    }

    private void ExecuteReadCsv(ReadCsvCommand command)
    {
        try
        {
            string path = StringEvaluator.Concat(command.FilePath, GetVar, false);
            string text = File.ReadAllText(path);
            var rows = DataValues.ParseCsv(text, command.Delimiter, command.SkipEmptyRows, command.MaxRows);
            _variables[command.OutputVar] = DataValues.CsvToJson(rows, command.OutputKind, command.HasHeader);
            _logger.Log($"读取 CSV {Path.GetFileName(path)} → {command.OutputVar}，共 {rows.Count} 行");
        }
        catch (Exception ex)
        {
            _logger.Log($"读取 CSV 失败：{ex.Message}");
            if (!command.ContinueOnError) throw;
        }
    }

    private void ExecuteGetItem(GetItemCommand command)
    {
        string json = GetVar(command.SourceVar);
        // Path 支持变量展开，便于循环里用 {{i}} 动态取元素，如 [{{i}}] 或 {{col}}
        string path = StringEvaluator.Concat(command.Path, GetVar, false);
        string? value = DataValues.GetByPath(json, path);
        if (string.IsNullOrEmpty(value)) value = StringEvaluator.Concat(command.DefaultValue, GetVar, false);
        if (command.NormalizeNumber && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
            value = ExpressionEvaluator.Format(n);
        _variables[command.OutputVar] = value ?? "";
        _logger.Log($"提取 {command.SourceVar} 路径 {path} → {command.OutputVar} = \"{Truncate(value ?? "")}\"");
    }

    private void ExecuteCount(CountCommand command)
    {
        string json = GetVar(command.SourceVar);
        string path = StringEvaluator.Concat(command.Path ?? "", GetVar, false);
        int length = DataValues.GetLength(json, path);
        string result = length < 0 ? StringEvaluator.Concat(command.DefaultValue, GetVar, false) : length.ToString(CultureInfo.InvariantCulture);
        _variables[command.OutputVar] = result;
        _logger.Log($"取长度 {command.SourceVar} 路径 {path} → {command.OutputVar} = {result}");
    }

    private void ExecuteWindowCommand(WindowCommand command)
    {
        if (_windowManager == null) { _logger.Log("窗口操作失败：未初始化窗口管理器。"); return; }
        IntPtr handle = command.TargetKind switch
        {
            WindowTargetKind.Handle => _windowManager.FindByHandle(StringEvaluator.Concat(command.Handle, GetVar, false)),
            WindowTargetKind.TitleContains => _windowManager.FindByTitle(StringEvaluator.Concat(command.Keyword, GetVar, false)),
            WindowTargetKind.ProcessContains => _windowManager.FindByProcess(StringEvaluator.Concat(command.Keyword, GetVar, false)),
            _ => _windowManager.Foreground()
        };
        if (handle == IntPtr.Zero)
        {
            _logger.Log($"窗口操作失败：未找到目标窗口（{command.TargetKind}）。");
            if (!command.ContinueOnError) throw new InvalidOperationException("未找到目标窗口");
            return;
        }
        bool ok = command.Action switch
        {
            WindowAction.Activate => _windowManager.Activate(handle),
            WindowAction.Close => _windowManager.Close(handle),
            WindowAction.Minimize => _windowManager.Minimize(handle),
            WindowAction.Maximize => _windowManager.Maximize(handle),
            WindowAction.Restore => _windowManager.Restore(handle),
            WindowAction.Move or WindowAction.Resize or WindowAction.MoveResize =>
                _windowManager.Move(handle, command.X, command.Y, command.Width, command.Height),
            WindowAction.Hide => _windowManager.Hide(handle),
            WindowAction.Show => _windowManager.Show(handle),
            _ => false
        };
        _logger.Log($"窗口操作 {command.Action} (句柄 {handle.ToInt64()}) → {(ok ? "成功" : "失败")}");
    }

    private static string Truncate(string text) => text.Length > 80 ? text[..80] + "..." : text;

    private void RunScriptBlock(ScriptBlockCommand block, CancellationToken ct)
    {
        if (!_runners.TryGetValue(block.Language, out var runner))
            throw new InvalidOperationException($"不支持的脚本语言：{block.Language}");
        try
        {
            string result = runner.Run(block, _variables, ct);
            _variables[block.OutputVar] = result;
            _logger.Log($"脚本块（{block.Language}）→ {block.OutputVar} = \"{result}\"");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.Log($"脚本块（{block.Language}）执行失败：{ex.Message}");
        }
    }

    private void RunExternalScript(ExternalScriptCommand block, CancellationToken ct)
    {
        try
        {
            string result = _externalRunner.Run(block, _variables, ct);
            _variables[block.OutputVar] = result;
            _logger.Log($"外部脚本（{block.Preset}）→ {block.OutputVar} = \"{Truncate(result)}\"");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.Log($"外部脚本（{block.Preset}）执行失败：{ex.Message}");
        }
    }

    private bool EvaluateCondition(ConditionSpec spec)
    {
        return spec.Kind switch
        {
            ConditionKind.Always => true,
            ConditionKind.WindowTitleContains => Contains(_probe.GetForegroundTitle(), spec.Value),
            ConditionKind.ForegroundProcessContains => Contains(_probe.GetForegroundProcess(), spec.Value),
            ConditionKind.VariableEquals => CompareEqual(GetVar(spec.VarName), spec.Expected),
            ConditionKind.VariableGreaterThan => TryNumber(GetVar(spec.VarName), out var left) && TryNumber(spec.Expected, out var right) && left > right,
            ConditionKind.ExpressionTrue => IsExpressionTrue(spec.Value),
            ConditionKind.ClipboardContains => Contains(_probe.GetClipboardText(), spec.Value),
            _ => false
        };
    }

    private static bool CompareEqual(string actual, string expected)
    {
        // 数值相等按数值比较（支持 1 与 1.0），否则按字符串比较
        if (TryNumber(actual, out var a) && TryNumber(expected, out var b)) return Math.Abs(a - b) < 1e-9;
        return actual == expected;
    }

    private bool IsExpressionTrue(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return false;
        try
        {
            return Math.Abs(ExpressionEvaluator.EvaluateNumber(expression, GetVar)) > 1e-9;
        }
        catch (FormatException ex)
        {
            _logger.Log($"表达式判断失败：{ex.Message}");
            return false;
        }
    }

    private static bool TryNumber(string text, out double value)
    {
        string t = (text ?? "").Trim();
        if (t.Length == 0) { value = 0; return false; }
        if (double.TryParse(t, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value)) return true;
        value = 0;
        return false;
    }

    private static bool Contains(string source, string value) =>
        !string.IsNullOrWhiteSpace(value) && source.Contains(value, StringComparison.OrdinalIgnoreCase);

    private string GetVar(string name)
    {
        // 支持路径语法：{{list[0]}}、{{rows[1].name}}、{{dict.key}}
        // 先取根变量名，再用 DataValues 按路径从 JSON 中提取
        string trimmed = (name ?? "").Trim();
        int bracket = trimmed.IndexOf('[');
        int dot = trimmed.IndexOf('.');
        int split = bracket >= 0 ? (dot >= 0 ? Math.Min(bracket, dot) : bracket) : dot;
        if (split > 0)
        {
            string root = trimmed[..split];
            string path = trimmed[split..];
            if (_variables.TryGetValue(root, out var json))
            {
                string? extracted = DataValues.GetByPath(json, path);
                return extracted ?? "";
            }
            return "";
        }
        return _variables.TryGetValue(trimmed, out var value) ? value : "";
    }

    private static async Task DelayAsync(int ms, CancellationToken ct)
    {
        if (ms < 16)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Yield();
            }
            return;
        }
        await Task.Delay(ms, ct).ConfigureAwait(false);
    }

    private static int FindLabel(List<ScriptCommand> block, string name)
    {
        for (int i = 0; i < block.Count; i++)
        {
            if (block[i] is LabelCommand label && label.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private enum FlowKind { Next, Goto, Stop }

    private readonly record struct FlowSignal(FlowKind Kind, string? Label)
    {
        public static FlowSignal Next() => new(FlowKind.Next, null);
        public static FlowSignal Goto(string label) => new(FlowKind.Goto, label);
        public static FlowSignal Stop() => new(FlowKind.Stop, null);
    }
}
