using QMScript.Core;

namespace QMScript.Native;

public sealed class InputInjector : IInputInjector
{
    public void KeyDown(string key) => Win32.SendKey(key, false);

    public void KeyUp(string key) => Win32.SendKey(key, true);

    public void Press(string key)
    {
        Win32.SendKey(key, false);
        Win32.SendKey(key, true);
    }

    public void Hotkey(string[] keys)
    {
        if (keys == null || keys.Length == 0) return;
        var modifiers = keys.Where(k => Win32.IsModifier(Win32.ToVk(k))).ToArray();
        var main = keys.LastOrDefault(k => !Win32.IsModifier(Win32.ToVk(k)));
        foreach (var mod in modifiers) Win32.SendKey(mod, false);
        if (!string.IsNullOrEmpty(main)) Press(main!);
        foreach (var mod in modifiers.Reverse()) Win32.SendKey(mod, true);
    }

    public void TypeText(string text, TextMethod method)
    {
        foreach (var ch in text)
        {
            if (ch == '\r') continue;
            if (ch == '\n') { Press("Enter"); continue; }
            Win32.SendUnicodeChar(ch);
        }
    }

    public void Mouse(MouseCommand command)
    {
        switch (command.Action)
        {
            case MouseAction.Move:
                Win32.MoveMouse(command.X, command.Y);
                break;
            case MouseAction.MoveRelative:
                Win32.MoveMouseRelative(command.OffsetX, command.OffsetY);
                break;
            case MouseAction.LeftClick:
                Click(command, "Left");
                break;
            case MouseAction.RightClick:
                Click(command, "Right");
                break;
            case MouseAction.MiddleClick:
                Click(command, "Middle");
                break;
            case MouseAction.DoubleClick:
                Click(command, "Left");
                Click(command, "Left");
                break;
            case MouseAction.LeftDown:
                Win32.MouseButton(true, "Left");
                break;
            case MouseAction.LeftUp:
                Win32.MouseButton(false, "Left");
                break;
            case MouseAction.RightDown:
                Win32.MouseButton(true, "Right");
                break;
            case MouseAction.RightUp:
                Win32.MouseButton(false, "Right");
                break;
            case MouseAction.MiddleDown:
                Win32.MouseButton(true, "Middle");
                break;
            case MouseAction.MiddleUp:
                Win32.MouseButton(false, "Middle");
                break;
            case MouseAction.WheelUp:
                Win32.MouseWheel(Math.Max(1, command.WheelAmount));
                break;
            case MouseAction.WheelDown:
                Win32.MouseWheel(-Math.Max(1, command.WheelAmount));
                break;
        }
    }

    public void MouseButtonDown(string button) => Win32.MouseButton(true, button);

    public void MouseButtonUp(string button) => Win32.MouseButton(false, button);

    private static void Click(MouseCommand command, string button)
    {
        if (command.X != 0 || command.Y != 0) Win32.MoveMouse(command.X, command.Y);
        Win32.MouseButton(true, button);
        Win32.MouseButton(false, button);
    }
}
