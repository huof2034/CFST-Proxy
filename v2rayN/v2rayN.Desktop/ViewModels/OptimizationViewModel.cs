#nullable enable

using System.Collections.ObjectModel;
using ServiceLib.Cfst;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.ViewModels;

public sealed record CfDownloadSourceChoice(CfDownloadSourceKind Kind, string Title, string Description, bool RequiresCustomUri);

public sealed class CfTemplateItemViewModel
{
    public CfTemplateOption Option { get; }
    public string ProfileId => Option.ProfileId;
    public string DisplayTitle => Option.IsDefault ? $"{Option.Name}（默认推荐）" : Option.Name;
    public string EndpointText => $"{Option.Address}:{Option.Port}";
    public bool IsAvailable => Option.IsAvailable;
    public string UnavailableReasonText { get; }
    public string StatusSummary => IsAvailable ? "可用 VLESS+WS+TLS 模板" : $"不可用：{UnavailableReasonText}";

    public CfTemplateItemViewModel(CfTemplateOption option)
    {
        Option = option;
        UnavailableReasonText = CfstLocalizer.Resolve(option.UnavailableReason);
    }
}

public sealed class CfLineItemViewModel
{
    public CfLineSnapshot Snapshot { get; }
    public string RankText => Snapshot.Rank is { } r ? $"#{r}" : "-";
    public string RoleText => CfstLocalizer.FormatRoles(Snapshot.Roles);
    public string Address => Snapshot.Address;
    public string CidrText => string.IsNullOrWhiteSpace(Snapshot.CloudflareCidr) ? "-" : Snapshot.CloudflareCidr!;
    public string Sample1Text { get; }
    public string Sample2Text { get; }
    public string AvgTtfbText => CfstLocalizer.FormatMilliseconds(Snapshot.AverageFirstByteTime);
    public string ThroughputText => CfstLocalizer.FormatSpeed(Snapshot.ThroughputBytesPerSecond);
    public string DiagnosticText { get; }
    public bool HasDiagnostic => !string.IsNullOrEmpty(DiagnosticText);
    public bool IsTopRanked => Snapshot.Rank == 1;
    public bool IsEligible => Snapshot.ThroughputBytesPerSecond.HasValue;

    public CfLineItemViewModel(CfLineSnapshot snapshot)
    {
        Snapshot = snapshot;
        var s1 = snapshot.Samples.FirstOrDefault(s => s.Round == 1);
        var s2 = snapshot.Samples.FirstOrDefault(s => s.Round == 2);
        Sample1Text = CfstLocalizer.FormatSampleSummary(s1);
        Sample2Text = CfstLocalizer.FormatSampleSummary(s2);

        var lineIssue = CfstLocalizer.Resolve(snapshot.Issue);
        if (!string.IsNullOrEmpty(lineIssue))
        {
            DiagnosticText = lineIssue;
        }
        else
        {
            var failedSample = snapshot.Samples.FirstOrDefault(s => s.Status != CfSampleStatus.Completed);
            if (failedSample is not null)
            {
                DiagnosticText = $"第 {failedSample.Round} 轮：{CfstLocalizer.FormatSampleSummary(failedSample)}";
            }
            else if (snapshot.Rank is null)
            {
                DiagnosticText = snapshot.Samples.Count < 2 ? "采样尚未全部完成" : "未进入有效排名";
            }
            else
            {
                DiagnosticText = "两轮 4 MiB 实测均通过";
            }
        }
    }
}

public partial class OptimizationViewModel : MyReactiveObject
{
    private readonly ICfOptimizationService _service;
    private readonly Func<string, string?, bool, Task> _onPreferredAdded;
    private Guid? _currentRunId;
    private string? _addedAddress;
    private bool _alreadyExists;

    public ObservableCollection<CfTemplateItemViewModel> Templates { get; } = [];
    public ObservableCollection<CfDownloadSourceChoice> DownloadSources { get; } =
    [
        new(CfDownloadSourceKind.Cloudflare, "Cloudflare Speed Test（默认）", "GET https://speed.cloudflare.com/__down?bytes=4194304 (HTTP 200)", false),
        new(CfDownloadSourceKind.HetznerFsn1, "Hetzner FSN1（独立备选）", "GET https://fsn1-speed.hetzner.com/100MB.bin Range 0-4194303 (HTTP 206)", false),
        new(CfDownloadSourceKind.CustomExactLength, "自定义 HTTPS 源（精确长度）", "校验 HTTP 200 与精确 4 MiB 实收字节", true),
        new(CfDownloadSourceKind.CustomRange, "自定义 HTTPS 源（Range 分段）", "校验 HTTP 206 Range 0-4194303", true)
    ];

    public ObservableCollection<CfLineItemViewModel> Lines { get; } = [];

    [Reactive] public partial CfTemplateItemViewModel? SelectedTemplate { get; set; }
    [Reactive] public partial CfDownloadSourceChoice SelectedDownloadSource { get; set; }
    [Reactive] public partial string CustomDownloadUriText { get; set; }
    [Reactive] public partial bool IsCustomUriVisible { get; set; }

    [Reactive] public partial CfRunStage CurrentStage { get; set; }
    [Reactive] public partial string StageText { get; set; }
    [Reactive] public partial int StepIndex { get; set; }
    [Reactive] public partial bool IsRunning { get; set; }
    [Reactive] public partial bool IsBusyAction { get; set; }
    [Reactive] public partial bool CanStartRun { get; set; }
    [Reactive] public partial bool CanCancelRun { get; set; }
    [Reactive] public partial bool CanAddPreferred { get; set; }

    [Reactive] public partial string ProgressCounterText { get; set; }
    [Reactive] public partial double ProgressPercentage { get; set; }
    [Reactive] public partial string ElapsedText { get; set; }
    [Reactive] public partial string RemainingBudgetText { get; set; }
    [Reactive] public partial string ActiveDownloadSourceText { get; set; }

    [Reactive] public partial string DomainBaselineAddress { get; set; }
    [Reactive] public partial string DomainBaselineStatusText { get; set; }
    [Reactive] public partial string DomainBaselineMetricText { get; set; }

    [Reactive] public partial string CurrentLineAddress { get; set; }
    [Reactive] public partial string CurrentLineStatusText { get; set; }
    [Reactive] public partial string CurrentLineMetricText { get; set; }

    [Reactive] public partial bool HasRecommendationBanner { get; set; }
    [Reactive] public partial string RecommendationTitle { get; set; }
    [Reactive] public partial string RecommendationDetail { get; set; }
    [Reactive] public partial string RecommendationSeverity { get; set; }

    [Reactive] public partial bool HasAddFeedback { get; set; }
    [Reactive] public partial string AddFeedbackText { get; set; }
    [Reactive] public partial string? AddedProfileId { get; set; }
    [Reactive] public partial bool CanLocateAddedProfile { get; set; }
    [Reactive] public partial string? CandidateAddError { get; set; }

    [Reactive] public partial CfLineItemViewModel? SelectedLine { get; set; }

    public bool IsBannerSuccess => RecommendationSeverity == "Success";
    public bool IsBannerWarning => RecommendationSeverity == "Warning";
    public bool IsBannerDanger => RecommendationSeverity == "Danger";
    public bool IsBannerInfo => RecommendationSeverity == "Info";

    public bool IsStep1Reached => StepIndex >= 1;
    public bool IsStep2Reached => StepIndex >= 2;
    public bool IsStep3Reached => StepIndex >= 3;
    public bool IsStep4Reached => StepIndex >= 4;

    public ReactiveCommand<RxVoid, RxVoid> ReloadTemplatesCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> StartCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddPreferredCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddCandidateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> LocateAddedNodeCmd { get; }

    public OptimizationViewModel(
        ICfOptimizationService service,
        Func<string, string?, bool, Task> onPreferredAdded)
    {
        _service = service;
        _onPreferredAdded = onPreferredAdded;

        SelectedDownloadSource = DownloadSources[0];
        CustomDownloadUriText = string.Empty;
        StageText = "等待开始";
        ProgressCounterText = "0 / 0 样本";
        ElapsedText = "00:00";
        RemainingBudgetText = "05:00";
        ActiveDownloadSourceText = SelectedDownloadSource.Title;
        DomainBaselineAddress = "-";
        DomainBaselineStatusText = "尚未开始测速";
        DomainBaselineMetricText = "-";
        CurrentLineAddress = "-";
        CurrentLineStatusText = "尚未确认或未开始测速";
        CurrentLineMetricText = "-";
        RecommendationSeverity = "Info";

        this.WhenAnyValue(x => x.SelectedDownloadSource)
            .Subscribe(choice => IsCustomUriVisible = choice?.RequiresCustomUri == true);

        this.WhenAnyValue(x => x.SelectedTemplate, x => x.IsRunning, x => x.IsBusyAction,
                (tpl, running, busy) => tpl is { IsAvailable: true } && !running && !busy)
            .Subscribe(can => CanStartRun = can);

        this.WhenAnyValue(x => x.IsRunning, x => x.IsBusyAction,
                (running, busy) => running && !busy)
            .Subscribe(can => CanCancelRun = can);

        ReloadTemplatesCmd = ReactiveCommand.CreateFromTask(LoadTemplatesAsync);
        StartCmd = ReactiveCommand.CreateFromTask(StartAsync);
        CancelCmd = ReactiveCommand.CreateFromTask(CancelAsync);
        AddPreferredCmd = ReactiveCommand.CreateFromTask(() => AddNodeAsync(null));
        AddCandidateCmd = ReactiveCommand.CreateFromTask(
            () => SelectedLine is { Snapshot.CanImportCandidate: true } line ? AddNodeAsync(line.Address) : Task.CompletedTask,
            this.WhenAnyValue(x => x.CurrentStage, x => x.SelectedLine, x => x.IsBusyAction,
                (stage, line, busy) => stage == CfRunStage.Completed && line?.Snapshot.CanImportCandidate == true && !busy));
        LocateAddedNodeCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            if (!string.IsNullOrEmpty(AddedProfileId))
            {
                await _onPreferredAdded(AddedProfileId, _addedAddress, _alreadyExists);
            }
        });

        _service.SnapshotChanged += OnSnapshotChanged;

        _ = LoadTemplatesAsync();
        if (_service.Snapshot is { } existing)
        {
            ApplySnapshot(existing);
        }
    }

    public async Task LoadTemplatesAsync()
    {
        try
        {
            var items = await _service.ListTemplatesAsync();
            var previousId = SelectedTemplate?.ProfileId;

            Templates.Clear();
            foreach (var item in items)
            {
                Templates.Add(new CfTemplateItemViewModel(item));
            }

            SelectedTemplate = Templates.FirstOrDefault(t => t.ProfileId == previousId)
                ?? Templates.FirstOrDefault(t => t.Option.IsDefault && t.IsAvailable)
                ?? Templates.FirstOrDefault(t => t.IsAvailable)
                ?? Templates.FirstOrDefault();
        }
        catch (Exception ex)
        {
            SetAddFeedback($"加载模板列表失败：{ex.Message}", null);
        }
    }

    private async Task StartAsync()
    {
        if (SelectedTemplate is null || !SelectedTemplate.IsAvailable)
        {
            SetAddFeedback(SelectedTemplate?.StatusSummary ?? "请选择可用的 VLESS+WS+TLS 域名模板。", null);
            return;
        }

        Uri? customUri = null;
        if (SelectedDownloadSource.RequiresCustomUri)
        {
            if (!Uri.TryCreate(CustomDownloadUriText.Trim(), UriKind.Absolute, out customUri)
                || !string.Equals(customUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                SetAddFeedback("自定义下载源必须为有效的 HTTPS 地址。", null);
                return;
            }
        }

        IsBusyAction = true;
        HasAddFeedback = false;
        AddedProfileId = null;
        CanLocateAddedProfile = false;
        CandidateAddError = null;

        try
        {
            var request = new CfOptimizationRequest(
                SelectedTemplate.ProfileId,
                new CfDownloadSource(SelectedDownloadSource.Kind, customUri));
            var result = await _service.StartAsync(request);
            if (result.RunId is null)
            {
                SetAddFeedback(CfstLocalizer.Resolve(result.Issue), null);
                return;
            }

            _currentRunId = result.RunId;
            if (_service.Snapshot is { } snap)
            {
                ApplySnapshot(snap);
            }
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    private async Task CancelAsync()
    {
        var runId = _currentRunId ?? _service.Snapshot?.RunId;
        if (runId is null)
        {
            return;
        }

        IsBusyAction = true;
        try
        {
            await _service.CancelAsync(runId.Value);
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    private async Task AddNodeAsync(string? candidateAddress)
    {
        if (IsBusyAction || _currentRunId is not { } runId)
        {
            return;
        }

        IsBusyAction = true;
        try
        {
            CandidateAddError = null;
            var address = candidateAddress ?? _service.Snapshot?.PreferredAddress;
            var result = candidateAddress is null
                ? await _service.AddPreferredAsync(runId)
                : await _service.AddCandidateAsync(runId, candidateAddress);
            if (result.Status is CfAddStatus.Added or CfAddStatus.AlreadyExists && result.ProfileId is { } profileId)
            {
                _addedAddress = address;
                _alreadyExists = result.Status == CfAddStatus.AlreadyExists;
                SetAddFeedback(_alreadyExists ? $"节点已存在（{address}）。" : $"已导入节点（{address}）。", profileId);
                if (!_alreadyExists || candidateAddress is not null)
                {
                    await _onPreferredAdded(profileId, address, _alreadyExists);
                }
                return;
            }

            var message = CfstLocalizer.ResolveKey(result.Issue?.ResourceKey ?? (result.Status switch
            {
                CfAddStatus.NoPreferred => "CfstNoPreferred",
                CfAddStatus.CandidateUnavailable => "CfstCandidateUnavailable",
                CfAddStatus.StaleRun => "CfstRunStale",
                _ => "CfstSaveFailed"
            }));
            if (candidateAddress is not null)
            {
                CandidateAddError = message;
            }
            else
            {
                SetAddFeedback(message, null);
            }
            if (result.Status == CfAddStatus.StaleRun)
            {
                CanAddPreferred = false;
            }
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    private void OnSnapshotChanged(CfRunSnapshot snapshot)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySnapshot(snapshot);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplySnapshot(snapshot));
        }
    }

    private void ApplySnapshot(CfRunSnapshot snapshot)
    {
        _currentRunId = snapshot.RunId;
        CurrentStage = snapshot.Stage;
        StageText = CfstLocalizer.FormatStage(snapshot.Stage);
        ActiveDownloadSourceText = CfstLocalizer.FormatDownloadSource(snapshot.Source);

        IsRunning = snapshot.Stage is CfRunStage.Queued
            or CfRunStage.Screening
            or CfRunStage.VerifyingTls
            or CfRunStage.MeasuringProxy;

        var progressStage = snapshot.Stage == CfRunStage.Completed ? snapshot.Stage : snapshot.LastActiveStage;
        StepIndex = progressStage switch
        {
            CfRunStage.Queued => 0,
            CfRunStage.Screening => 1,
            CfRunStage.VerifyingTls => 2,
            CfRunStage.MeasuringProxy => 3,
            CfRunStage.Completed => 4,
            _ => 0
        };

        ProgressCounterText = snapshot.PlannedSamples > 0
            ? $"已完成 {snapshot.CompletedSamples} / {snapshot.PlannedSamples} 次样本 · 成功 {snapshot.SuccessfulSamples} 次"
            : "等待阶段采样规划";
        ProgressPercentage = snapshot.PlannedSamples > 0
            ? Math.Clamp(snapshot.CompletedSamples * 100.0 / snapshot.PlannedSamples, 0, 100)
            : IsRunning ? 15 : (snapshot.Stage == CfRunStage.Completed ? 100 : 0);

        ElapsedText = CfstLocalizer.FormatTimer(snapshot.Elapsed);
        RemainingBudgetText = snapshot.RemainingBudget is null ? "--:--" : CfstLocalizer.FormatTimer(snapshot.RemainingBudget);
        CanAddPreferred = snapshot.CanAddPreferred;

        var orderedLines = snapshot.Lines
            .OrderBy(l => l.Rank ?? int.MaxValue)
            .ThenBy(l => l.Roles.HasFlag(CfLineRole.CurrentIp) ? 0 : l.Roles.HasFlag(CfLineRole.DomainBaseline) ? 1 : 2)
            .ThenBy(l => l.Address, StringComparer.OrdinalIgnoreCase)
            .Select(l => new CfLineItemViewModel(l))
            .ToList();

        var selectedAddress = SelectedLine?.Address;
        Lines.Clear();
        foreach (var line in orderedLines)
        {
            Lines.Add(line);
        }
        SelectedLine = Lines.FirstOrDefault(line => line.Address == selectedAddress) ?? Lines.FirstOrDefault();

        UpdateReferenceCards(snapshot.Lines, snapshot.Stage);
        UpdateRecommendationBanner(snapshot);

        this.RaisePropertyChanged(nameof(IsBannerSuccess));
        this.RaisePropertyChanged(nameof(IsBannerWarning));
        this.RaisePropertyChanged(nameof(IsBannerDanger));
        this.RaisePropertyChanged(nameof(IsBannerInfo));
        this.RaisePropertyChanged(nameof(IsStep1Reached));
        this.RaisePropertyChanged(nameof(IsStep2Reached));
        this.RaisePropertyChanged(nameof(IsStep3Reached));
        this.RaisePropertyChanged(nameof(IsStep4Reached));
    }

    private void UpdateReferenceCards(IReadOnlyList<CfLineSnapshot> lines, CfRunStage stage)
    {
        var domain = lines.FirstOrDefault(l => l.Roles.HasFlag(CfLineRole.DomainBaseline));
        if (domain is null)
        {
            DomainBaselineAddress = "-";
            DomainBaselineStatusText = stage is CfRunStage.Queued or CfRunStage.Screening or CfRunStage.VerifyingTls
                ? "待代理实测阶段采样"
                : "本轮无有效域名基线";
            DomainBaselineMetricText = "-";
        }
        else
        {
            DomainBaselineAddress = domain.Address;
            DomainBaselineStatusText = domain.ThroughputBytesPerSecond.HasValue
                ? $"排名 #{domain.Rank} · 可比基线有效"
                : $"基线不可用（{new CfLineItemViewModel(domain).DiagnosticText}）";
            DomainBaselineMetricText = domain.ThroughputBytesPerSecond.HasValue
                ? $"{CfstLocalizer.FormatSpeed(domain.ThroughputBytesPerSecond)} · TTFB {CfstLocalizer.FormatMilliseconds(domain.AverageFirstByteTime)}"
                : $"{domain.Samples.Count} 次采样记录";
        }

        var current = lines.FirstOrDefault(l => l.Roles.HasFlag(CfLineRole.CurrentIp));
        if (current is null)
        {
            CurrentLineAddress = "未确认当前 IP";
            CurrentLineStatusText = stage is CfRunStage.Completed
                ? "当前线路未参与可比测试（仅选中域名或配置不同），已保留域名基线"
                : "等待识别已确认的当前线路 IP";
            CurrentLineMetricText = "-";
        }
        else
        {
            CurrentLineAddress = current.Roles.HasFlag(CfLineRole.Candidate)
                ? $"{current.Address}（同时入选候选）"
                : current.Address;
            CurrentLineStatusText = current.ThroughputBytesPerSecond.HasValue
                ? $"排名 #{current.Rank} · 可比当前线路"
                : $"当前线路测速失败（{new CfLineItemViewModel(current).DiagnosticText}）";
            CurrentLineMetricText = current.ThroughputBytesPerSecond.HasValue
                ? $"{CfstLocalizer.FormatSpeed(current.ThroughputBytesPerSecond)} · TTFB {CfstLocalizer.FormatMilliseconds(current.AverageFirstByteTime)}"
                : $"{current.Samples.Count} 次采样记录";
        }
    }

    private void UpdateRecommendationBanner(CfRunSnapshot snapshot)
    {
        if (snapshot.Stage == CfRunStage.Completed && snapshot.Recommendation is { } rec)
        {
            HasRecommendationBanner = true;
            RecommendationTitle = CfstLocalizer.FormatRecommendationTitle(rec);
            RecommendationDetail = CfstLocalizer.FormatRecommendationDetail(snapshot);
            RecommendationSeverity = rec switch
            {
                CfRecommendationState.CandidatePreferred => "Success",
                CfRecommendationState.CandidatePreferredWithoutBaseline => "Warning",
                CfRecommendationState.CurrentLinePreferred or CfRecommendationState.DomainBaselinePreferred => "Info",
                _ => "Danger"
            };
            return;
        }

        if (snapshot.Stage is CfRunStage.Canceled or CfRunStage.TimedOut or CfRunStage.BlockedByTun or CfRunStage.Failed)
        {
            HasRecommendationBanner = true;
            var issue = CfstLocalizer.Resolve(snapshot.Issue);
            RecommendationTitle = snapshot.Stage switch
            {
                CfRunStage.Canceled => "优选测速已取消",
                CfRunStage.TimedOut => snapshot.Issue?.ResourceKey switch
                {
                    "CfstScreeningTimedOut" => "CFST 初筛超时",
                    "CfstTlsTimedOut" => "TLS 校验超时",
                    _ => "优选测速达到总时间上限"
                },
                CfRunStage.BlockedByTun => "优选测速受 TUN 路由阻塞",
                _ => "优选测速未能完成"
            };
            RecommendationDetail = !string.IsNullOrEmpty(issue)
                ? issue
                : snapshot.Stage switch
                {
                    CfRunStage.Canceled => "已停止本轮测试并清理临时进程与回环端口，保留已采集诊断摘要。添加按钮已禁用。",
                    CfRunStage.TimedOut => "已达到 5 分钟总预算上限，保留已采集部分诊断摘要，添加按钮已禁用。",
                    CfRunStage.BlockedByTun => "检测到 TUN 路由处于活动状态，请关闭 TUN 后重新测速。",
                    _ => "测试过程发生异常，请检查网络或下载源。"
                };
            RecommendationSeverity = snapshot.Stage == CfRunStage.Canceled ? "Warning" : "Danger";
            return;
        }

        if (IsRunning)
        {
            HasRecommendationBanner = true;
            RecommendationTitle = $"正在执行：{StageText}";
            RecommendationDetail = "每条线路将使用独立 Xray 临时回环端口执行两轮 4 MiB 交替采样，不影响宿主机或当前代理连接。";
            RecommendationSeverity = "Info";
            return;
        }

        HasRecommendationBanner = false;
    }

    private void SetAddFeedback(string message, string? profileId)
    {
        AddFeedbackText = message;
        HasAddFeedback = !string.IsNullOrWhiteSpace(message);
        AddedProfileId = profileId;
        CanLocateAddedProfile = !string.IsNullOrWhiteSpace(profileId);
    }

    public void DisposeSubscription()
    {
        _service.SnapshotChanged -= OnSnapshotChanged;
    }
}
