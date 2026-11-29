#nullable enable

using System.Buffers.Binary;
using System.Globalization;
using System.Net.Security;
using System.Security.Authentication;

namespace ServiceLib.Cfst;

internal sealed record CfstCandidate(IPAddress Address, string Cidr, double Loss, double Latency);

internal static class CfstScreening
{
    private const string OfficialRanges = "https://www.cloudflare.com/ips-v4";
    private const int SamplesPerRange = 16;

    public static async Task<IReadOnlyList<CfstCandidate>> ScreenAsync(string directory, int port, CancellationToken token)
    {
        var networks = await ReadRangesAsync(token);
        var input = Path.Combine(directory, "ips.txt");
        var output = Path.Combine(directory, "result.csv");
        await File.WriteAllLinesAsync(input, networks.SelectMany(Sample).Select(ip => ip.ToString()), token);
        var executable = Path.Combine(AppContext.BaseDirectory, "bin", "cfst", "cfst.exe");
        if (!File.Exists(executable))
        {
            throw new CfstRunException("CfstScreeningProgramMissing");
        }

        await using var process = CfstChildProcess.Start(executable, directory,
            "-dd", "-p", "0", "-tp", port.ToString(CultureInfo.InvariantCulture), "-n", "48",
            "-t", "3", "-tlr", "0.67", "-tl", "1500", "-f", input, "-o", output);
        await process.Process.WaitForExitAsync(token);
        if (process.Process.ExitCode != 0)
        {
            throw new CfstRunException("CfstScreeningFailed");
        }
        if (!File.Exists(output))
        {
            return [];
        }

        var results = new List<CfstCandidate>();
        foreach (var line in (await File.ReadAllLinesAsync(output, token)).Skip(1))
        {
            var parts = line.Split(',');
            if (parts.Length < 5 || !IPAddress.TryParse(parts[0].Trim('"'), out var address) ||
                address.AddressFamily != AddressFamily.InterNetwork ||
                !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var loss) ||
                !double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var latency))
            {
                continue;
            }
            var network = networks.FirstOrDefault(network => network.Contains(address));
            if (network.PrefixLength != 0)
            {
                results.Add(new(address, network.ToString(), loss, latency));
            }
        }
        return results.DistinctBy(result => result.Address).OrderBy(result => result.Loss).ThenBy(result => result.Latency).ToArray();
    }

    public static async Task<IReadOnlyList<CfstCandidate>> VerifyTlsAsync(
        IReadOnlyList<CfstCandidate> candidates, int port, string sni, CancellationToken token)
    {
        var shortList = candidates.GroupBy(candidate => candidate.Cidr)
            .SelectMany(group => group.Take(3)).ToArray();
        using var permits = new SemaphoreSlim(12);
        var verified = await Task.WhenAll(shortList.Select(async candidate =>
        {
            await permits.WaitAsync(token);
            try
            {
                return await CheckTlsAsync(candidate.Address, port, sni, token) ? candidate : null;
            }
            finally
            {
                permits.Release();
            }
        }));
        return verified.OfType<CfstCandidate>().DistinctBy(candidate => candidate.Cidr)
            .OrderBy(candidate => candidate.Loss).ThenBy(candidate => candidate.Latency).Take(6).ToArray();
    }

    private static async Task<bool> CheckTlsAsync(IPAddress address, int port, string sni, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var tcp = new TcpClient(AddressFamily.InterNetwork);
            await tcp.ConnectAsync(address, port, timeout.Token);
            await using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = sni }, timeout.Token);
            return true;
        }
        catch (Exception exception) when (exception is SocketException or IOException or AuthenticationException ||
            exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<IPNetwork[]> ReadRangesAsync(CancellationToken token)
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "bin", "cfst", "ips-v4.txt");
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(8) };
            var response = await client.GetStringAsync(OfficialRanges, token);
            var networks = ParseRanges(response);
            if (networks.Length > 0)
            {
                return networks;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            // The published package includes a vetted Cloudflare snapshot for offline screening.
        }

        var fallback = File.Exists(bundled) ? ParseRanges(await File.ReadAllTextAsync(bundled, token)) : [];
        return fallback.Length > 0 ? fallback : throw new CfstRunException("CfstRangesUnavailable");
    }

    internal static IPNetwork[] ParseRanges(string content) => content.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(value => IPNetwork.TryParse(value, out var network) ? network : default)
        .Where(network => network.PrefixLength is >= 10 and <= 30 && network.BaseAddress.AddressFamily == AddressFamily.InterNetwork)
        .Distinct().ToArray();

    private static IEnumerable<IPAddress> Sample(IPNetwork network)
    {
        var start = BinaryPrimitives.ReadUInt32BigEndian(network.BaseAddress.GetAddressBytes());
        var size = 1L << (32 - network.PrefixLength);
        var taken = new HashSet<long>();
        while (taken.Count < Math.Min(SamplesPerRange, size - 2))
        {
            var offset = Random.Shared.NextInt64(1, size - 1);
            if (taken.Add(offset))
            {
                var address = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(address, start + (uint)offset);
                yield return new IPAddress(address);
            }
        }
    }
}

internal sealed class CfstRunException(string resourceKey) : Exception(resourceKey);
