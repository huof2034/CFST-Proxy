#nullable enable

using System.Collections.ObjectModel;
using ServiceLib.Cfst;
using ServiceLib.Cfst.Preview;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;

namespace v2rayN.Desktop.ViewModels;

public partial class SettingsPageViewModel : MyReactiveObject
{
    private readonly IProxySessionService _sessionService;

    public MainWindowViewModel MainVm { get; }
    public StatusBarViewModel StatusBarVm => MainVm.StatusBarViewModel;
    public CheckUpdateViewModel CheckUpdateVm => MainVm.CheckUpdateViewModel;
    public BackupAndRestoreViewModel BackupAndRestoreVm => MainVm.BackupAndRestoreViewModel;
    public MsgViewModel MsgVm => MainVm.MsgViewModel;
    public CfstApplicationUpdateViewModel AppUpdate { get; } = new();

    public ObservableCollection<string> LogLevelOptions { get; } = [.. Global.LogLevels];
    public ObservableCollection<string> CoreTypeOptions { get; } = [.. Global.CoreTypes];

    [Reactive] public partial int LocalPort { get; set; }
    [Reactive] public partial bool AllowLanConn { get; set; }
    [Reactive] public partial bool AutoRun { get; set; }
    [Reactive] public partial bool HideToTrayWhenClose { get; set; }
    [Reactive] public partial bool AutoHideStartup { get; set; }
    [Reactive] public partial bool EnableStatistics { get; set; }
    [Reactive] public partial bool DisplayRealTimeSpeed { get; set; }
    [Reactive] public partial string SelectedLogLevel { get; set; }
    [Reactive] public partial string VlessDefaultCore { get; set; }

    [Reactive] public partial string SaveFeedbackText { get; set; }
    [Reactive] public partial bool HasSaveFeedback { get; set; }

    [Reactive] public partial string RuntimeDataRootText { get; set; }
    [Reactive] public partial string AppIdentityText { get; set; }
    [Reactive] public partial string HotkeyConflictSummary { get; set; }
    [Reactive] public partial bool HasHotkeyConflict { get; set; }
    [Reactive] public partial string UpdateIsolationNote { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> SaveQuickSettingsCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ReloadFormStateCmd { get; }

    public SettingsPageViewModel(MainWindowViewModel mainVm, IProxySessionService sessionService)
    {
        MainVm = mainVm;
        _sessionService = sessionService;
        _config = AppManager.Instance.Config;

        RuntimeDataRootText = CfstDesktopRuntime.DataRoot ?? Utils.StartupPath();
        AppIdentityText = Utils.GetVersion();
        UpdateIsolationNote = "已隔离原版 v2rayN 应用本体自更新，防止覆盖 CFST Proxy；内核与 Geo 资源更新保留可用。";

        SaveQuickSettingsCmd = ReactiveCommand.CreateFromTask(SaveQuickSettingsAsync);
        ReloadFormStateCmd = ReactiveCommand.Create(() =>
        {
            LoadFromConfig();
            RefreshDiagnostics();
            return RxVoid.Default;
        });

        LoadFromConfig();
        RefreshDiagnostics();
    }

    public void LoadFromConfig()
    {
        var inbound = _config?.Inbound.FirstOrDefault();
        LocalPort = inbound?.LocalPort ?? 10808;
        AllowLanConn = inbound?.AllowLANConn ?? false;
        AutoRun = _config?.GuiItem.AutoRun ?? false;
        HideToTrayWhenClose = _config?.UiItem.Hide2TrayWhenClose ?? true;
        AutoHideStartup = _config?.UiItem.AutoHideStartup ?? false;
        EnableStatistics = _config?.GuiItem.EnableStatistics ?? false;
        DisplayRealTimeSpeed = _config?.GuiItem.DisplayRealTimeSpeed ?? true;
        SelectedLogLevel = string.IsNullOrWhiteSpace(_config?.CoreBasicItem.Loglevel)
            ? Global.LogLevels.FirstOrDefault() ?? "warning"
            : _config.CoreBasicItem.Loglevel;

        var vlessCore = _config?.CoreTypeItem?.FirstOrDefault(x => x.ConfigType == EConfigType.VLESS)?.CoreType
            ?? ECoreType.Xray;
        VlessDefaultCore = vlessCore.ToString();
    }

    public void RefreshDiagnostics()
    {
        if (Utils.IsWindows() && HotkeyManager.Instance.FailedHotkeys.Count > 0)
        {
            HasHotkeyConflict = true;
            HotkeyConflictSummary = $"检测到全局热键注册冲突（可能与原版 v2rayN 争用）：{string.Join("；", HotkeyManager.Instance.FailedHotkeys)}";
        }
        else
        {
            HasHotkeyConflict = false;
            HotkeyConflictSummary = "当前全局热键注册正常，未检测到快捷键占用冲突。";
        }
    }

    private async Task SaveQuickSettingsAsync()
    {
        if (LocalPort is < 1024 or > 65535)
        {
            SetFeedback("本地入站端口需在 1024 ~ 65535 之间。");
            return;
        }

        if (_config is null)
        {
            SetFeedback("配置尚未初始化，无法保存。");
            return;
        }

        var inbound = _config.Inbound.FirstOrDefault();
        if (inbound is not null)
        {
            inbound.LocalPort = LocalPort;
            inbound.AllowLANConn = AllowLanConn;
        }

        var previousAutoRun = _config.GuiItem.AutoRun;
        _config.GuiItem.AutoRun = AutoRun;
        _config.UiItem.Hide2TrayWhenClose = HideToTrayWhenClose;
        _config.UiItem.AutoHideStartup = AutoHideStartup;
        _config.GuiItem.EnableStatistics = EnableStatistics;
        _config.GuiItem.DisplayRealTimeSpeed = DisplayRealTimeSpeed;
        _config.CoreBasicItem.Loglevel = SelectedLogLevel;

        if (Enum.TryParse<ECoreType>(VlessDefaultCore, out var parsedCore) && _config.CoreTypeItem is not null)
        {
            var existing = _config.CoreTypeItem.FirstOrDefault(x => x.ConfigType == EConfigType.VLESS);
            if (existing is not null)
            {
                existing.CoreType = parsedCore;
            }
            else
            {
                _config.CoreTypeItem.Add(new CoreTypeItem { ConfigType = EConfigType.VLESS, CoreType = parsedCore });
            }
        }

        await ConfigHandler.SaveConfig(_config);
        if (previousAutoRun != AutoRun)
        {
            await AutoStartupHandler.UpdateTask(_config);
        }
        await StatusBarVm.InboundDisplayStatus();

        if (_sessionService.Snapshot.State == ProxySessionState.Connected && _sessionService is not PreviewProxySessionService)
        {
            await MainVm.Reload();
            SetFeedback("常用设置已保存，并已通知活动代理会话重新加载配置。");
        }
        else
        {
            SetFeedback("常用设置已保存至 CFST Proxy 独立配置（未连接状态不会自动启动代理）。");
        }

        RefreshDiagnostics();
    }

    private void SetFeedback(string message)
    {
        SaveFeedbackText = message;
        HasSaveFeedback = !string.IsNullOrWhiteSpace(message);
    }
}
