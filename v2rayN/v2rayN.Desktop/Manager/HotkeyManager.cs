using Avalonia.Win32.Input;
using GlobalHotKeys;

namespace v2rayN.Desktop.Manager;

public sealed class HotkeyManager
{
    private static readonly Lazy<HotkeyManager> _instance = new(() => new());
    public static HotkeyManager Instance = _instance.Value;
    private readonly Dictionary<int, EGlobalHotkey> _hotkeyTriggerDic = new();
    private readonly List<string> _failedHotkeys = [];

    public IReadOnlyList<string> FailedHotkeys => _failedHotkeys;

    [SupportedOSPlatform("windows")]
    private GlobalHotKeys.HotKeyManager? _hotKeyManager;

    private Config? _config;

    private event Action<EGlobalHotkey>? _updateFunc;

    public bool IsPause { get; set; } = false;

    [SupportedOSPlatform("windows")]
    public void Init(Config config, Action<EGlobalHotkey> updateFunc)
    {
        _config = config;
        _updateFunc = updateFunc;

        Register();
    }

    public void Dispose()
    {
        if (!Utils.IsWindows())
        {
            return;
        }
        _hotKeyManager?.Dispose();
    }

    [SupportedOSPlatform("windows")]
    private void Register()
    {
        _failedHotkeys.Clear();
        if (_config?.GlobalHotkeys.Any(t => t.KeyCode > 0) != true)
        {
            return;
        }
        _hotKeyManager ??= new GlobalHotKeys.HotKeyManager();
        _hotkeyTriggerDic.Clear();

        foreach (var item in _config.GlobalHotkeys)
        {
            if (item.KeyCode is null or 0)
            {
                continue;
            }

            var vKey = KeyInterop.VirtualKeyFromKey((Key)item.KeyCode);
            var modifiers = Modifiers.None;
            if (item.Control)
            {
                modifiers |= Modifiers.Control;
            }
            if (item.Shift)
            {
                modifiers |= Modifiers.Shift;
            }
            if (item.Alt)
            {
                modifiers |= Modifiers.Alt;
            }

            var result = _hotKeyManager?.Register((VirtualKeyCode)vKey, modifiers);
            if (result?.IsSuccessful == true)
            {
                _hotkeyTriggerDic.Add(result.Id, item.EGlobalHotkey);
            }
            else
            {
                _failedHotkeys.Add($"{item.EGlobalHotkey}: {FormatShortcut(item)}");
            }
        }

        _hotKeyManager.HotKeyPressed += OnNext;
    }

    private static string FormatShortcut(KeyEventItem item)
    {
        var parts = new List<string>(4);
        if (item.Control)
        {
            parts.Add("Ctrl");
        }
        if (item.Shift)
        {
            parts.Add("Shift");
        }
        if (item.Alt)
        {
            parts.Add("Alt");
        }
        if (item.KeyCode is > 0)
        {
            parts.Add(((Key)item.KeyCode).ToString());
        }
        return string.Join("+", parts);
    }

    private void OnNext(HotKey key)
    {
        if (_updateFunc == null || IsPause)
        {
            return;
        }

        if (_hotkeyTriggerDic.TryGetValue(key.Id, out var value))
        {
            _updateFunc?.Invoke(value);
        }
    }
}
