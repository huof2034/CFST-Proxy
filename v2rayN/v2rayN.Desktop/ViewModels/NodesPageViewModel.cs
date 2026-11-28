#nullable enable

using ServiceLib.Cfst;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.ViewModels;

public partial class NodesPageViewModel : MyReactiveObject
{
    private readonly IProxySessionService _sessionService;

    public MainWindowViewModel MainVm { get; }
    public ProfilesViewModel ProfilesVm => MainVm.ProfilesViewModel;

    [Reactive] public partial string SearchText { get; set; }
    [Reactive] public partial bool HasPreferredBanner { get; set; }
    [Reactive] public partial string PreferredBannerText { get; set; }
    [Reactive] public partial string? PendingLocateProfileId { get; set; }
    [Reactive] public partial string? PendingLocateAddress { get; set; }
    [Reactive] public partial string SessionConnectionNote { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> SearchNowCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearSearchCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> LocateAddedProfileCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> DismissBannerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> StopBatchSpeedtestCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ApplySelectedToSessionCmd { get; }

    public NodesPageViewModel(MainWindowViewModel mainVm, IProxySessionService sessionService)
    {
        MainVm = mainVm;
        _sessionService = sessionService;
        SearchText = ProfilesVm.ServerFilter ?? string.Empty;
        SessionConnectionNote = "支持搜索、分组切换、批量测速、导入导出与订阅更新；新增优选节点将保持当前活动连接不断开。";

        this.WhenAnyValue(x => x.SearchText)
            .Subscribe(text =>
            {
                if (ProfilesVm.ServerFilter != text)
                {
                    ProfilesVm.ServerFilter = text ?? string.Empty;
                }
            });

        SearchNowCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ProfilesVm.RefreshServers();
        });

        ClearSearchCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            SearchText = string.Empty;
            ProfilesVm.ServerFilter = string.Empty;
            await ProfilesVm.RefreshServers();
        });

        LocateAddedProfileCmd = ReactiveCommand.CreateFromTask(LocateAddedProfileAsync);
        DismissBannerCmd = ReactiveCommand.Create(() =>
        {
            HasPreferredBanner = false;
            return RxVoid.Default;
        });

        StopBatchSpeedtestCmd = ReactiveCommand.Create(() =>
        {
            ProfilesVm.ServerSpeedtestStop();
            return RxVoid.Default;
        });

        ApplySelectedToSessionCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            var selected = ProfilesVm.SelectedProfile;
            if (selected is null || string.IsNullOrEmpty(selected.IndexId))
            {
                SessionConnectionNote = "请先在列表中选择一个节点。";
                return;
            }

            var result = await _sessionService.SelectProfileAsync(selected.IndexId);
            SessionConnectionNote = result.Succeeded
                ? $"已同步选中节点：{selected.Remarks}"
                : CfstLocalizer.Resolve(result.Issue);
        });
    }

    public async Task NotifyPreferredAddedAsync(string profileId, string? address, bool alreadyExists)
    {
        PendingLocateProfileId = profileId;
        PendingLocateAddress = address;

        var addrText = string.IsNullOrWhiteSpace(address) ? profileId : address;
        PreferredBannerText = alreadyExists
            ? $"该优选节点已存在（{addrText}），已保留现有连接。点击右侧按钮可定位原记录。"
            : $"已添加优选节点（{addrText}）并刷新列表，当前连接状态保持不变。";
        HasPreferredBanner = true;

        await ProfilesVm.RefreshServers();
        await TrySelectProfileInListAsync(profileId);
    }

    private async Task LocateAddedProfileAsync()
    {
        if (string.IsNullOrWhiteSpace(PendingLocateProfileId))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            SearchText = string.Empty;
            ProfilesVm.ServerFilter = string.Empty;
        }

        var found = await TrySelectProfileInListAsync(PendingLocateProfileId);
        if (!found && ProfilesVm.SubItems.Count > 0)
        {
            // Switch to "All groups" (first item) if the added node lives in local/another group.
            ProfilesVm.SelectedSub = ProfilesVm.SubItems[0];
            await Task.Delay(80);
            found = await TrySelectProfileInListAsync(PendingLocateProfileId);
        }

        if (found)
        {
            SessionConnectionNote = $"已定位优选节点：{ProfilesVm.SelectedProfile?.Remarks}（未中断当前连接）。";
        }
        else
        {
            var addr = string.IsNullOrWhiteSpace(PendingLocateAddress) ? PendingLocateProfileId : PendingLocateAddress;
            SessionConnectionNote = $"模拟预览模式：后端写入返回目标 ID「{PendingLocateProfileId}」（{addr}），接入真实节点库后将自动高亮该行。";
        }
    }

    private async Task<bool> TrySelectProfileInListAsync(string profileId)
    {
        await ProfilesVm.RefreshServers();
        var match = ProfilesVm.ProfileItems.FirstOrDefault(p => string.Equals(p.IndexId, profileId, StringComparison.Ordinal))
            ?? (!string.IsNullOrWhiteSpace(PendingLocateAddress)
                ? ProfilesVm.ProfileItems.FirstOrDefault(p => string.Equals(p.Address, PendingLocateAddress, StringComparison.OrdinalIgnoreCase))
                : null);

        if (match is null)
        {
            return false;
        }

        ProfilesVm.SelectedProfile = match;
        ProfilesVm.DispatcherRefreshServersBizInteraction.HandleSafe(RxVoid.Default).Subscribe();
        return true;
    }
}
