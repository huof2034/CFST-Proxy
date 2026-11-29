#nullable enable

using ServiceLib.Enums;

namespace ServiceLib.Cfst;

public sealed record CfstIssue(string ResourceKey);

public sealed record ProxyProfileSummary(string Id, string Name, string Address);

public enum ProxySessionState
{
    Disconnected,
    Connecting,
    Connected,
    Disconnecting,
    Failed
}

public sealed record ProxyTraffic(
    long UploadBytesPerSecond,
    long DownloadBytesPerSecond,
    long? TotalUploadBytes = null,
    long? TotalDownloadBytes = null);

public sealed record ProxySnapshot(
    ProxySessionState State,
    ProxyProfileSummary? SelectedProfile,
    ProxyProfileSummary? ConnectedProfile,
    ProxyTraffic? Traffic,
    ESysProxyType RequestedSystemProxyMode,
    bool IsSystemProxyActive,
    bool IsSystemProxyExternal,
    bool IsTunRequested,
    bool IsTunActive,
    bool CanConnect,
    CfstIssue? Issue = null);

public sealed record ProxyActionResult(bool Succeeded, CfstIssue? Issue = null);

public interface IProxySessionService
{
    ProxySnapshot Snapshot { get; }

    // Callbacks may be raised on a worker thread. Marshal changes before updating views.
    event Action<ProxySnapshot>? SnapshotChanged;

    Task<ProxyActionResult> ConnectAsync(CancellationToken cancellationToken = default);
    Task<ProxyActionResult> DisconnectAsync(CancellationToken cancellationToken = default);
    Task<ProxyActionResult> SelectProfileAsync(string profileId, CancellationToken cancellationToken = default);
}

public enum CfRunStage
{
    Queued,
    Screening,
    VerifyingTls,
    MeasuringProxy,
    Completed,
    Canceled,
    TimedOut,
    BlockedByTun,
    Failed
}

[Flags]
public enum CfLineRole
{
    Candidate = 1,
    DomainBaseline = 2,
    CurrentIp = 4
}

public enum CfSampleStatus
{
    Completed,
    Failed,
    TimedOut,
    Canceled
}

public enum CfDownloadSourceKind
{
    Cloudflare,
    HetznerFsn1,
    CustomExactLength,
    CustomRange
}

public enum CfRecommendationState
{
    CandidatePreferred,
    CandidatePreferredWithoutBaseline,
    CurrentLinePreferred,
    DomainBaselinePreferred,
    NoEligibleCandidate
}

public enum CfAddStatus
{
    Added,
    AlreadyExists,
    NoPreferred,
    StaleRun,
    SaveFailed,
    CandidateUnavailable
}

public sealed record CfTemplateOption(
    string ProfileId,
    string Name,
    string Address,
    int Port,
    bool IsDefault,
    CfstIssue? UnavailableReason = null)
{
    public bool IsAvailable => UnavailableReason is null;
}

public sealed record CfDownloadSource(CfDownloadSourceKind Kind, Uri? CustomUri = null);

public sealed record CfOptimizationRequest(string TemplateProfileId, CfDownloadSource? DownloadSource = null);

public sealed record CfStartResult(Guid? RunId, CfstIssue? Issue = null);

public sealed record CfSample(
    int Round,
    CfSampleStatus Status,
    long ReceivedBytes,
    TimeSpan Elapsed,
    TimeSpan? FirstByteTime = null,
    TimeSpan? BodyTime = null,
    CfstIssue? Issue = null);

public sealed record CfLineSnapshot(
    CfLineRole Roles,
    string Address,
    string? CloudflareCidr,
    IReadOnlyList<CfSample> Samples,
    double? ThroughputBytesPerSecond = null,
    TimeSpan? AverageFirstByteTime = null,
    int? Rank = null,
    CfstIssue? Issue = null)
{
    public bool CanImportCandidate => Rank.HasValue && Roles.HasFlag(CfLineRole.Candidate);
}

public sealed record CfRunSnapshot(
    Guid RunId,
    string TemplateProfileId,
    CfRunStage Stage,
    CfDownloadSourceKind Source,
    int CompletedSamples,
    int PlannedSamples,
    int SuccessfulSamples,
    TimeSpan Elapsed,
    TimeSpan? RemainingBudget,
    IReadOnlyList<CfLineSnapshot> Lines,
    CfRecommendationState? Recommendation = null,
    string? PreferredAddress = null,
    bool CanAddPreferred = false,
    CfstIssue? Issue = null)
{
    public CfRunStage LastActiveStage { get; init; } = CfRunStage.Queued;
}

public sealed record CfAddResult(CfAddStatus Status, string? ProfileId = null, CfstIssue? Issue = null);

public interface ICfOptimizationService
{
    CfRunSnapshot? Snapshot { get; }

    // Callbacks may be raised on a worker thread. Marshal changes before updating views.
    event Action<CfRunSnapshot>? SnapshotChanged;

    Task<IReadOnlyList<CfTemplateOption>> ListTemplatesAsync(CancellationToken cancellationToken = default);
    Task<CfStartResult> StartAsync(CfOptimizationRequest request, CancellationToken cancellationToken = default);
    Task CancelAsync(Guid runId, CancellationToken cancellationToken = default);
    Task<CfAddResult> AddPreferredAsync(Guid runId, CancellationToken cancellationToken = default);
    Task<CfAddResult> AddCandidateAsync(Guid runId, string address, CancellationToken cancellationToken = default);
}
