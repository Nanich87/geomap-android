using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class NtripPage : ContentPage
{
    private readonly NtripViewModel _viewModel;

    public NtripPage(NtripViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.OnAppearingAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }
}
