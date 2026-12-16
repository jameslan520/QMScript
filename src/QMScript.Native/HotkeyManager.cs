namespace QMScript.Native;

public sealed class HotkeyManager : IDisposable
{
    private readonly IntPtr _hwnd;
    private readonly Dictionary<int, string> _hotkeys = new();

    public HotkeyManager(IntPtr hwnd) => _hwnd = hwnd;

    public event Action<int>? HotkeyPressed;

    public bool Register(int id, string combo)
    {
        // 空组合键表示"未绑定 / 禁用"，直接跳过且不算失败。
        if (string.IsNullOrWhiteSpace(combo)) return true;
        if (!TryParse(combo, out uint modifiers, out uint vk)) return false;
        bool ok = Win32.RegisterHotKey(_hwnd, id, modifiers, vk);
        if (ok) _hotkeys[id] = combo;
        return ok;
    }

    public Dictionary<int, string> RegisterAll(IReadOnlyDictionary<int, string> combos)
    {
        UnregisterAll();
        var failed = new Dictionary<int, string>();
        foreach (var pair in combos)
        {
            if (!Register(pair.Key, pair.Value)) failed[pair.Key] = pair.Value;
        }
        return failed;
    }

    public void UnregisterAll()
    {
        foreach (int id in _hotkeys.Keys.ToArray()) Win32.UnregisterHotKey(_hwnd, id);
        _hotkeys.Clear();
    }

    public void HandleMessage(IntPtr wParam)
    {
        int id = wParam.ToInt32();
        if (_hotkeys.ContainsKey(id)) HotkeyPressed?.Invoke(id);
    }

    public static bool TryParse(string combo, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(combo)) return false;
        var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        foreach (var part in parts.Take(parts.Length - 1))
        {
            modifiers |= part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => Win32.MOD_CONTROL,
                "alt" => Win32.MOD_ALT,
                "shift" => Win32.MOD_SHIFT,
                "win" => Win32.MOD_WIN,
                _ => 0
            };
        }
        vk = Win32.ToVk(parts[^1]);
        return vk != 0;
    }

    public void Dispose() => UnregisterAll();
}
