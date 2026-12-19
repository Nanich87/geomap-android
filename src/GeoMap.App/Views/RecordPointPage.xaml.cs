using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class RecordPointPage : ContentPage
{
    private readonly RecordPointViewModel _viewModel;

    public RecordPointPage(RecordPointViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.CloseRequested += async (_, _) => await Navigation.PopModalAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.Detach();
    }
}
