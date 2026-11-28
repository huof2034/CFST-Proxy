#nullable enable

using System.Collections.ObjectModel;
using ServiceLib.Cfst;
using ServiceLib.Cfst.Preview;

namespace v2rayN.Desktop.ViewModels;

public enum CfstNavigationPage
{
    Home = 0,
    Nodes = 1,
    Optimization = 2,
    Settings = 3
}

public sealed record CfstPreviewScenarioItem(string Key, string Label, string Group);

public partial class CfstShellViewModel : MyReactiveObject
{
    private readonly IProxySessionService _sessionService;
    private readonly ICfOptimizationService _optimizationService;
    private readonly PreviewProxySessionService? _previewSession;
    private readonly PreviewCfOptimizationService? _previewOptimization;

    public MainWindowViewModel MainVm { get; }
    public HomeViewModel HomeVm { get; }
    public NodesPageViewModel NodesVm { get; }
    public OptimizationViewModel OptimizationVm { get; }
    public SettingsPageViewModel SettingsVm { get; }

    [Reactive] public partial CfstNavigationPage CurrentPage { get; set; }
    [Reactive] public partial MyReactiveObject CurrentPageViewModel { get; set; }
    [Reactive] public partial string WindowTitle { get; set; }
    [Reactive] public partial string StatusPillText { get; set; }
    [Reactive] public partial ProxySessionState SessionState { get; set; }
    [Reactive] public partial string ActiveNodeText { get; set; }
    [Reactive] public partial string SysProxyPillText { get; set; }
    [Reactive] public partial string TunPillText { get; set; }
    [Reactive] public partial string GlobalBannerText { get; set; }
    [Reactive] public partial bool HasGlobalBanner { get; set; }
    [Reactive] public partial bool IsPreviewMode { get; set; }
    [Reactive] public partial string ActivePreviewScenarioLabel { get; set; }

    public bool IsHomeSelected => CurrentPage == CfstNavigationPage.Home;
    public bool IsNodesSelected => CurrentPage == CfstNavigationPage.Nodes;
    public bool IsOptimizationSelected => CurrentPage == CfstNavigationPage.Optimization;
    public bool IsSettingsSelected => CurrentPage == CfstNavigationPage.Settings;

    public ObservableCollection<CfstPreviewScenarioItem> PreviewScenarios { get; } =
    [
        new("session:normal", "会话 · 正常未连接", "会话状态"),
        new("session:conflict", "会话 · 原版占用冲突", "会话状态"),
        new("session:connected", "会话 · 模拟已连接", "会话状态"),
        new("opt:idle", "优选 · 等待就绪", "优选阶段与结论"),
        new("opt:screening", "优选 · CFST 初筛中", "优选阶段与结论"),
        new("opt:tls", "优选 · TLS 校验中", "优选阶段与结论"),
        new("opt:measuring", "优选 · 代理实测中", "优选阶段与结论"),
        new("opt:candidate", "优选 · 候选 IP 胜出", "优选阶段与结论"),
        new("opt:nobaseline", "优选 · 缺少基线但候选可用", "优选阶段与结论"),
        new("opt:current", "优选 · 当前 IP 占优", "优选阶段与结论"),
        new("opt:domain", "优选 · 域名基线占优", "优选阶段与结论"),
        new("opt:none", "优选 · 无合格候选", "优选阶段与结论"),
        new("opt:canceled", "优选 · 已取消", "优选阶段与结论"),
        new("opt:timeout", "优选 · 超时", "优选阶段与结论"),
        new("opt:tun", "优选 · TUN 阻塞测速", "优选阶段与结论"),
        new("opt:failed", "优选 · 下载源失败", "优选阶段与结论")
    ];

    public ReactiveCommand<CfstNavigationPage, RxVoid> NavigateCmd { get; }
    public ReactiveCommand<string, RxVoid> ApplyPreviewScenarioCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ToggleQuickConnectCmd { get; }

    public CfstShellViewModel(
        MainWindowViewModel mainVm,
        IProxySessionService? sessionService = null,
        ICfOptimizationService? optimizationService = null)
    {
        MainVm = mainVm;
        _sessionService = sessionService ?? new PreviewProxySessionService();
        _optimizationService = optimizationService ?? new PreviewCfOptimizationService();
        _previewSession = _sessionService as PreviewProxySessionService;
        _previewOptimization = _optimizationService as PreviewCfOptimizationService;

        IsPreviewMode = _previewSession is not null || _previewOptimization is not null;
        ActivePreviewScenarioLabel = IsPreviewMode ? "预览演示：默认就绪" : "实时服务";

        WindowTitle = Utils.IsWindows()
            ? $"{Utils.GetVersion()} · {(Utils.IsAdministrator() ? ResUI.RunAsAdmin : ResUI.NotRunAsAdmin)}"
            : Utils.GetVersion();

        HomeVm = new HomeViewModel(
            _sessionService,
            mainVm,
            () => NavigateTo(CfstNavigationPage.Nodes),
            () => NavigateTo(CfstNavigationPage.Optimization),
            () => NavigateTo(CfstNavigationPage.Settings));

        NodesVm = new NodesPageViewModel(mainVm, _sessionService);

        OptimizationVm = new OptimizationViewModel(
            _optimizationService,
            OnPreferredNodeAddedAsync);

        SettingsVm = new SettingsPageViewModel(mainVm, _sessionService);

        CurrentPage = CfstNavigationPage.Home;
        CurrentPageViewModel = HomeVm;

        NavigateCmd = ReactiveCommand.Create<CfstNavigationPage, RxVoid>(page =>
        {
            NavigateTo(page);
            return RxVoid.Default;
        });

        ApplyPreviewScenarioCmd = ReactiveCommand.CreateFromTask<string, RxVoid>(async key =>
        {
            await ApplyPreviewScenarioAsync(key);
            return RxVoid.Default;
        });

        ToggleQuickConnectCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            if (_sessionService.Snapshot.State == ProxySessionState.Connected)
            {
                await _sessionService.DisconnectAsync();
            }
            else if (_sessionService.Snapshot.CanConnect)
            {
                await _sessionService.ConnectAsync();
            }
        });

        _sessionService.SnapshotChanged += OnSessionSnapshotChanged;
        ApplySessionSnapshot(_sessionService.Snapshot);
    }

    public void NavigateTo(CfstNavigationPage page)
    {
        CurrentPage = page;
        CurrentPageViewModel = page switch
        {
            CfstNavigationPage.Nodes => NodesVm,
            CfstNavigationPage.Optimization => OptimizationVm,
            CfstNavigationPage.Settings => SettingsVm,
            _ => HomeVm
        };

        this.RaisePropertyChanged(nameof(IsHomeSelected));
        this.RaisePropertyChanged(nameof(IsNodesSelected));
        this.RaisePropertyChanged(nameof(IsOptimizationSelected));
        this.RaisePropertyChanged(nameof(IsSettingsSelected));
    }

    public async Task RefreshActivePageAsync()
    {
        switch (CurrentPage)
        {
            case CfstNavigationPage.Nodes:
                await MainVm.ProfilesViewModel.RefreshServers();
                break;
            case CfstNavigationPage.Optimization:
                await OptimizationVm.LoadTemplatesAsync();
                break;
            case CfstNavigationPage.Settings:
                SettingsVm.RefreshDiagnostics();
                break;
        }
    }

    private async Task OnPreferredNodeAddedAsync(string profileId, string? address, bool alreadyExists)
    {
        await NodesVm.NotifyPreferredAddedAsync(profileId, address, alreadyExists);
        NavigateTo(CfstNavigationPage.Nodes);
    }

    private void OnSessionSnapshotChanged(ProxySnapshot snapshot)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySessionSnapshot(snapshot);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplySessionSnapshot(snapshot));
        }
    }

    private void ApplySessionSnapshot(ProxySnapshot snapshot)
    {
        SessionState = snapshot.State;
        StatusPillText = Common.CfstLocalizer.FormatSessionState(snapshot.State);

        var active = snapshot.ConnectedProfile ?? snapshot.SelectedProfile;
        ActiveNodeText = active is null ? "未选择节点" : $"{active.Name} ({active.Address})";

        SysProxyPillText = snapshot.IsSystemProxyExternal
            ? "系统代理：外部占用"
            : snapshot.IsSystemProxyActive
                ? $"系统代理：已接管 ({Common.CfstLocalizer.FormatSysProxyMode(snapshot.RequestedSystemProxyMode)})"
                : "系统代理：未接管";

        TunPillText = snapshot.IsTunActive
            ? "TUN：已运行"
            : snapshot.IsTunRequested
                ? "TUN：已请求"
                : "TUN：关闭";

        var issueText = Common.CfstLocalizer.Resolve(snapshot.Issue);
        HasGlobalBanner = !string.IsNullOrEmpty(issueText);
        GlobalBannerText = issueText;
    }

    private async Task ApplyPreviewScenarioAsync(string key)
    {
        var label = PreviewScenarios.FirstOrDefault(s => s.Key == key)?.Label ?? key;
        ActivePreviewScenarioLabel = $"预览：{label}";

        if (key.StartsWith("session:", StringComparison.Ordinal) && _previewSession is not null)
        {
            switch (key)
            {
                case "session:normal":
                    await _previewSession.DisconnectAsync();
                    break;
                case "session:conflict":
                    _previewSession.ShowOriginalClientConflict();
                    break;
                case "session:connected":
                    if (_previewSession.Snapshot.Issue is not null)
                    {
                        await _previewSession.DisconnectAsync();
                    }
                    await _previewSession.ConnectAsync();
                    break;
            }

            NavigateTo(CfstNavigationPage.Home);
            return;
        }

        if (key.StartsWith("opt:", StringComparison.Ordinal) && _previewOptimization is not null)
        {
            switch (key)
            {
                case "opt:idle":
                    _previewOptimization.Show(CfRunStage.Queued);
                    break;
                case "opt:screening":
                    _previewOptimization.Show(CfRunStage.Screening);
                    break;
                case "opt:tls":
                    _previewOptimization.Show(CfRunStage.VerifyingTls);
                    break;
                case "opt:measuring":
                    _previewOptimization.Show(CfRunStage.MeasuringProxy);
                    break;
                case "opt:candidate":
                    _previewOptimization.Show(CfRunStage.Completed, CfRecommendationState.CandidatePreferred);
                    break;
                case "opt:nobaseline":
                    _previewOptimization.Show(CfRunStage.Completed, CfRecommendationState.CandidatePreferredWithoutBaseline);
                    break;
                case "opt:current":
                    _previewOptimization.Show(CfRunStage.Completed, CfRecommendationState.CurrentLinePreferred);
                    break;
                case "opt:domain":
                    _previewOptimization.Show(CfRunStage.Completed, CfRecommendationState.DomainBaselinePreferred);
                    break;
                case "opt:none":
                    _previewOptimization.Show(CfRunStage.Completed, CfRecommendationState.NoEligibleCandidate);
                    break;
                case "opt:canceled":
                    _previewOptimization.Show(CfRunStage.Canceled);
                    break;
                case "opt:timeout":
                    _previewOptimization.Show(CfRunStage.TimedOut);
                    break;
                case "opt:tun":
                    _previewOptimization.Show(CfRunStage.BlockedByTun);
                    break;
                case "opt:failed":
                    _previewOptimization.Show(CfRunStage.Failed);
                    break;
            }

            NavigateTo(CfstNavigationPage.Optimization);
        }
    }

    public void DisposeServices()
    {
        _sessionService.SnapshotChanged -= OnSessionSnapshotChanged;
        HomeVm.DisposeSubscription();
        OptimizationVm.DisposeSubscription();
    }
}
