#nullable enable

namespace ServiceLib.Cfst;

internal sealed class CfstXraySession : IAsyncDisposable
{
    private readonly CfstChildProcess _process;
    public IReadOnlyList<int> Ports { get; }

    private CfstXraySession(CfstChildProcess process, IReadOnlyList<int> ports)
    {
        _process = process;
        Ports = ports;
    }

    public static async Task<CfstXraySession> OpenAsync(
        Config config, ProfileItem template, IReadOnlyList<CfLineSnapshot> lines, string directory, CancellationToken cancellationToken)
    {
        var executable = Utils.GetBinPath(Utils.GetExeName("xray"), ECoreType.Xray.ToString());
        if (!File.Exists(executable))
        {
            throw new CfstRunException("CfstXrayMissing");
        }
        var configPath = Path.Combine(directory, "xray-test.json");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var startupBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            startupBudget.CancelAfter(TimeSpan.FromSeconds(4));
            var reservations = new List<TcpListener>();
            int[] ports;
            try
            {
                foreach (var _ in lines)
                {
                    var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    reservations.Add(listener);
                }
                ports = reservations.Select(listener => ((IPEndPoint)listener.LocalEndpoint).Port).ToArray();
                var testConfig = BuildConfig(config, template, lines, ports);
                await File.WriteAllTextAsync(configPath, JsonUtils.Serialize(testConfig), startupBudget.Token);
            }
            finally
            {
                foreach (var listener in reservations)
                {
                    listener.Stop();
                }
            }

            var process = CfstChildProcess.Start(executable, directory, "run", "-config", configPath);
            var started = false;
            try
            {
                while (!process.Process.HasExited)
                {
                    startupBudget.Token.ThrowIfCancellationRequested();
                    if (await AllPortsReadyAsync(ports, startupBudget.Token) && !process.Process.HasExited)
                    {
                        started = true;
                        return new(process, ports);
                    }
                    await Task.Delay(100, startupBudget.Token);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Release these listeners and retry on fresh ports.
            }
            finally
            {
                if (!started)
                {
                    await process.DisposeAsync();
                }
            }
        }
        throw new CfstRunException("CfstXrayStartFailed");
    }

    internal static V2rayConfig BuildConfig(Config config, ProfileItem template, IReadOnlyList<CfLineSnapshot> lines, int[] ports)
    {
        var xray = new V2rayConfig
        {
            log = new() { loglevel = "error", access = "none" },
            inbounds = [],
            outbounds = [],
            routing = new() { domainStrategy = "AsIs", rules = [] }
        };
        for (var index = 0; index < lines.Count; index++)
        {
            var node = JsonUtils.DeepCopy(template) ?? throw new CfstRunException("CfstTemplateUnavailable");
            node.Address = lines[index].Address;
            var inbound = $"measure-{index}";
            var outbound = $"line-{index}";
            xray.inbounds.Add(new() { tag = inbound, protocol = "http", listen = Global.Loopback, port = ports[index] });
            xray.outbounds.Add(CoreConfigV2rayService.BuildCfstOutbound(config, node, outbound));
            xray.routing.rules.Add(new() { type = "field", inboundTag = [inbound], outboundTag = outbound });
        }

        // Any unexpected inbound must fail closed instead of taking a different proxy line.
        xray.outbounds.Insert(0, new() { tag = "reject", protocol = "blackhole" });
        return xray;
    }

    private static async Task<bool> AllPortsReadyAsync(IEnumerable<int> ports, CancellationToken token)
    {
        foreach (var port in ports)
        {
            try
            {
                using var test = new TcpClient(AddressFamily.InterNetwork);
                await test.ConnectAsync(IPAddress.Loopback, port, token);
            }
            catch (SocketException)
            {
                return false;
            }
        }
        return true;
    }

    public ValueTask DisposeAsync() => _process.DisposeAsync();
}
