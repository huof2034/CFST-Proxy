#nullable enable

namespace ServiceLib.Cfst;

internal sealed class CfstChildProcess : IAsyncDisposable
{
    private readonly IDisposable? _job;
    public Process Process { get; }

    private CfstChildProcess(Process process, IDisposable? job)
    {
        Process = process;
        _job = job;
    }

    public static CfstChildProcess Start(string executable, string directory, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        foreach (var key in info.Environment.Keys.Where(key => key.EndsWith("_PROXY", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            info.Environment.Remove(key);
        }

        var process = new Process { StartInfo = info };
        IDisposable? job = null;
        try
        {
            process.Start();
            process.StandardInput.Close();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (OperatingSystem.IsWindows())
            {
                var windowsJob = new WindowsJobService();
                job = windowsJob;
                windowsJob.AddProcess(process.Handle);
            }
            return new(process, job);
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            job?.Dispose();
            process.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
            }
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Process.WaitForExitAsync(budget.Token);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            // Closing the dedicated Windows job handles a child that has not exited yet.
        }
        finally
        {
            _job?.Dispose();
            Process.Dispose();
        }
    }
}
