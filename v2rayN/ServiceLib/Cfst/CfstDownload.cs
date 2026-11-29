#nullable enable

namespace ServiceLib.Cfst;

internal sealed record CfstDownload(Uri Uri, bool UseRange)
{
    public static CfstDownload? Resolve(CfDownloadSourceKind kind, Uri? customUri) => kind switch
    {
        CfDownloadSourceKind.Cloudflare => new(new("https://speed.cloudflare.com/__down?bytes=4194304"), false),
        CfDownloadSourceKind.HetznerFsn1 => new(new("https://fsn1-speed.hetzner.com/100MB.bin"), true),
        CfDownloadSourceKind.CustomExactLength or CfDownloadSourceKind.CustomRange
            when customUri is { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 } =>
            new(customUri, kind == CfDownloadSourceKind.CustomRange),
        _ => null
    };

    internal HttpRequestMessage CreateRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Uri);
        request.Headers.UserAgent.ParseAdd("CFST-Proxy/1.0");
        request.Headers.AcceptEncoding.ParseAdd("identity");
        request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        if (UseRange)
        {
            request.Headers.Range = new(0, CfRanking.SampleBytes - 1);
        }
        return request;
    }

    public async Task<CfSample> MeasureAsync(int round, int port, CancellationToken cancellationToken)
    {
        using var requestBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        requestBudget.CancelAfter(TimeSpan.FromSeconds(12));
        var token = requestBudget.Token;
        using var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = true,
            Proxy = new WebProxy(new Uri($"http://127.0.0.1:{port}")),
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(5)
        }) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = CreateRequest();

        var start = Stopwatch.GetTimestamp();
        long received = 0;
        TimeSpan? firstByte = null;
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var headers = response.Content.Headers;
            var range = headers.ContentRange;
            if (response.StatusCode != (UseRange ? HttpStatusCode.PartialContent : HttpStatusCode.OK) ||
                (UseRange && (range?.Unit != "bytes" || range.From != 0 || range.To != CfRanking.SampleBytes - 1)) ||
                (headers.ContentLength is long length && length != CfRanking.SampleBytes) ||
                headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)) ||
                headers.ContentType?.MediaType?.Equals("text/html", StringComparison.OrdinalIgnoreCase) == true)
            {
                return Sample(CfSampleStatus.Failed, "CfstInvalidDownloadResponse");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(token);
            var buffer = new byte[64 * 1024];
            while (received <= CfRanking.SampleBytes)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, CfRanking.SampleBytes + 1 - (int)received)), token);
                if (count == 0)
                {
                    break;
                }
                firstByte ??= Stopwatch.GetElapsedTime(start);
                received += count;
            }

            var elapsed = Stopwatch.GetElapsedTime(start);
            if (received != CfRanking.SampleBytes || firstByte is null)
            {
                return Sample(CfSampleStatus.Failed, "CfstIncompleteDownload");
            }

            return new(round, CfSampleStatus.Completed, received, elapsed, firstByte,
                TimeSpan.FromTicks(Math.Max(1, (elapsed - firstByte.Value).Ticks)));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Sample(CfSampleStatus.TimedOut, "CfstSampleTimedOut");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return Sample(CfSampleStatus.Failed, received > 0 ? "CfstIncompleteDownload" : "CfstProxyDownloadFailed");
        }

        CfSample Sample(CfSampleStatus status, string key) =>
            new(round, status, received, Stopwatch.GetElapsedTime(start), firstByte, Issue: new(key));
    }
}
