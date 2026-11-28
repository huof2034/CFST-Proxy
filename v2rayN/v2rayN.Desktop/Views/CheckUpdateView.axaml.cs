using ServiceLib.Cfst;

namespace v2rayN.Desktop.Views;

public partial class CheckUpdateView : ReactiveUserControl<CheckUpdateViewModel>
{
    public CheckUpdateView()
    {
        InitializeComponent();

        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(v => v.ViewModel)
                .Where(vm => vm is not null)
                .Subscribe(vm =>
                {
                    if (vm is null)
                    {
                        return;
                    }
                    if (CfstDesktopRuntime.IsEnabled)
                    {
                        var appRow = vm.CheckUpdateModels.FirstOrDefault(m => m.CoreType == ECoreType.v2rayN);
                        if (appRow is not null)
                        {
                            appRow.IsSelected = false;
                            appRow.Remarks = "已由 CFST Proxy 隔离原版应用更新";
                        }

                        var filtered = vm.CheckUpdateModels.Where(m => m.CoreType != ECoreType.v2rayN).ToList();
                        lstCheckUpdates.ItemsSource = filtered;
                    }
                    else
                    {
                        lstCheckUpdates.ItemsSource = vm.CheckUpdateModels;
                    }
                })
                .DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.EnableUpdateViaProxy, v => v.togEnableUpdateViaProxy.IsChecked).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckOnlyCmd, v => v.btnCheckOnly).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CheckUpdateCmd, v => v.btnCheckUpdate).DisposeWith(disposables);
        });
    }
}
