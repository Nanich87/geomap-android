namespace GeoMap.App.Views
{
    using System.Linq;
    using GeoMap.App.Services;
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

        /// <summary>Puts the icons above the text when the longest button has no room for both side by side.</summary>
        /// <param name="width">The page's width.</param>
        /// <param name="height">The page's height.</param>
        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0)
            {
                return;
            }

            // "Калибрация" is 75 wide with normal text, its icon and padding 36; the button has 8/20 of the row.
            var hasRoom = (width - 40) * 0.4 >= (75 * ScreenText.Scale) + 36;
            var layout = hasRoom
                ? new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Left, 6)
                : new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Top, 2);
            foreach (var button in Actions.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Button>()))
            {
                button.ContentLayout = layout;
            }
        }
    }
}
