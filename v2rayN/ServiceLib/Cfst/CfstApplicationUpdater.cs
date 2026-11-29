#nullable enable

using System.Security.Cryptography;
using System.Text.Json;

namespace ServiceLib.Cfst;

public sealed record CfstApplicationRelease(Version Version, Uri DownloadUri, long Size, string Sha256);

public static class CfstApplicationUpdater
{
    public const string Repository = "huof2034/CFST-Proxy";
    public const string ApplyArgument = "--cfst-apply-update";
    public const string CleanupArgument = "--cfst-cleanup-update";
    private const string StagingPrefix = "cfst-app-update-";
    private const string AppFile = "CFST Proxy.exe";
    private const string HelperFile = "CFST-Update.exe";
    private const string IncomingFile = "application.download";
    private const string RequestFile = "update-request.json";
    private const long MaximumDownload = 256L * 1024 * 1024;
    private static readonly HttpClient Client = CreateHttpClient();

    public static Version CurrentVersion => Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    public static async Task<CfstApplicationRelease?> CheckAsync(CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var endpoint = $"https://api.github.com/repos/{Repository}/releases/latest";
        using var response = await Client.GetAsync(endpoint, timeout.Token);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(timeout.Token);
        return ReadRelease(json, CurrentVersion);
    }

    internal static CfstApplicationRelease? ReadRelease(string json, Version currentVersion)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            root.GetProperty("tag_name").GetString() is not { } tag ||
            !TryParseTag(tag, out var version) || version <= Normalize(currentVersion))
        {
            return null;
        }

        var name = $"CFST-Proxy-{tag}-win-x64-App.exe";
        var expectedUrl = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name)
                continue;

            var digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
            if (asset.GetProperty("browser_download_url").GetString() != expectedUrl ||
                !asset.GetProperty("size").TryGetInt64(out var size) ||
                size <= 0 || size > MaximumDownload ||
                digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                !IsSha256(digest[7..]))
            {
                throw new InvalidDataException("The GitHub release contains invalid update metadata.");
            }

            return new(version, new Uri(expectedUrl), size, digest[7..]);
        }

        throw new InvalidDataException("The release has no Windows x64 application asset.");
    }

    public static async Task DownloadAndStartHelperAsync(
        CfstApplicationRelease release, IProgress<double>? progress = null, CancellationToken token = default)
    {
        var target = Environment.ProcessPath ?? throw new InvalidOperationException("The application path is unavailable.");
        var version = release.Version.ToString(3);
        var expected = $"https://github.com/{Repository}/releases/download/v{version}/CFST-Proxy-v{version}-win-x64-App.exe";
        if (!Path.GetFileName(target).Equals(AppFile, StringComparison.OrdinalIgnoreCase) ||
            !IsSha256(release.Sha256) || release.Version <= CurrentVersion ||
            release.Size <= 0 || release.Size > MaximumDownload || release.DownloadUri.AbsoluteUri != expected)
        {
            throw new InvalidOperationException("Updates apply to the Windows x64 portable executable.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var staging = Directory.CreateTempSubdirectory(StagingPrefix);
        var incoming = Path.Combine(staging.FullName, IncomingFile);
        var launched = false;
        try
        {
            using var response = await Client.GetAsync(release.DownloadUri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != release.Size)
                throw new InvalidDataException("The downloaded file length differs from GitHub release metadata.");

            await using (var content = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var output = new FileStream(incoming, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                int count;
                while ((count = await content.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    total += count;
                    if (total > release.Size)
                        throw new InvalidDataException("The download exceeded its expected size.");

                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                    progress?.Report((double)total / release.Size);
                }
                if (total != release.Size)
                    throw new InvalidDataException("The update download was incomplete.");
            }
            await VerifyAsync(incoming, release.Sha256, release.Version, timeout.Token);

            using var owner = Process.GetCurrentProcess();
            var request = new ApplyRequest(target, owner.Id, owner.StartTime.ToUniversalTime().Ticks,
                release.Version.ToString(3), release.Sha256);
            await File.WriteAllTextAsync(Path.Combine(staging.FullName, RequestFile), JsonUtils.Serialize(request), timeout.Token);
            var helper = Path.Combine(staging.FullName, HelperFile);
            File.Copy(target, helper);
            using var process = StartProcess(helper, staging.FullName, hidden: true, ApplyArgument);
            launched = true;
        }
        finally
        {
            if (!launched)
                RemoveStaging(staging.FullName);
        }
    }

    public static async Task<int> ApplyAndRestartAsync()
    {
        var helper = Environment.ProcessPath;
        var staging = Path.GetDirectoryName(helper);
        if (staging is null || !IsOwnedStaging(staging) ||
            !string.Equals(Path.GetFileName(helper), HelperFile, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        ApplyRequest? request = null;
        string? incomingOnTarget = null;
        string? confirmedTarget = null;
        string? backup = null;
        var replaced = false;
        var ownerAlive = false;
        try
        {
            request = JsonUtils.Deserialize<ApplyRequest>(await File.ReadAllTextAsync(Path.Combine(staging, RequestFile))) ??
                throw new InvalidDataException("Invalid update request.");
            var target = Path.GetFullPath(request.Target);
            if (!string.Equals(Path.GetFileName(target), AppFile, StringComparison.OrdinalIgnoreCase) ||
                !IsApplication(target) || !Version.TryParse(request.Version, out var version) ||
                version <= ReadFileVersion(target))
            {
                throw new InvalidDataException("The update target or version is invalid.");
            }
            confirmedTarget = target;

            var incoming = Path.Combine(staging, IncomingFile);
            await VerifyAsync(incoming, request.Sha256, version, CancellationToken.None);
            using (var owner = GetOriginalProcess(request, target))
            {
                ownerAlive = owner is { HasExited: false };
                if (ownerAlive)
                {
                    using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                    await owner!.WaitForExitAsync(exitTimeout.Token);
                    ownerAlive = false;
                }
            }

            var directory = Path.GetDirectoryName(target)!;
            var suffix = Guid.NewGuid().ToString("N");
            incomingOnTarget = Path.Combine(directory, $".cfst-update-{suffix}.new");
            backup = Path.Combine(directory, $".cfst-update-{suffix}.bak");
            File.Copy(incoming, incomingOnTarget);
            await VerifyAsync(incomingOnTarget, request.Sha256, version, CancellationToken.None);
            File.Replace(incomingOnTarget, target, backup);
            replaced = true;
            WriteResult(directory, $"已更新到 v{version.ToString(3)}。");
            using var restarted = StartProcess(target, directory, hidden: false);
            if (restarted.WaitForExit(4500))
                throw new IOException("The updated application exited before it finished starting.");

            TryDelete(backup);
            return 0;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (request is null || confirmedTarget is null)
                return 1;

            try
            {
                var directory = Path.GetDirectoryName(confirmedTarget)!;
                if (replaced && backup is not null && File.Exists(backup))
                {
                    File.Replace(backup, confirmedTarget, null);
                    replaced = false;
                }
                WriteResult(directory, "更新未完成。请检查目录权限和可用空间后重试。");
                using var owner = GetOriginalProcess(request, confirmedTarget);
                if (!ownerAlive && owner is not { HasExited: false } && !replaced && IsApplication(confirmedTarget))
                {
                    using var previous = StartProcess(confirmedTarget, directory, hidden: false);
                }
            }
            catch (Exception restoreError) when (restoreError is not OutOfMemoryException)
            {
                // Retain the previous executable if the file system will not allow rollback.
            }
            return 1;
        }
        finally
        {
            if (incomingOnTarget is not null)
                TryDelete(incomingOnTarget);
            if (confirmedTarget is not null)
            {
                ScheduleStagingCleanup(staging, confirmedTarget);
            }
        }
    }

    public static string? ReadLastResult()
    {
        if (CfstDesktopRuntime.DataRoot is not { } data)
            return null;

        var path = Path.Combine(data, "app-update-result.txt");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public static void ClearLastResult()
    {
        if (CfstDesktopRuntime.DataRoot is { } data)
            File.Delete(Path.Combine(data, "app-update-result.txt"));
    }

    public static async Task CleanupAsync(string staging, int helperPid)
    {
        if (!IsOwnedStaging(staging))
            return;

        try
        {
            using var helper = Process.GetProcessById(helperPid);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await helper.WaitForExitAsync(deadline.Token);
        }
        catch (ArgumentException) { }
        catch (OperationCanceledException) { return; }
        RemoveStaging(staging);
    }

    internal static Version ReadFileVersion(string filename)
    {
        var info = FileVersionInfo.GetVersionInfo(filename);
        return new(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    internal static async Task VerifyAsync(string file, string expected, Version version, CancellationToken token)
    {
        if (!IsSha256(expected) || !IsApplication(file) || ReadFileVersion(file) != Normalize(version))
            throw new InvalidDataException("The downloaded executable does not match the release version.");

        await using var stream = File.OpenRead(file);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded executable failed SHA-256 verification.");
    }

    private static void WriteResult(string directory, string message)
    {
        try
        {
            var data = Path.Combine(directory, "data");
            Directory.CreateDirectory(data);
            if (!File.GetAttributes(data).HasFlag(FileAttributes.ReparsePoint))
                File.WriteAllText(Path.Combine(data, "app-update-result.txt"), message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static Process? GetOriginalProcess(ApplyRequest request, string target)
    {
        try
        {
            var process = Process.GetProcessById(request.Pid);
            if (process.StartTime.ToUniversalTime().Ticks == request.StartTicks &&
                string.Equals(process.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase))
            {
                return process;
            }
            process.Dispose();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception) { }
        return null;
    }

    private static void ScheduleStagingCleanup(string staging, string application)
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            if (IsApplication(application))
            {
                using var cleaner = StartProcess(application, Path.GetDirectoryName(application)!,
                    hidden: true, CleanupArgument, staging, current.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsOwnedStaging(string directory)
    {
        var full = Path.GetFullPath(directory);
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        return string.Equals(Path.GetDirectoryName(full), parent, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(full).StartsWith(StagingPrefix, StringComparison.Ordinal) &&
            Directory.Exists(full) && !File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint);
    }

    private static void RemoveStaging(string directory)
    {
        if (!IsOwnedStaging(directory))
            return;

        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static Process StartProcess(string filename, string directory, bool hidden, params string[] args)
    {
        var info = new ProcessStartInfo(filename)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = hidden
        };
        foreach (var argument in args)
            info.ArgumentList.Add(argument);

        return Process.Start(info) ?? throw new InvalidOperationException("Unable to start the update process.");
    }

    private static bool IsApplication(string filename)
    {
        if (!File.Exists(filename) || File.GetAttributes(filename).HasFlag(FileAttributes.ReparsePoint))
            return false;
        return FileVersionInfo.GetVersionInfo(filename).ProductName == CfstDesktopRuntime.AppName;
    }

    private static bool TryParseTag(string tag, out Version version)
    {
        if (tag.StartsWith('v') && Version.TryParse(tag.AsSpan(1), out var parsed) &&
            parsed.Build >= 0 && parsed.Revision < 0 && tag == "v" + parsed.ToString(3))
        {
            version = parsed;
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }

    private static Version Normalize(Version value) => new(value.Major, value.Minor, Math.Max(0, value.Build));

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CFST-Proxy-GitHub-Updater");
        return client;
    }

    private sealed record ApplyRequest(string Target, int Pid, long StartTicks, string Version, string Sha256);
}
