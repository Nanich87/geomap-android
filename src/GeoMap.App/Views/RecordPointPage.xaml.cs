namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The sheet for recording a point.</summary>
    public partial class RecordPointPage : ContentPage
    {
        private readonly RecordPointViewModel viewModel;

        /// <summary>Creates the sheet and closes it when the view model asks.</summary>
        /// <param name="viewModel">The sheet's view model.</param>
        public RecordPointPage(RecordPointViewModel viewModel)
        {
            InitializeComponent();
            _ = new StatusBarIcons(this);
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
