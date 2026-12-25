namespace GeoMap.App.Views
{
    using System.Collections.Generic;
    using System.Globalization;
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The control measurement page. The route may name the known point: "check?point=12".</summary>
    public partial class CheckPage : ContentPage, IQueryAttributable
    {
        private readonly CheckViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public CheckPage(CheckViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Chooses the point named in the route.</summary>
        /// <param name="query">The route's parameters.</param>
        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            if (query.TryGetValue("point", out var value) && long.TryParse(value as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                viewModel.Select(id);
            }
        }

        /// <summary>Stops following the receiver.</summary>
        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            viewModel.Detach();
        }
    }
}
