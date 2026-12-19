using GeoMap.App.ViewModels;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Views
{
    /// <summary>The projects page.</summary>
    public partial class ProjectsPage : ContentPage
    {
        private readonly ProjectsViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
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
