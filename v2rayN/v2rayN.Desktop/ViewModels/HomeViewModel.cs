#nullable enable

using System.Collections.ObjectModel;
using ServiceLib.Cfst;
using ServiceLib.Cfst.Preview;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.ViewModels;

public sealed record SysProxyModeOption(ESysProxyType Mode, string Label);

public partial class HomeViewModel : MyReactiveObject
{
    private readonly IProxySessionService _sessionService;
    private readonly MainWindowViewModel _mainVm;
    private readonly Action _openNodesPage;
    private readonly Action _openOptimizationPage;
    private readonly Action _openSettingsPage;
    private bool _isSyncingSnapshot;

    public ObservableCollection<ProxyProfileSummary> QuickProfiles { get; } = [];
    public ObservableCollection<SysProxyModeOption> SystemProxyModes { get; } =
    [
        new(ESysProxyType.ForcedChange, "自动配置系统代理（推荐）"),
        new(ESysProxyType.ForcedClear, "清除系统代理"),
        new(ESysProxyType.Pac, "PAC 模式"),
        new(ESysProxyType.Unchanged, "保持当前不修改")
    ];

    [Reactive] public partial ProxySessionState SessionState { get; set; }
    [Reactive] public partial string StateBadgeText { get; set; }
    [Reactive] public partial string StateDescription { get; set; }

    [Reactive] public partial string SelectedNodeName { get; set; }
    [Reactive] public partial string SelectedNodeAddress { get; set; }
    [Reactive] public partial string ConnectedNodeName { get; set; }
    [Reactive] public partial string ConnectedNodeAddress { get; set; }
    [Reactive] public partial bool HasConnectedNode { get; set; }
    [Reactive] public partial bool HasNodeMismatch { get; set; }

    [Reactive] public partial ProxyProfileSummary? QuickSelectedProfile { get; set; }

    [Reactive] public partial string UploadRateText { get; set; }
    [Reactive] public partial string DownloadRateText { get; set; }
    [Reactive] public partial string TotalUploadText { get; set; }
    [Reactive] public partial string TotalDownloadText { get; set; }

    [Reactive] public partial string SystemProxyStateText { get; set; }
    [Reactive] public partial string SystemProxyDetailText { get; set; }
    [Reactive] public partial bool IsSystemProxyExternal { get; set; }
    [Reactive] public partial bool IsSystemProxyActive { get; set; }
    [Reactive] public partial SysProxyModeOption? SelectedSysProxyMode { get; set; }

    [Reactive] public partial string TunStateText { get; set; }
    [Reactive] public partial string TunDetailText { get; set; }
    [Reactive] public partial bool IsTunActive { get; set; }
    [Reactive] public partial bool IsTunRequested { get; set; }
    [Reactive] public partial bool TunToggleChecked { get; set; }

    [Reactive] public partial bool CanConnect { get; set; }
    [Reactive] public partial bool CanDisconnect { get; set; }
    [Reactive] public partial bool IsConnectingOrDisconnecting { get; set; }
    [Reactive] public partial bool IsConnected { get; set; }
    [Reactive] public partial bool IsFailed { get; set; }

    [Reactive] public partial bool HasIssue { get; set; }
    [Reactive] public partial string IssueText { get; set; }
    [Reactive] public partial string ActionFeedbackText { get; set; }
    [Reactive] public partial bool HasActionFeedback { get; set; }
    [Reactive] public partial string RuntimeIsolationHint { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> ConnectCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> DisconnectCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ApplySelectedNodeCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenNodesCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenOptimizationCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenSettingsCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearConflictPreviewCmd { get; }

    public HomeViewModel(
        IProxySessionService sessionService,
        MainWindowViewModel mainVm,
        Action openNodesPage,
        Action openOptimizationPage,
        Action openSettingsPage)
    {
        _sessionService = sessionService;
        _mainVm = mainVm;
        _openNodesPage = openNodesPage;
        _openOptimizationPage = openOptimizationPage;
        _openSettingsPage = openSettingsPage;

        RuntimeIsolationHint = CfstDesktopRuntime.IsEnabled
            ? $"独立数据目录：{CfstDesktopRuntime.DataRoot}（开发预览期间拦截正式接管，宿主机原版代理保持在线）"
            : "标准运行时模式";

        var canConnectObs = this.WhenAnyValue(x => x.CanConnect, x => x.IsConnectingOrDisconnecting,
            (can, busy) => can && !busy);
        var canDisconnectObs = this.WhenAnyValue(x => x.CanDisconnect, x => x.IsConnectingOrDisconnecting,
            (can, busy) => can && !busy);

        ConnectCmd = ReactiveCommand.CreateFromTask(ConnectAsync, canConnectObs);
        DisconnectCmd = ReactiveCommand.CreateFromTask(DisconnectAsync, canDisconnectObs);
        ApplySelectedNodeCmd = ReactiveCommand.CreateFromTask(ApplySelectedNodeAsync);
        OpenNodesCmd = ReactiveCommand.Create(() => { _openNodesPage(); return RxVoid.Default; });
        OpenOptimizationCmd = ReactiveCommand.Create(() => { _openOptimizationPage(); return RxVoid.Default; });
        OpenSettingsCmd = ReactiveCommand.Create(() => { _openSettingsPage(); return RxVoid.Default; });
        ClearConflictPreviewCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            if (_sessionService is PreviewProxySessionService preview)
            {
                await preview.DisconnectAsync();
                SetActionFeedback("已刷新会话检测状态。");
            }
            else
            {
                ApplySnapshot(_sessionService.Snapshot);
                SetActionFeedback("已重新读取当前代理会话状态。");
            }
        });

        this.WhenAnyValue(x => x.QuickSelectedProfile)
            .Where(p => !_isSyncingSnapshot && p is not null)
            .SubscribeAsync(async profile =>
            {
                if (profile is null || profile.Id == _sessionService.Snapshot.SelectedProfile?.Id)
                {
                    return;
                }

                var result = await _sessionService.SelectProfileAsync(profile.Id);
                if (!result.Succeeded)
                {
                    SetActionFeedback(CfstLocalizer.Resolve(result.Issue));
                    ApplySnapshot(_sessionService.Snapshot);
                }
                else
                {
                    SetActionFeedback($"已选中节点：{profile.Name}");
                }
            });

        this.WhenAnyValue(x => x.SelectedSysProxyMode)
            .Where(opt => !_isSyncingSnapshot && opt is not null)
            .SubscribeAsync(async opt =>
            {
                if (opt is null)
                {
                    return;
                }

                var statusVm = _mainVm.StatusBarViewModel;
                var targetIndex = (int)opt.Mode;
                if (statusVm.SystemProxySelected != targetIndex)
                {
                    statusVm.SystemProxySelected = targetIndex;
                }
                SetActionFeedback($"系统代理偏好已设为：{opt.Label}");
                await Task.CompletedTask;
            });

        this.WhenAnyValue(x => x.TunToggleChecked)
            .Where(_ => !_isSyncingSnapshot)
            .SubscribeAsync(async enabled =>
            {
                if (enabled && Utils.IsWindows() && !Utils.IsAdministrator())
                {
                    _isSyncingSnapshot = true;
                    TunToggleChecked = false;
                    _isSyncingSnapshot = false;
                    SetActionFeedback("开启 TUN 模式需要管理员权限；本轮实测范围为系统代理，可在「代理设置」中提权重启。");
                    return;
                }

                _mainVm.StatusBarViewModel.EnableTun = enabled;
                SetActionFeedback(enabled ? "已请求启用 TUN（需在有效会话时生效）。" : "已关闭 TUN 请求。");
                await Task.CompletedTask;
            });

        RefreshQuickProfiles();
        _mainVm.ProfilesViewModel.ProfileItems.CollectionChanged += (_, _) =>
        {
            Dispatcher.UIThread.Post(RefreshQuickProfiles);
        };

        _sessionService.SnapshotChanged += OnSnapshotChanged;
        ApplySnapshot(_sessionService.Snapshot);
    }

    private void RefreshQuickProfiles()
    {
        var items = _mainVm.ProfilesViewModel.ProfileItems;
        List<ProxyProfileSummary> next;
        if (_sessionService is PreviewProxySessionService || items.Count == 0)
        {
            next = PreviewProxySessionService.Profiles.ToList();
        }
        else
        {
            next = items
                .Take(50)
                .Select(p => new ProxyProfileSummary(p.IndexId, p.Remarks, $"{p.Address}:{p.Port}"))
                .ToList();
        }

        _isSyncingSnapshot = true;
        try
        {
            QuickProfiles.Clear();
            foreach (var item in next)
            {
                QuickProfiles.Add(item);
            }

            var currentId = _sessionService.Snapshot.SelectedProfile?.Id;
            QuickSelectedProfile = QuickProfiles.FirstOrDefault(p => p.Id == currentId)
                ?? QuickProfiles.FirstOrDefault();
        }
        finally
        {
            _isSyncingSnapshot = false;
        }
    }

    private async Task ConnectAsync()
    {
        var result = await _sessionService.ConnectAsync();
        if (!result.Succeeded)
        {
            SetActionFeedback(CfstLocalizer.Resolve(result.Issue));
        }
        else
        {
            SetActionFeedback("已请求建立代理会话。");
        }
    }

    private async Task DisconnectAsync()
    {
        var result = await _sessionService.DisconnectAsync();
        if (!result.Succeeded)
        {
            SetActionFeedback(CfstLocalizer.Resolve(result.Issue));
        }
        else
        {
            SetActionFeedback("已断开代理连接并恢复本地监听状态。");
        }
    }

    private async Task ApplySelectedNodeAsync()
    {
        var target = _sessionService.Snapshot.SelectedProfile;
        if (target is null)
        {
            return;
        }

        var result = await _sessionService.SelectProfileAsync(target.Id);
        SetActionFeedback(result.Succeeded
            ? $"已应用节点：{target.Name}"
            : CfstLocalizer.Resolve(result.Issue));
    }

    private void OnSnapshotChanged(ProxySnapshot snapshot)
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

    private void ApplySnapshot(ProxySnapshot snapshot)
    {
        _isSyncingSnapshot = true;
        try
        {
            SessionState = snapshot.State;
            StateBadgeText = CfstLocalizer.FormatSessionState(snapshot.State);
            IsConnected = snapshot.State == ProxySessionState.Connected;
            IsFailed = snapshot.State == ProxySessionState.Failed;
            IsConnectingOrDisconnecting = snapshot.State is ProxySessionState.Connecting or ProxySessionState.Disconnecting;
            CanConnect = snapshot.CanConnect;
            CanDisconnect = snapshot.State == ProxySessionState.Connected;

            StateDescription = snapshot.State switch
            {
                ProxySessionState.Disconnected => snapshot.CanConnect
                    ? "当前未连接。您可以先自由切换选中节点或运行优选 IP，不会触发后台代理启动。"
                    : "当前连接受阻，请先处理下方提示项后再建立连接。",
                ProxySessionState.Connecting => "正在启动独立代理内核并检查监听就绪…",
                ProxySessionState.Connected => "代理内核运行正常，正在转发所选节点流量。",
                ProxySessionState.Disconnecting => "正在停止自有内核进程并回收本机系统代理设置…",
                ProxySessionState.Failed => "代理连接失败，请查看下方原因或调整节点配置后重试。",
                _ => string.Empty
            };

            SelectedNodeName = snapshot.SelectedProfile?.Name ?? "未选择节点";
            SelectedNodeAddress = snapshot.SelectedProfile?.Address ?? "-";

            HasConnectedNode = snapshot.ConnectedProfile is not null;
            ConnectedNodeName = snapshot.ConnectedProfile?.Name ?? "当前无活动连接";
            ConnectedNodeAddress = snapshot.ConnectedProfile?.Address ?? "-";

            HasNodeMismatch = IsConnected
                && snapshot.SelectedProfile is not null
                && snapshot.ConnectedProfile is not null
                && !string.Equals(snapshot.SelectedProfile.Id, snapshot.ConnectedProfile.Id, StringComparison.Ordinal);

            if (snapshot.SelectedProfile is not null)
            {
                QuickSelectedProfile = QuickProfiles.FirstOrDefault(p => p.Id == snapshot.SelectedProfile.Id)
                    ?? QuickSelectedProfile;
            }

            UploadRateText = snapshot.Traffic is null ? "0 B/s" : $"{CfstLocalizer.FormatSpeed(snapshot.Traffic.UploadBytesPerSecond)}";
            DownloadRateText = snapshot.Traffic is null ? "0 B/s" : $"{CfstLocalizer.FormatSpeed(snapshot.Traffic.DownloadBytesPerSecond)}";
            TotalUploadText = CfstLocalizer.FormatBytes(snapshot.Traffic?.TotalUploadBytes);
            TotalDownloadText = CfstLocalizer.FormatBytes(snapshot.Traffic?.TotalDownloadBytes);

            IsSystemProxyExternal = snapshot.IsSystemProxyExternal;
            IsSystemProxyActive = snapshot.IsSystemProxyActive;
            SelectedSysProxyMode = SystemProxyModes.FirstOrDefault(m => m.Mode == snapshot.RequestedSystemProxyMode)
                ?? SystemProxyModes[0];

            SystemProxyStateText = snapshot.IsSystemProxyExternal
                ? "外部客户端占用中"
                : snapshot.IsSystemProxyActive
                    ? "已由 CFST Proxy 接管"
                    : "未接管（安全隔离）";

            SystemProxyDetailText = snapshot.IsSystemProxyExternal
                ? "检测到宿主机系统代理正由外部进程（如原版 v2rayN）控制，本客户端不会覆盖该设置。"
                : $"请求模式：{CfstLocalizer.FormatSysProxyMode(snapshot.RequestedSystemProxyMode)} · 本轮重点验收项";

            IsTunRequested = snapshot.IsTunRequested;
            IsTunActive = snapshot.IsTunActive;
            TunToggleChecked = snapshot.IsTunRequested;

            TunStateText = snapshot.IsTunActive
                ? "TUN 虚拟网卡运行中"
                : snapshot.IsTunRequested
                    ? "已请求 TUN（待连接时生效）"
                    : "TUN 未开启";

            TunDetailText = Utils.IsWindows() && !Utils.IsAdministrator()
                ? "保留原版 TUN 能力与入口；当前非管理员权限，本轮系统代理实测不开启 TUN。"
                : "保留原版 TUN 入口；开启 TUN 后将阻塞 CFST 优选测速路径。";

            IssueText = CfstLocalizer.Resolve(snapshot.Issue);
            HasIssue = !string.IsNullOrEmpty(IssueText);
        }
        finally
        {
            _isSyncingSnapshot = false;
        }
    }

    private void SetActionFeedback(string message)
    {
        ActionFeedbackText = message;
        HasActionFeedback = !string.IsNullOrWhiteSpace(message);
    }

    public void DisposeSubscription()
    {
        _sessionService.SnapshotChanged -= OnSnapshotChanged;
    }
}
