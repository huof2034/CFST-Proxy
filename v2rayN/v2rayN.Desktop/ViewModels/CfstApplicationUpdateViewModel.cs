#nullable enable

using ServiceLib.Cfst;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.ViewModels;

public partial class CfstApplicationUpdateViewModel : MyReactiveObject
{
    private CfstApplicationRelease? _available;

    public string InstalledVersion => $"v{CfstApplicationUpdater.CurrentVersion.ToString(3)}";
    [Reactive] public partial string StatusText { get; set; }
    [Reactive] public partial bool IsBusy { get; set; }
    [Reactive] public partial bool CanInstall { get; set; }
    [Reactive] public partial double DownloadPercent { get; set; }
    [Reactive] public partial bool IsDownloading { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> CheckCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> InstallCmd { get; }

    public CfstApplicationUpdateViewModel()
    {
        StatusText = "可以检查 GitHub 上的 CFST Proxy 新版本。";
        try
        {
            if (CfstApplicationUpdater.ReadLastResult() is { } lastResult)
            {
                StatusText = lastResult;
                CfstApplicationUpdater.ClearLastResult();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }

        CheckCmd = ReactiveCommand.CreateFromTask(CheckAsync, this.WhenAnyValue(model => model.IsBusy).Select(busy => !busy));
        InstallCmd = ReactiveCommand.CreateFromTask(InstallAsync,
            this.WhenAnyValue(model => model.IsBusy, model => model.CanInstall, (busy, available) => !busy && available));
    }

    private async Task CheckAsync()
    {
        IsBusy = true;
        StatusText = "正在检查 GitHub 发布版本…";
        CanInstall = false;
        _available = null;
        try
        {
            _available = await CfstApplicationUpdater.CheckAsync();
            CanInstall = _available is not null;
            StatusText = _available is null
                ? "当前已是最新版本。"
                : $"发现 v{_available.Version.ToString(3)}，下载大小 {_available.Size / (1024d * 1024):F1} MiB。";
        }
        catch (HttpRequestException exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            StatusText = "GitHub 暂未发布可检查的版本。";
        }
        catch (Exception exception)
        {
            Logging.SaveLog("CFST application update check failed", exception);
            StatusText = "检查更新失败。请确认可以访问 GitHub 后重试。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task InstallAsync()
    {
        if (_available is not { } release || IsBusy)
            return;
        if (await UI.ShowYesNo($"下载并安装 CFST Proxy v{release.Version.ToString(3)}？下载完成后应用会自动重启。") != ButtonResult.Yes)
            return;

        IsBusy = true;
        IsDownloading = true;
        DownloadPercent = 0;
        StatusText = "正在下载并校验更新…";
        try
        {
            var progress = new Progress<double>(value => DownloadPercent = value * 100);
            await CfstApplicationUpdater.DownloadAndStartHelperAsync(release, progress);
            StatusText = "校验通过，正在重启…";
            await AppManager.Instance.AppExitAsync(true);
        }
        catch (Exception exception)
        {
            Logging.SaveLog("CFST application update download failed", exception);
            StatusText = "更新未安装。请检查 GitHub 连接、磁盘空间及便携目录的写入权限后重试。";
        }
        finally
        {
            IsDownloading = false;
            IsBusy = false;
        }
    }
}
