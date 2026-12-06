using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using QMScript.Core;

namespace QMScript.Native;

public sealed class InputRecorder : IDisposable
{
    private Win32.HookProc? _keyboardProc;
    private Win32.HookProc? _mouseProc;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private readonly List<RecordedEvent> _events = new();
    private readonly Stopwatch _clock = new();
    private long _stopTicks;
    private readonly HashSet<ushort> _stopKeys = new();

    public bool IsRecording { get; private set; }

    public void Start()
    {
        if (IsRecording) return;
        _events.Clear();
        _stopTicks = 0;
        _stopKeys.Clear();
        _clock.Restart();
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
        _keyboardHook = Win32.InstallHook(Win32.WH_KEYBOARD_LL, _keyboardProc);
        _mouseHook = Win32.InstallHook(Win32.WH_MOUSE_LL, _mouseProc);
        IsRecording = _keyboardHook != IntPtr.Zero || _mouseHook != IntPtr.Zero;
    }

    public void MarkStop(IEnumerable<string>? keys = null)
    {
        _stopTicks = _clock.ElapsedTicks;
        _stopKeys.Clear();
        if (keys == null) return;
        foreach (var key in keys) _stopKeys.Add(Win32.ToVk(key));
    }

    public ScriptDocument Stop()
    {
        if (_keyboardHook != IntPtr.Zero) Win32.UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) Win32.UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = IntPtr.Zero;
        _mouseHook = IntPtr.Zero;
        _clock.Stop();
        IsRecording = false;
        return BuildScript();
    }

    private ScriptDocument BuildScript()
    {
        var commands = new List<ScriptCommand>();
        long last = 0;
        var modifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? pendingKey = null;
        (int X, int Y)? mouseDown = null;
        string mouseButton = "Left";

        var filtered = _events
            .Where(e => _stopTicks == 0 || e.Ticks < _stopTicks)
            .Where(e => !(_stopTicks > 0 && e.Ticks >= _stopTicks - Stopwatch.Frequency / 5 && _stopKeys.Contains(e.Vk)))
            .ToList();

        foreach (var ev in filtered)
        {
            if (last > 0)
            {
                long gapMs = (long)((ev.Ticks - last) * 1000.0 / Stopwatch.Frequency);
                if (gapMs >= 30) commands.Add(new DelayCommand { Ms = (int)Math.Min(gapMs, 5000) });
            }
            last = ev.Ticks;

            switch (ev.Kind)
            {
                case EventKind.KeyDown:
                {
                    string name = Win32.ToKeyName(ev.Vk);
                    if (Win32.IsModifier(ev.Vk)) { modifiers.Add(name); break; }
                    if (modifiers.Count > 0)
                    {
                        commands.Add(new HotkeyCommand { Keys = modifiers.Concat(new[] { name }).ToArray() });
                        modifiers.Clear();
                    }
                    else pendingKey = name;
                    break;
                }
                case EventKind.KeyUp:
                {
                    string name = Win32.ToKeyName(ev.Vk);
                    if (Win32.IsModifier(ev.Vk)) modifiers.Remove(name);
                    else if (pendingKey != null && pendingKey.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        commands.Add(new KeyCommand { Key = name });
                        pendingKey = null;
                    }
                    break;
                }
                case EventKind.LeftDown:
                    mouseButton = "Left"; mouseDown = (ev.X, ev.Y); break;
                case EventKind.RightDown:
                    mouseButton = "Right"; mouseDown = (ev.X, ev.Y); break;
                case EventKind.MiddleDown:
                    mouseButton = "Middle"; mouseDown = (ev.X, ev.Y); break;
                case EventKind.LeftUp:
                case EventKind.RightUp:
                case EventKind.MiddleUp:
                    if (mouseDown != null)
                    {
                        commands.Add(new MouseCommand
                        {
                            Action = mouseButton switch
                            {
                                "Right" => MouseAction.RightClick,
                                "Middle" => MouseAction.MiddleClick,
                                _ => MouseAction.LeftClick
                            },
                            X = mouseDown.Value.X,
                            Y = mouseDown.Value.Y
                        });
                        mouseDown = null;
                    }
                    break;
                case EventKind.Wheel:
                    commands.Add(new MouseCommand
                    {
                        Action = ev.Wheel > 0 ? MouseAction.WheelUp : MouseAction.WheelDown,
                        WheelAmount = Math.Abs(ev.Wheel)
                    });
                    break;
            }
        }

        return new ScriptDocument
        {
            Name = $"录制脚本 {DateTime.Now:HH-mm-ss}",
            Commands = MergeText(commands)
        };
    }

    private static List<ScriptCommand> MergeText(List<ScriptCommand> source)
    {
        var result = new List<ScriptCommand>();
        for (int i = 0; i < source.Count; i++)
        {
            if (source[i] is KeyCommand key && key.Key.Length == 1 && char.IsLetterOrDigit(key.Key[0]))
            {
                var text = new StringBuilder();
                int j = i;
                while (j < source.Count)
                {
                    if (source[j] is KeyCommand k && k.Key.Length == 1 && char.IsLetterOrDigit(k.Key[0]))
                    {
                        text.Append(k.Key);
                        j++;
                    }
                    else if (j + 1 < source.Count && source[j] is DelayCommand d && d.Ms <= 60 &&
                             source[j + 1] is KeyCommand next && next.Key.Length == 1 && char.IsLetterOrDigit(next.Key[0]))
                    {
                        j += 2;
                    }
                    else break;
                }
                if (text.Length >= 3)
                {
                    result.Add(new TextCommand { Value = text.ToString() });
                    i = j - 1;
                    continue;
                }
            }
            result.Add(source[i]);
        }
        return result;
    }

    private IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsRecording)
        {
            var data = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
            int message = wParam.ToInt32();
            if (message is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN)
                Add(new RecordedEvent { Kind = EventKind.KeyDown, Vk = (ushort)data.vkCode, Ticks = _clock.ElapsedTicks });
            else if (message is Win32.WM_KEYUP or Win32.WM_SYSKEYUP)
                Add(new RecordedEvent { Kind = EventKind.KeyUp, Vk = (ushort)data.vkCode, Ticks = _clock.ElapsedTicks });
        }
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsRecording)
        {
            var data = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);
            int message = wParam.ToInt32();
            var ev = new RecordedEvent
            {
                Ticks = _clock.ElapsedTicks,
                X = data.pt.X,
                Y = data.pt.Y,
                Wheel = (short)(data.mouseData >> 16)
            };
            ev.Kind = message switch
            {
                Win32.WM_LBUTTONDOWN => EventKind.LeftDown,
                Win32.WM_LBUTTONUP => EventKind.LeftUp,
                Win32.WM_RBUTTONDOWN => EventKind.RightDown,
                Win32.WM_RBUTTONUP => EventKind.RightUp,
                Win32.WM_MBUTTONDOWN => EventKind.MiddleDown,
                Win32.WM_MBUTTONUP => EventKind.MiddleUp,
                Win32.WM_MOUSEWHEEL => EventKind.Wheel,
                _ => EventKind.Ignore
            };
            if (ev.Kind != EventKind.Ignore) Add(ev);
        }
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void Add(RecordedEvent ev)
    {
        if (_events.Count < 20000) _events.Add(ev);
    }

    public void Dispose()
    {
        if (IsRecording) Stop();
    }

    private enum EventKind { Ignore, KeyDown, KeyUp, LeftDown, LeftUp, RightDown, RightUp, MiddleDown, MiddleUp, Wheel }

    private record struct RecordedEvent
    {
        public EventKind Kind { get; set; }
        public ushort Vk { get; set; }
        public long Ticks { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Wheel { get; set; }
    }
}
