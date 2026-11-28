#nullable enable

using ServiceLib.ViewModels;

namespace ServiceLib.Cfst;

[SupportedOSPlatform("windows")]
internal sealed class CfstProxySessionService : IProxySessionService
{
    private readonly MainWindowViewModel _window;
    private readonly SemaphoreSlim _actions = new(1, 1);
    private readonly SemaphoreSlim _proxyWrites = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IDisposable _statistics;
    private ProxySnapshot _snapshot;
    private CfstWindowsProxyState? _originalProxy;
    private CfstWindowsProxyState? _appliedProxy;
    private volatile bool _armed;
    private Config Config => AppManager.Instance.Config;
    public ProxySnapshot Snapshot => Volatile.Read(ref _snapshot);
    public event Action<ProxySnapshot>? SnapshotChanged;

    public CfstProxySessionService(MainWindowViewModel window)
    {
        _window = window;
        _snapshot = new(ProxySessionState.Disconnected, null, null, null, Config.SystemProxyItem.SysProxyType,
            false, false, Config.TunModeItem.EnableTun, false, false);
        _statistics = AppEvents.DispatcherStatisticsRequested.AsObservable().Subscribe(speed =>
        {
            if (Snapshot.State == ProxySessionState.Connected)
            {
                Publish(Snapshot with { Traffic = new(speed.ProxyUp, speed.ProxyDown, speed.TotalUp, speed.TotalDown) });
            }
        });
        _ = WatchAsync();
    }

    public bool AllowsFormalProxy => _armed && !CfstHostState.OriginalIsRunning();

    public async Task<ProxyActionResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        await _actions.WaitAsync(cancellationToken);
        try
        {
            await _window.Initialization.WaitAsync(cancellationToken);
            if (Snapshot.State == ProxySessionState.Connected && CoreManager.Instance.IsMainProcessRunning)
            {
                return new(true);
            }

            var profile = await ConfigHandler.GetDefaultServer(Config);
            var issue = GetBlocker(profile, checkPort: true);
            if (issue is not null)
            {
                Publish(Snapshot with { Issue = issue, CanConnect = false });
                return new(false, issue);
            }

            Publish(Snapshot with { State = ProxySessionState.Connecting, SelectedProfile = Summary(profile), CanConnect = false, Issue = null });
            _armed = true;
            try
            {
                await _window.Reload();
                if (!AllowsFormalProxy || !CoreManager.Instance.IsMainProcessRunning)
                {
                    return await FailAsync("CfstConnectionFailed");
                }
                if (Config.SystemProxyItem.SysProxyType is ESysProxyType.ForcedChange or ESysProxyType.Pac && _appliedProxy?.Active != true)
                {
                    return await FailAsync("CfstSystemProxyFailed");
                }

                Publish(Snapshot with { State = ProxySessionState.Connected, ConnectedProfile = Summary(profile), Issue = null });
                return new(true);
            }
            catch (Exception exception)
            {
                Logging.SaveLog("CFST connection failed", exception);
                return await FailAsync("CfstConnectionFailed");
            }
        }
        finally
        {
            _actions.Release();
        }
    }

    public async Task<ProxyActionResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _actions.WaitAsync(cancellationToken);
        try
        {
            _armed = false;
            Publish(Snapshot with { State = ProxySessionState.Disconnecting, CanConnect = false });
            await _window.WaitForReloadAsync();
            try
            {
                await ApplySystemProxyAsync(forceDisable: true, null);
            }
            finally
            {
                await CoreManager.Instance.CoreStop();
            }
            await RefreshAsync(ProxySessionState.Disconnected, clearIssue: true);
            return new(true);
        }
        finally
        {
            _actions.Release();
        }
    }

    public async Task<ProxyActionResult> SelectProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await _actions.WaitAsync(cancellationToken);
        try
        {
            var profile = await AppManager.Instance.GetProfileItem(profileId);
            if (profile is null)
            {
                return new(false, new("CfstProfileUnavailable"));
            }

            var previousId = Config.IndexId;
            await ConfigHandler.SetDefaultServerIndex(Config, profileId);
            if (Snapshot.State == ProxySessionState.Connected && AllowsFormalProxy)
            {
                await _window.Reload();
                if (!CoreManager.Instance.IsMainProcessRunning)
                {
                    return await FailAsync("CfstConnectionFailed");
                }
                if (CoreManager.Instance.RunningProfile?.IndexId != profileId)
                {
                    await ConfigHandler.SetDefaultServerIndex(Config, previousId);
                    await RefreshAsync();
                    return new(false, new("CfstConnectionFailed"));
                }
            }

            await RefreshAsync(clearIssue: true);
            return new(true);
        }
        finally
        {
            _actions.Release();
        }
    }

    public async Task<bool> ApplySystemProxyAsync(bool forceDisable, Func<Task<bool>>? apply)
    {
        await _proxyWrites.WaitAsync();
        try
        {
            var live = CfstWindowsProxyState.Capture();
            if (forceDisable || Config.SystemProxyItem.SysProxyType == ESysProxyType.Unchanged)
            {
                if (_originalProxy is not null && _appliedProxy is not null)
                {
                    SysProxyHandler.StopCfstPac();
                    _originalProxy.RestoreChanges(_appliedProxy);
                    _originalProxy = null;
                    _appliedProxy = null;
                }
                return true;
            }

            if (!AllowsFormalProxy || !CoreManager.Instance.IsMainProcessRunning || apply is null)
            {
                return false;
            }
            if (_appliedProxy is not null && !live.SameAs(_appliedProxy))
            {
                return false;
            }

            _originalProxy ??= live;
            var result = await apply();
            _appliedProxy = CfstWindowsProxyState.Capture();
            return result;
        }
        finally
        {
            _proxyWrites.Release();
        }
    }

    public void StopWatching()
    {
        _lifetime.Cancel();
        _statistics.Dispose();
    }

    private async Task<ProxyActionResult> FailAsync(string key)
    {
        _armed = false;
        await _window.WaitForReloadAsync();
        await ApplySystemProxyAsync(forceDisable: true, null);
        await CoreManager.Instance.CoreStop();
        var issue = new CfstIssue(key);
        Publish(Snapshot with { State = ProxySessionState.Failed, ConnectedProfile = null, Traffic = null, Issue = issue });
        await RefreshAsync();
        return new(false, issue);
    }

    private async Task WatchAsync()
    {
        try
        {
            await _window.Initialization;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                if (!_actions.Wait(0))
                {
                    continue;
                }
                try
                {
                    if (Snapshot.State == ProxySessionState.Connected && (!CoreManager.Instance.IsMainProcessRunning || !AllowsFormalProxy))
                    {
                        await FailAsync(CfstHostState.OriginalIsRunning() ? "CfstOriginalClientRunning" : "CfstConnectionFailed");
                    }
                    else
                    {
                        await RefreshAsync();
                    }
                }
                finally
                {
                    _actions.Release();
                }
            } while (await timer.WaitForNextTickAsync(_lifetime.Token));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) { Logging.SaveLog("CFST proxy status check failed", exception); }
    }

    private async Task RefreshAsync(ProxySessionState? forcedState = null, bool clearIssue = false)
    {
        var state = forcedState ?? Snapshot.State;
        var profile = await AppManager.Instance.GetProfileItem(Config.IndexId);
        var live = CfstWindowsProxyState.Capture();
        var owned = _appliedProxy?.SameAs(live) == true;
        var blocker = state is ProxySessionState.Disconnected or ProxySessionState.Failed ? GetBlocker(profile, checkPort: true) : null;
        Publish(new(state, Summary(profile),
            state == ProxySessionState.Connected ? Summary(CoreManager.Instance.RunningProfile) : null,
            state == ProxySessionState.Connected ? Snapshot.Traffic : null,
            Config.SystemProxyItem.SysProxyType,
            live.Active, live.Active && !owned, Config.TunModeItem.EnableTun, CoreManager.Instance.IsTunRunning,
            state is (ProxySessionState.Disconnected or ProxySessionState.Failed) && blocker is null,
            blocker ?? (clearIssue || Snapshot.Issue?.ResourceKey is "CfstOriginalClientRunning" or "CfstPortOccupied" or "CfstNoProfile" ? null : Snapshot.Issue)));
    }

    private CfstIssue? GetBlocker(ProfileItem? profile, bool checkPort)
    {
        if (CfstHostState.OriginalIsRunning())
        {
            return new("CfstOriginalClientRunning");
        }
        if (profile is null)
        {
            return new("CfstNoProfile");
        }
        if (Config.TunModeItem.EnableTun && !Utils.IsAdministrator())
        {
            return new("CfstTunRequiresAdmin");
        }
        var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        if (checkPort && (port is <= 0 or > 65535 ||
            IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(listener => listener.Port == port)))
        {
            return new("CfstPortOccupied");
        }
        return null;
    }

    private void Publish(ProxySnapshot value)
    {
        if (Snapshot != value)
        {
            Volatile.Write(ref _snapshot, value);
            SnapshotChanged?.Invoke(value);
        }
    }

    private static ProxyProfileSummary? Summary(ProfileItem? profile) => profile is null ? null :
        new(profile.IndexId, string.IsNullOrWhiteSpace(profile.Remarks) ? profile.Address : profile.Remarks, profile.Address);
}
