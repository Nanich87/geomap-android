using GeoMap.App.ViewModels;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Views
{
    /// <summary>The sheet for recording a point.</summary>
    public partial class RecordPointPage : ContentPage
    {
        private readonly RecordPointViewModel viewModel;

        /// <summary>Creates the sheet and closes it when the view model asks.</summary>
        public RecordPointPage(RecordPointViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
            this.viewModel.CloseRequested += async (_, _) => await Navigation.PopModalAsync();
        }

        /// <summary>Stops following the receiver.</summary>
        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            viewModel.Detach();
        }
    }
}
