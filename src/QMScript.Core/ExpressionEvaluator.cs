using System.Globalization;

namespace QMScript.Core;

/// <summary>
/// 安全的算术表达式求值器。支持 + - * / %、括号、一元正负号、
/// 变量 {{name}} / name，以及 abs/min/max/round/floor/ceil/sqrt/pow 函数。
/// 不执行任意代码，仅做数值运算。
/// </summary>
public static class ExpressionEvaluator
{
    /// <summary>计算表达式并返回规范化数字字符串。</summary>
    public static string Evaluate(string? expression, Func<string, string> resolveVariable)
    {
        if (string.IsNullOrWhiteSpace(expression)) return "0";
        try
        {
            var parser = new Parser(expression!, resolveVariable);
            double value = parser.ParseExpression();
            parser.SkipWhiteSpace();
            if (!parser.End) throw new FormatException($"多余内容“{parser.Remaining}”");
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new FormatException("计算结果无效");
            return Format(value);
        }
        catch (Exception ex) when (ex is FormatException or DivideByZeroException or InvalidOperationException)
        {
            throw new FormatException($"表达式“{expression}”计算失败：{ex.Message}");
        }
    }

    /// <summary>计算表达式并返回 double，失败时抛出 FormatException。</summary>
    public static double EvaluateNumber(string? expression, Func<string, string> resolveVariable)
    {
        string text = Evaluate(expression, resolveVariable);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
    }

    /// <summary>规范化数字输出：整数不带小数，小数去除尾部零。</summary>
    public static string Format(double value)
    {
        if (Math.Abs(value - Math.Round(value)) < 1e-9 && Math.Abs(value) < 9e15)
            return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        return value.ToString("0.########", CultureInfo.InvariantCulture);
    }

    /// <summary>把变量当前值解析为数字；空值视为 0，非数字抛出 FormatException。</summary>
    public static double NumberOf(string raw, string varName)
    {
        string text = (raw ?? "").Trim();
        if (text.Length == 0) return 0;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            throw new FormatException($"变量 {varName} 的值“{raw}”不是有效数字");
        return value;
    }

    private sealed class Parser
    {
        private readonly string _text;
        private readonly Func<string, string> _resolve;
        private int _pos;

        public Parser(string text, Func<string, string> resolve)
        {
            _text = text;
            _resolve = resolve;
        }

        public bool End => _pos >= _text.Length;
        public string Remaining => End ? "" : _text[_pos..];

        public void SkipWhiteSpace()
        {
            while (!End && char.IsWhiteSpace(_text[_pos])) _pos++;
        }

        public double ParseExpression()
        {
            double value = ParseTerm();
            while (true)
            {
                SkipWhiteSpace();
                if (End) break;
                char op = _text[_pos];
                if (op != '+' && op != '-') break;
                _pos++;
                double right = ParseTerm();
                value = op == '+' ? value + right : value - right;
            }
            return value;
        }

        private double ParseTerm()
        {
            double value = ParseUnary();
            while (true)
            {
                SkipWhiteSpace();
                if (End) break;
                char op = _text[_pos];
                if (op != '*' && op != '/' && op != '%') break;
                _pos++;
                double right = ParseUnary();
                value = op switch
                {
                    '*' => value * right,
                    '/' => right == 0 ? throw new DivideByZeroException("除数不能为零") : value / right,
                    _ => right == 0 ? throw new DivideByZeroException("取模的除数不能为零") : value % right
                };
            }
            return value;
        }

        private double ParseUnary()
        {
            SkipWhiteSpace();
            if (End) throw new FormatException("表达式不完整");
            if (_text[_pos] == '+') { _pos++; return ParseUnary(); }
            if (_text[_pos] == '-') { _pos++; return -ParseUnary(); }
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            SkipWhiteSpace();
            if (End) throw new FormatException("表达式不完整");
            char c = _text[_pos];

            if (c == '(')
            {
                _pos++;
                double value = ParseExpression();
                SkipWhiteSpace();
                if (End || _text[_pos] != ')') throw new FormatException("缺少右括号");
                _pos++;
                return value;
            }

            // {{变量名}} 形式
            if (c == '{' && _pos + 1 < _text.Length && _text[_pos + 1] == '{')
            {
                int close = _text.IndexOf("}}", _pos + 2, StringComparison.Ordinal);
                if (close < 0) throw new FormatException("变量缺少结束标记 }}");
                string name = _text.Substring(_pos + 2, close - _pos - 2).Trim();
                _pos = close + 2;
                if (name.Length == 0) throw new FormatException("变量名为空");
                return NumberOf(_resolve(name), name);
            }

            // 函数名或直接书写变量名
            if (char.IsLetter(c) || c == '_')
            {
                int start = _pos;
                while (!End && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] == '_')) _pos++;
                string name = _text.Substring(start, _pos - start);
                SkipWhiteSpace();
                if (!End && _text[_pos] == '(')
                {
                    _pos++;
                    var args = new List<double>();
                    SkipWhiteSpace();
                    if (!End && _text[_pos] != ')')
                    {
                        while (true)
                        {
                            args.Add(ParseExpression());
                            SkipWhiteSpace();
                            if (!End && _text[_pos] == ',') { _pos++; continue; }
                            break;
                        }
                    }
                    SkipWhiteSpace();
                    if (End || _text[_pos] != ')') throw new FormatException($"函数 {name} 缺少右括号");
                    _pos++;
                    return CallFunction(name, args);
                }
                return NumberOf(_resolve(name), name);
            }

            // 数字字面量
            int numStart = _pos;
            bool seenDigit = false, seenDot = false;
            while (!End)
            {
                char ch = _text[_pos];
                if (char.IsDigit(ch)) { seenDigit = true; _pos++; }
                else if (ch == '.' && !seenDot) { seenDot = true; _pos++; }
                else break;
            }
            if (!seenDigit) throw new FormatException($"无法识别的字符“{_text[numStart]}”");
            string number = _text.Substring(numStart, _pos - numStart);
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double result))
                throw new FormatException($"无效数字“{number}”");
            return result;
        }

        private static double CallFunction(string name, List<double> args)
        {
            return name.ToLowerInvariant() switch
            {
                "abs" when args.Count == 1 => Math.Abs(args[0]),
                "min" when args.Count >= 2 => args.Min(),
                "max" when args.Count >= 2 => args.Max(),
                "round" when args.Count == 1 => Math.Round(args[0], MidpointRounding.AwayFromZero),
                "floor" when args.Count == 1 => Math.Floor(args[0]),
                "ceil" when args.Count == 1 => Math.Ceiling(args[0]),
                "sqrt" when args.Count == 1 => Math.Sqrt(args[0]),
                "pow" when args.Count == 2 => Math.Pow(args[0], args[1]),
                _ => throw new FormatException($"未知函数或参数数量不正确：{name}")
            };
        }
    }
}
