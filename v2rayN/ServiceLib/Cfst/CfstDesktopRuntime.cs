#nullable enable

namespace ServiceLib.Cfst;

public static class CfstDesktopRuntime
{
    public const string AppName = "CFST Proxy";

    public static string? DataRoot { get; private set; }
    public static bool IsEnabled => DataRoot is not null;
    public static CfstMigrationResult Migration { get; private set; } = new(CfstMigrationStatus.NotRun);

    // Desktop preview runs alongside the user's live v2rayN. Only the explicit
    // connection service will be allowed to authorize a formal proxy session.
    internal static bool AllowsFormalProxy => !IsEnabled;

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
