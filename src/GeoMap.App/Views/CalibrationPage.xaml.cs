using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class CalibrationPage : ContentPage
{
    private readonly CalibrationViewModel _viewModel;

    public CalibrationPage(CalibrationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    private void OnSystemNameUnfocused(object? sender, FocusEventArgs e) =>
        _viewModel.SaveSystemNameCommand.Execute(null);
}
