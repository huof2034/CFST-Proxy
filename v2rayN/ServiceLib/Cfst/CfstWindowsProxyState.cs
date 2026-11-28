#nullable enable

using Microsoft.Win32;

namespace ServiceLib.Cfst;

[SupportedOSPlatform("windows")]
internal sealed class CfstWindowsProxyState
{
    private const string Settings = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private static readonly string[] SettingsNames = ["ProxyEnable", "ProxyServer", "ProxyOverride", "AutoConfigURL"];
    private readonly Dictionary<(string Path, string Name), Entry> _entries = new();

    public bool Active =>
        _entries.TryGetValue((Settings, "ProxyEnable"), out var enabled) && enabled.Value is int value && value != 0 ||
        _entries.TryGetValue((Settings, "AutoConfigURL"), out var pac) && pac.Value is string url && !string.IsNullOrEmpty(url);

    public static CfstWindowsProxyState Capture()
    {
        var result = new CfstWindowsProxyState();
        using var settings = Registry.CurrentUser.OpenSubKey(Settings);
        if (settings is not null)
        {
            result.CaptureValues(settings, Settings, SettingsNames);
        }
        var connections = Settings + @"\Connections";
        using var perConnection = Registry.CurrentUser.OpenSubKey(connections);
        if (perConnection is not null)
        {
            result.CaptureValues(perConnection, connections, perConnection.GetValueNames());
        }
        return result;
    }

    public void RestoreChanges(CfstWindowsProxyState owned)
    {
        var current = Capture();
        if (!current.SameAs(owned))
        {
            return;
        }
        foreach (var key in _entries.Keys.Union(owned._entries.Keys))
        {
            _entries.TryGetValue(key, out var original);
            owned._entries.TryGetValue(key, out var applied);
            if (Equal(original, applied))
            {
                continue;
            }

            using var registry = Registry.CurrentUser.OpenSubKey(key.Path, writable: true);
            if (registry is null)
            {
                continue;
            }
            if (original is null)
            {
                registry.DeleteValue(key.Name, throwOnMissingValue: false);
            }
            else
            {
                registry.SetValue(key.Name, original.Value, original.Kind);
            }
        }
        _ = InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
        _ = InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
    }

    public bool SameAs(CfstWindowsProxyState other) =>
        _entries.Count == other._entries.Count && _entries.All(entry =>
            other._entries.TryGetValue(entry.Key, out var value) && Equal(entry.Value, value));

    private void CaptureValues(RegistryKey registry, string path, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (registry.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is { } value)
            {
                _entries[(path, name)] = new(value, registry.GetValueKind(name));
            }
        }
    }

    private static bool Equal(Entry? left, Entry? right) =>
        left is null || right is null ? left == right :
        left.Kind == right.Kind && (left.Value, right.Value) switch
        {
            (byte[] first, byte[] second) => first.AsSpan().SequenceEqual(second),
            (string[] first, string[] second) => first.SequenceEqual(second, StringComparer.Ordinal),
            _ => Equals(left.Value, right.Value)
        };

    private sealed record Entry(object Value, RegistryValueKind Kind);

    [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InternetSetOption(IntPtr internet, int option, IntPtr buffer, int bufferLength);
}
