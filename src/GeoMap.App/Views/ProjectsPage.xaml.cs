namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The projects page.</summary>
    public partial class ProjectsPage : ContentPage
    {
        private readonly ProjectsViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public ProjectsPage(ProjectsViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Lists the projects again.</summary>
        protected override void OnAppearing()
        {
            base.OnAppearing();
            viewModel.Refresh();
        }
    }
}
