namespace GeoMap.App.Views
{
    using System;
    using GeoMap.Presentation.Services;
    using Mapsui;
    using Mapsui.Projections;

    /// <summary>The map page's view: restored at the start and stored after it changes.</summary>
    public partial class MapPage
    {
        // Moving the map changes the view many times a second.
        private static readonly TimeSpan SaveViewAfter = TimeSpan.FromSeconds(1);

        private bool isViewSavePending;

        /// <summary>Shows what the map showed when the app was last used; all of Bulgaria on the first start.</summary>
        private void RestoreView()
        {
            var view = views.Load() ?? new MapView(42.7, 25.5, InitialResolution, true, false);
            follow = view.IsFollowing;
            hasCentredOnce = view.HasCentred;
            var (x, y) = SphericalMercator.FromLonLat(view.Longitude, view.Latitude);
            mapControl.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), view.Resolution);
        }

        /// <summary>Stores the view in a moment; the changes until then are stored together.</summary>
        private void ScheduleViewSave()
        {
            if (isViewSavePending)
            {
                return;
            }

            isViewSavePending = true;
            Dispatcher.DispatchDelayed(SaveViewAfter, SaveView);
        }

        /// <summary>Stores what the map shows now.</summary>
        private void SaveView()
        {
            isViewSavePending = false;
            var v = mapControl.Map.Navigator.Viewport;

            // No size yet: the map has not been laid out and does not show the restored view.
            if (v.Width <= 0 || v.Height <= 0)
            {
                return;
            }

            var (lon, lat) = SphericalMercator.ToLonLat(v.CenterX, v.CenterY);
            views.Save(new MapView(lat, lon, v.Resolution, follow, hasCentredOnce));
        }
    }
}
