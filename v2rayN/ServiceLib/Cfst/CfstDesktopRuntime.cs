#nullable enable

using ServiceLib.ViewModels;

namespace ServiceLib.Cfst;

public static class CfstDesktopRuntime
{
    public const string AppName = "CFST Proxy";

    public static string? DataRoot { get; private set; }
    public static bool IsEnabled => DataRoot is not null;
    public static CfstMigrationResult Migration { get; private set; } = new(CfstMigrationStatus.NotRun);
    internal static CfstProxySessionService? Session { get; private set; }
    internal static CfstOptimizationService? Optimization { get; private set; }

    internal static bool AllowsFormalProxy => !IsEnabled || OperatingSystem.IsWindows() && Session?.AllowsFormalProxy == true;
    internal static bool IsTunActive => OperatingSystem.IsWindows() && Session?.Snapshot.IsTunActive == true;
    internal static string? ConnectedProfileId => OperatingSystem.IsWindows() ? Session?.Snapshot.ConnectedProfile?.Id : null;
    internal static bool ShouldCollectTraffic(Config config) => IsEnabled || config.GuiItem.EnableStatistics || config.GuiItem.DisplayRealTimeSpeed;

    public static (IProxySessionService Session, ICfOptimizationService Optimization) Attach(MainWindowViewModel viewModel)
    {
        if (!OperatingSystem.IsWindows() || !IsEnabled)
        {
            throw new InvalidOperationException("CFST Proxy must initialize before attaching Windows services.");
        }
        Session ??= new(viewModel);
        Optimization ??= new();
        return (Session, Optimization);
    }

    public static void Initialize()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "data");
        Directory.CreateDirectory(root);
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The CFST Proxy data directory cannot be a reparse point.");

        DataRoot = root;
        Migration = CfstMigration.ImportFirstRun(root);
    }
}
