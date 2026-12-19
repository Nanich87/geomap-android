using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class ReceiverPage : ContentPage
{
    private readonly ReceiverViewModel _viewModel;

    public ReceiverPage(ReceiverViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_viewModel.IsConnected && _viewModel.Devices.Count == 0)
            _viewModel.RefreshCommand.Execute(null);
    }
}
