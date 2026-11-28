#nullable enable

using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views.Cfst;

public partial class NodesPageView : ReactiveUserControl<NodesPageViewModel>
{
    public NodesPageView()
    {
        InitializeComponent();

        txtQuickSearch.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Return)
            {
                ViewModel?.ProfilesVm.RefreshServers();
            }
        };
    }

    public void FocusSearchBox()
    {
        txtQuickSearch.Focus();
        txtQuickSearch.SelectAll();
    }
}
