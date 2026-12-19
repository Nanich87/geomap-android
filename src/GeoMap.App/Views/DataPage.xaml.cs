using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class DataPage : ContentPage
{
    public DataPage(DataViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
