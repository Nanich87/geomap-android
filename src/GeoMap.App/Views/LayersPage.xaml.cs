using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class LayersPage : ContentPage
{
    private readonly LayersViewModel _viewModel;

    public LayersPage(LayersViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.RefreshCacheInfo();
    }
}
