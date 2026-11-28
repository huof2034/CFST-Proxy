#nullable enable

namespace ServiceLib.Cfst;

internal static class CfstHostState
{
    public static bool OriginalIsRunning()
    {
        var processes = Process.GetProcessesByName("v2rayN");
        foreach (var process in processes)
        {
            process.Dispose();
        }
        return processes.Length > 0;
    }

    public static Config? ReadOriginalConfig()
    {
        var processes = Process.GetProcessesByName("v2rayN");
        try
        {
            if (processes.Length != 1)
            {
                return null;
            }

            var directory = Path.GetDirectoryName(processes[0].MainModule?.FileName);
            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "v2rayN", "guiConfigs");
            if (directory is not null && !File.Exists(Path.Combine(directory, "NotStoreConfigHere.txt")))
            {
                var portable = Path.Combine(directory, "guiConfigs", Global.ConfigFileName);
                if (File.Exists(portable))
                {
                    return JsonUtils.Deserialize<Config>(File.ReadAllText(portable));
                }
            }

            var fallback = Path.Combine(local, Global.ConfigFileName);
            return File.Exists(fallback) ? JsonUtils.Deserialize<Config>(File.ReadAllText(fallback)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    public static bool IsTunActive() =>
        CfstDesktopRuntime.IsTunActive ||
        ReadOriginalConfig()?.TunModeItem?.EnableTun == true ||
        NetworkInterface.GetAllNetworkInterfaces().Any(network =>
            network.OperationalStatus == OperationalStatus.Up &&
            Regex.IsMatch(network.Name + " " + network.Description, "wintun|wireguard|sing-box|mihomo|v2ray|clash|cfst", RegexOptions.IgnoreCase) &&
            network.GetIPProperties().UnicastAddresses.Any(address => address.Address.AddressFamily == AddressFamily.InterNetwork));
}
