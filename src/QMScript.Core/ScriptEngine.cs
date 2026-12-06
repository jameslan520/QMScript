using System.Diagnostics;

namespace QMScript.Core;

public interface IInputInjector
{
    void KeyDown(string key);
    void KeyUp(string key);
    void Press(string key);
    void Hotkey(string[] keys);
    void TypeText(string text, TextMethod method);
    void Mouse(MouseCommand command);
}

public interface IEnvironmentProbe
{
    string GetForegroundTitle();
    string GetForegroundProcess();
    string GetClipboardText();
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
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ScriptLanguage, IScriptBlockRunner> _runners;
    private int _executed;
    private string _scriptName = "";
    private int _round;
    private int _totalRounds;

    public ScriptEngine(IInputInjector injector, IEnvironmentProbe probe, IRunLogger logger,
        IRunProgress? progress = null, IEnumerable<IScriptBlockRunner>? runners = null)
    {
        _injector = injector;
        _probe = probe;
        _logger = logger;
        _progress = progress;
        _runners = (runners ?? new IScriptBlockRunner[]
        {
            new JavaScriptScriptRunner(),
            new CSharpScriptRunner()
        }).ToDictionary(r => r.Language);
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
            case MouseCommand mouse:
                _injector.Mouse(mouse);
                break;
            case DelayCommand delay:
                await DelayAsync(Math.Max(0, delay.Ms), ct).ConfigureAwait(false);
                break;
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
            case LoopCommand loop:
            {
                int count = loop.Count <= 0 ? 100000 : loop.Count;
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
            case StopCommand:
                return FlowSignal.Stop();
        }
        return FlowSignal.Next();
    }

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

    private string GetVar(string name) => _variables.TryGetValue(name, out var value) ? value : "";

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
