namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The page with the saved GPX tracks: show on the map, share, delete.</summary>
    public partial class TracksPage : ContentPage
    {
        private readonly TrackViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The track button's view model, which holds the saved tracks.</param>
        public TracksPage(TrackViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Lists the saved tracks again, so a track just stopped is there.</summary>
        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await viewModel.RefreshSavedTracksAsync();
        }
    }
}
