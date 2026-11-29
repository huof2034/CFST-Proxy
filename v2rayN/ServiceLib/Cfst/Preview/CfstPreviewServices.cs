#nullable enable

using ServiceLib.Enums;

namespace ServiceLib.Cfst.Preview;

public sealed class PreviewProxySessionService : IProxySessionService
{
    public static IReadOnlyList<ProxyProfileSummary> Profiles { get; } =
    [
        new("preview-template", "北京 · 域名线路", "example.com"),
        new("preview-current", "北京 · 当前 IP", "192.0.2.10"),
        new("preview-alternate", "上海 · 测试线路", "198.51.100.25")
    ];

    public ProxySnapshot Snapshot { get; private set; } = new(
        ProxySessionState.Disconnected, Profiles[1], null, null,
        ESysProxyType.ForcedChange, false, false, false, false, true);

    public event Action<ProxySnapshot>? SnapshotChanged;

    public void ShowOriginalClientConflict()
    {
        Update(Snapshot with
        {
            State = ProxySessionState.Disconnected,
            ConnectedProfile = null,
            Traffic = null,
            IsSystemProxyActive = true,
            IsSystemProxyExternal = true,
            CanConnect = false,
            Issue = new("CfstOriginalClientRunning")
        });
    }

    public Task<ProxyActionResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Snapshot.CanConnect)
            return Task.FromResult(new ProxyActionResult(false, Snapshot.Issue));

        Update(Snapshot with { State = ProxySessionState.Connecting, CanConnect = false });
        Update(Snapshot with
        {
            State = ProxySessionState.Connected,
            ConnectedProfile = Snapshot.SelectedProfile,
            Traffic = new(128_000, 3_600_000, 15_000_000, 128_000_000),
            IsSystemProxyActive = Snapshot.RequestedSystemProxyMode is ESysProxyType.ForcedChange or ESysProxyType.Pac,
            IsTunActive = Snapshot.IsTunRequested
        });
        return Task.FromResult(new ProxyActionResult(true));
    }

    public Task<ProxyActionResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Snapshot.State != ProxySessionState.Connected)
            return Task.FromResult(new ProxyActionResult(true));

        Update(Snapshot with { State = ProxySessionState.Disconnecting });
        Update(Snapshot with
        {
            State = ProxySessionState.Disconnected,
            ConnectedProfile = null,
            Traffic = null,
            IsSystemProxyActive = Snapshot.IsSystemProxyExternal,
            IsTunActive = false,
            CanConnect = true,
            Issue = null
        });
        return Task.FromResult(new ProxyActionResult(true));
    }

    public Task<ProxyActionResult> SelectProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var profile = Profiles.FirstOrDefault(item => item.Id == profileId);
        if (profile is null)
            return Task.FromResult(new ProxyActionResult(false, new("CfstProfileUnavailable")));

        Update(Snapshot with
        {
            SelectedProfile = profile,
            ConnectedProfile = Snapshot.State == ProxySessionState.Connected ? profile : null
        });
        return Task.FromResult(new ProxyActionResult(true));
    }

    private void Update(ProxySnapshot value)
    {
        Snapshot = value;
        SnapshotChanged?.Invoke(value);
    }
}

public sealed class PreviewCfOptimizationService : ICfOptimizationService
{
    private const string TemplateId = "preview-template";
    private static readonly IReadOnlyList<CfTemplateOption> Templates =
    [
        new(TemplateId, "北京 · 域名线路", "example.com", 443, true),
        new("preview-other", "上海 · 域名线路", "example.net", 443, false),
        new("preview-current", "北京 · 当前 IP", "192.0.2.10", 443, false, new("CfstTemplateRequiresDomain"))
    ];

    private readonly HashSet<string> _addedAddresses = new(StringComparer.Ordinal);
    public CfRunSnapshot? Snapshot { get; private set; }
    public event Action<CfRunSnapshot>? SnapshotChanged;

    public Task<IReadOnlyList<CfTemplateOption>> ListTemplatesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Templates);
    }

    public Task<CfStartResult> StartAsync(CfOptimizationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Templates.Any(item => item.IsAvailable && item.ProfileId == request.TemplateProfileId))
            return Task.FromResult(new CfStartResult(null, new("CfstTemplateUnavailable")));

        if (Snapshot is { Stage: CfRunStage.Queued or CfRunStage.Screening or CfRunStage.VerifyingTls or CfRunStage.MeasuringProxy })
            return Task.FromResult(new CfStartResult(null, new("CfstRunAlreadyActive")));

        var runId = Guid.NewGuid();
        var source = request.DownloadSource?.Kind ?? CfDownloadSourceKind.Cloudflare;
        Update(new(runId, request.TemplateProfileId, CfRunStage.Queued, source,
            0, 0, 0, TimeSpan.Zero, TimeSpan.FromMinutes(5), []));
        return Task.FromResult(new CfStartResult(runId));
    }

    public Task CancelAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Snapshot is { } run && run.RunId == runId &&
            run.Stage is CfRunStage.Queued or CfRunStage.Screening or CfRunStage.VerifyingTls or CfRunStage.MeasuringProxy)
            Update(run with { Stage = CfRunStage.Canceled, RemainingBudget = null });

        return Task.CompletedTask;
    }

    public Task<CfAddResult> AddPreferredAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Snapshot is not { } run || run.RunId != runId)
            return Task.FromResult(new CfAddResult(CfAddStatus.StaleRun));
        if (!run.CanAddPreferred)
            return Task.FromResult(new CfAddResult(CfAddStatus.NoPreferred));

        return AddCandidateAsync(runId, run.PreferredAddress!, cancellationToken);
    }

    public Task<CfAddResult> AddCandidateAsync(Guid runId, string address, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Snapshot is not { } run || run.RunId != runId)
            return Task.FromResult(new CfAddResult(CfAddStatus.StaleRun));
        if (run.Stage != CfRunStage.Completed || !run.Lines.Any(line => line.CanImportCandidate && line.Address == address))
            return Task.FromResult(new CfAddResult(CfAddStatus.CandidateUnavailable));

        var status = _addedAddresses.Add(address) ? CfAddStatus.Added : CfAddStatus.AlreadyExists;
        return Task.FromResult(new CfAddResult(status, $"preview-{address}"));
    }

    public void Show(CfRunStage stage, CfRecommendationState recommendation = CfRecommendationState.CandidatePreferred)
    {
        var run = Snapshot ?? new(Guid.NewGuid(), TemplateId, stage, CfDownloadSourceKind.Cloudflare,
            0, 0, 0, TimeSpan.Zero, null, []);
        if (stage == CfRunStage.Completed)
        {
            Update(Complete(run, recommendation));
            return;
        }

        var active = stage is CfRunStage.Queued or CfRunStage.Screening or CfRunStage.VerifyingTls or CfRunStage.MeasuringProxy;
        var proxySample = stage is CfRunStage.MeasuringProxy or CfRunStage.TimedOut;
        Update(run with
        {
            Stage = stage,
            LastActiveStage = active ? stage : proxySample ? CfRunStage.MeasuringProxy : run.LastActiveStage,
            Elapsed = proxySample ? TimeSpan.FromSeconds(92) : TimeSpan.FromSeconds(18),
            RemainingBudget = active ? TimeSpan.FromSeconds(proxySample ? 208 : 282) : null,
            Lines = proxySample ? [UnfinishedLine()] : [],
            CompletedSamples = proxySample ? 1 : 0,
            PlannedSamples = proxySample ? 6 : 0,
            SuccessfulSamples = proxySample ? 1 : 0,
            CanAddPreferred = false,
            PreferredAddress = null,
            Recommendation = null,
            Issue = stage switch
            {
                CfRunStage.BlockedByTun => new("CfstTestingBlockedByTun"),
                CfRunStage.Failed => new("CfstEndpointUnavailable"),
                _ => null
            }
        });
    }

    private static CfRunSnapshot Complete(CfRunSnapshot run, CfRecommendationState state)
    {
        var noCandidate = state == CfRecommendationState.NoEligibleCandidate;
        var noReference = state == CfRecommendationState.CandidatePreferredWithoutBaseline;
        var usefulCandidate = state is CfRecommendationState.CandidatePreferred or CfRecommendationState.CandidatePreferredWithoutBaseline;
        var candidate = noCandidate
            ? FailedLine(CfLineRole.Candidate, "198.51.100.22", "198.51.100.0/24")
            : Line(CfLineRole.Candidate, "198.51.100.22", "198.51.100.0/24", 2_000, usefulCandidate ? 245 : 450);
        var current = noReference
            ? FailedLine(CfLineRole.CurrentIp, "192.0.2.10", null)
            : Line(CfLineRole.CurrentIp, "192.0.2.10", null, 2_050,
                state == CfRecommendationState.CurrentLinePreferred ? 180 : 310);
        var domain = noReference
            ? FailedLine(CfLineRole.DomainBaseline, "example.com", null)
            : Line(CfLineRole.DomainBaseline, "example.com", null, 2_200,
                state == CfRecommendationState.DomainBaselinePreferred ? 175 : 380);
        var backup = noCandidate
            ? FailedLine(CfLineRole.Candidate, "203.0.113.28", "203.0.113.0/24")
            : Line(CfLineRole.Candidate, "203.0.113.28", "203.0.113.0/24", 2_500, 325);
        CfLineSnapshot[] lines = [domain, current, candidate, backup];

        return CfRanking.Complete(run with
        {
            Stage = CfRunStage.Completed,
            CompletedSamples = lines.Length * 2,
            PlannedSamples = lines.Length * 2,
            SuccessfulSamples = lines.SelectMany(line => line.Samples).Count(sample => sample.Status == CfSampleStatus.Completed),
            Elapsed = TimeSpan.FromSeconds(193),
            RemainingBudget = null,
            Lines = lines,
            Issue = null
        });
    }

    private static CfLineSnapshot Line(CfLineRole role, string address, string? cidr, int bodyMilliseconds, int firstByteMilliseconds)
        => new(role, address, cidr,
            [Sample(1, bodyMilliseconds, firstByteMilliseconds), Sample(2, bodyMilliseconds, firstByteMilliseconds)]);

    private static CfLineSnapshot FailedLine(CfLineRole role, string address, string? cidr)
        => new(role, address, cidr,
            [Sample(1, 2_100, 296), new(2, CfSampleStatus.TimedOut, 182_400, TimeSpan.FromSeconds(12),
                TimeSpan.FromMilliseconds(310), null, new("CfstSampleTimedOut"))]);

    private static CfLineSnapshot UnfinishedLine()
        => new(CfLineRole.DomainBaseline, "example.com", null, [Sample(1, 2_200, 380)]);

    private static CfSample Sample(int round, int bodyMilliseconds, int firstByteMilliseconds)
        => new(round, CfSampleStatus.Completed, CfRanking.SampleBytes, TimeSpan.FromMilliseconds(bodyMilliseconds + firstByteMilliseconds),
            TimeSpan.FromMilliseconds(firstByteMilliseconds), TimeSpan.FromMilliseconds(bodyMilliseconds));

    private void Update(CfRunSnapshot value)
    {
        Snapshot = value;
        SnapshotChanged?.Invoke(value);
    }
}
