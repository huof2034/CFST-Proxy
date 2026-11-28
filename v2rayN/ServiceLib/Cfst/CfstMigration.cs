#nullable enable

namespace ServiceLib.Cfst;

public enum CfstMigrationStatus
{
    NotRun,
    ExistingData,
    SourceUnavailable,
    Migrated,
    Failed
}

public sealed record CfstMigrationResult(
    CfstMigrationStatus Status,
    int Profiles = 0,
    int Subscriptions = 0,
    int RoutingRules = 0,
    int DnsProfiles = 0,
    bool HasSelectedProfile = false,
    int MissingCustomFiles = 0,
    CfstIssue? Issue = null);

internal static class CfstMigration
{
    private const string ConfigFolder = "guiConfigs";
    private const string DatabaseFile = "guiNDB.db";
    private const int MaxAttempts = 3;

    public static CfstMigrationResult ImportFirstRun(string dataRoot, string? sourceDirectory = null)
    {
        var targetDirectory = Path.Combine(dataRoot, ConfigFolder);
        if (Directory.Exists(targetDirectory))
        {
            return new(CfstMigrationStatus.ExistingData);
        }

        var source = sourceDirectory ?? FindSource();
        if (source is null || !HasOriginalData(source) || Path.GetFullPath(source).Equals(
                Path.GetFullPath(targetDirectory), StringComparison.OrdinalIgnoreCase))
        {
            return new(CfstMigrationStatus.SourceUnavailable);
        }

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var staging = Path.Combine(dataRoot, $".migration-{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(staging);
                return CreateSnapshot(source, staging, targetDirectory);
            }
            catch (Exception exception) when (exception is IOException or SQLiteException or InvalidDataException or UnauthorizedAccessException)
            {
                if (Directory.Exists(targetDirectory))
                {
                    return new(CfstMigrationStatus.ExistingData);
                }

                if (attempt == MaxAttempts - 1)
                {
                    return new(CfstMigrationStatus.Failed, Issue: new("CfstMigrationSnapshotFailed"));
                }

                Thread.Sleep(125);
            }
            finally
            {
                if (Directory.Exists(staging) && !File.GetAttributes(staging).HasFlag(FileAttributes.ReparsePoint))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
        }

        throw new InvalidOperationException("Migration reached an invalid retry state.");
    }

    private static CfstMigrationResult CreateSnapshot(string source, string staging, string targetDirectory)
    {
        var originalConfig = Path.Combine(source, Global.ConfigFileName);
        var configBytes = File.ReadAllBytes(originalConfig);
        using var reader = new StreamReader(new MemoryStream(configBytes));
        var config = JsonUtils.Deserialize<Config>(reader.ReadToEnd()) ??
            throw new InvalidDataException("Original client configuration is invalid.");

        var snapshotFile = Path.Combine(staging, DatabaseFile);
        using (var original = new SQLiteConnection(Path.Combine(source, DatabaseFile), SQLiteOpenFlags.ReadOnly, false))
        {
            original.BusyTimeout = TimeSpan.FromSeconds(1);
            original.Backup(snapshotFile, "main");
        }

        if (!File.ReadAllBytes(originalConfig).AsSpan().SequenceEqual(configBytes))
        {
            throw new IOException("Original client configuration changed during migration.");
        }

        File.WriteAllBytes(Path.Combine(staging, Global.ConfigFileName), configBytes);
        CfstMigrationResult result;
        using (var snapshot = new SQLiteConnection(snapshotFile, SQLiteOpenFlags.ReadWrite, false))
        {
            if (!string.Equals(snapshot.ExecuteScalar<string>("PRAGMA quick_check"), "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("SQLite migration snapshot failed its integrity check.");
            }

            var profiles = ReadTable<ProfileItem>(snapshot);
            var hasSelectedProfile = !string.IsNullOrWhiteSpace(config.IndexId);
            if (hasSelectedProfile && !profiles.Any(profile => profile.IndexId == config.IndexId))
            {
                throw new InvalidDataException("The selected original profile is missing from the snapshot.");
            }

            var missing = CopyCustomFiles(profiles, source, staging, snapshot);
            if (File.Exists(Path.Combine(source, Global.ClashMixinConfigFileName)))
            {
                File.Copy(Path.Combine(source, Global.ClashMixinConfigFileName), Path.Combine(staging, Global.ClashMixinConfigFileName));
            }

            result = new(CfstMigrationStatus.Migrated, profiles.Count, ReadTable<SubItem>(snapshot).Count,
                ReadTable<RoutingItem>(snapshot).Count, ReadTable<DNSItem>(snapshot).Count, hasSelectedProfile, missing);
        }

        Directory.Move(staging, targetDirectory);
        return result;
    }

    private static List<T> ReadTable<T>(SQLiteConnection connection) where T : new()
    {
        if (connection.ExecuteScalar<int>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = ?", typeof(T).Name) == 0)
        {
            return [];
        }

        return connection.Table<T>().ToList();
    }

    private static int CopyCustomFiles(List<ProfileItem> profiles, string source, string staging, SQLiteConnection snapshot)
    {
        var missing = 0;
        foreach (var profile in profiles.Where(item => item.ConfigType is EConfigType.Custom or EConfigType.Outbound))
        {
            if (string.IsNullOrWhiteSpace(profile.Address))
            {
                missing++;
                continue;
            }

            var filePath = Path.GetFullPath(profile.Address, source);
            if (!File.Exists(filePath))
            {
                missing++;
                continue;
            }

            var relative = Path.GetRelativePath(source, filePath);
            var localReference = !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                !relative.Equals(Global.ConfigFileName, StringComparison.OrdinalIgnoreCase) &&
                !relative.Equals(DatabaseFile, StringComparison.OrdinalIgnoreCase);
            if (!localReference)
            {
                relative = Path.Combine("migrated-custom", Guid.NewGuid().ToString("N") + Path.GetExtension(filePath));
            }

            var location = Path.Combine(staging, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(location)!);
            if (!File.Exists(location))
            {
                File.Copy(filePath, location);
            }

            if (profile.Address != relative)
            {
                profile.Address = relative;
                snapshot.Update(profile);
            }
        }

        return missing;
    }

    private static string? FindSource()
    {
        var localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "v2rayN", ConfigFolder);
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcessesByName("v2rayN"))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is not { } executable)
                    {
                        continue;
                    }

                    var directory = Path.GetDirectoryName(executable)!;
                    var portable = Path.Combine(directory, ConfigFolder);
                    if (!File.Exists(Path.Combine(directory, "NotStoreConfigHere.txt")) && HasOriginalData(portable))
                    {
                        sources.Add(portable);
                    }
                    else if (HasOriginalData(localAppData))
                    {
                        sources.Add(localAppData);
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
                {
                    // The process can exit during discovery or another account can own it.
                }
            }
        }

        return sources.Count switch
        {
            1 => sources.Single(),
            0 when HasOriginalData(localAppData) => localAppData,
            _ => null
        };
    }

    private static bool HasOriginalData(string directory)
        => File.Exists(Path.Combine(directory, Global.ConfigFileName)) && File.Exists(Path.Combine(directory, DatabaseFile));
}
