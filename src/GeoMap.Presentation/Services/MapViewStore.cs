namespace GeoMap.Presentation.Services
{
    using System;

    /// <summary>Remembers what the map shows, so the app starts where it was left.</summary>
    public sealed class MapViewStore
    {
        private const string LatitudeKey = "map.latitude";
        private const string LongitudeKey = "map.longitude";
        private const string ResolutionKey = "map.resolution";
        private const string FollowKey = "map.follow";
        private const string CentredKey = "map.hasCentred";

        // Web Mercator ends here.
        private const double MaxLatitude = 85.06;

        private readonly ISettings settings;
        private MapView? last;

        /// <summary>Creates the store.</summary>
        /// <param name="settings">Keeps the view between starts.</param>
        public MapViewStore(ISettings settings)
        {
            this.settings = settings;
        }

        /// <summary>The view of the last run.</summary>
        /// <returns>The view, or null on the first start or when the stored one makes no sense.</returns>
        public MapView? Load()
        {
            var view = new MapView(
                settings.Get(LatitudeKey, double.NaN),
                settings.Get(LongitudeKey, double.NaN),
                settings.Get(ResolutionKey, double.NaN),
                settings.Get(FollowKey, true),
                settings.Get(CentredKey, false));
            last = IsValid(view) ? view : null;
            return last;
        }

        /// <summary>Stores the view, unless it is less than a pixel from the stored one (a receiver standing still).</summary>
        /// <param name="view">What the map shows.</param>
        public void Save(MapView view)
        {
            if (!IsValid(view) || (last is not null && IsSame(last, view)))
            {
                return;
            }

            settings.Set(LatitudeKey, view.Latitude);
            settings.Set(LongitudeKey, view.Longitude);
            settings.Set(ResolutionKey, view.Resolution);
            settings.Set(FollowKey, view.IsFollowing);
            settings.Set(CentredKey, view.HasCentred);
            last = view;
        }

        /// <summary>Whether the map can show the view.</summary>
        /// <param name="view">The view.</param>
        /// <returns>True for a centre inside the map and a positive zoom.</returns>
        private static bool IsValid(MapView view)
        {
            return Math.Abs(view.Latitude) <= MaxLatitude
                && Math.Abs(view.Longitude) <= 180
                && view.Resolution > 0
                && double.IsFinite(view.Resolution);
        }

        /// <summary>Whether two views look the same on the screen.</summary>
        /// <param name="a">One view.</param>
        /// <param name="b">The other view.</param>
        /// <returns>True when they differ by less than a pixel.</returns>
        private static bool IsSame(MapView a, MapView b)
        {
            const double MetresPerDegree = 111_320;
            var pixel = b.Resolution / MetresPerDegree;
            return a.IsFollowing == b.IsFollowing
                && a.HasCentred == b.HasCentred
                && Math.Abs(a.Resolution - b.Resolution) < b.Resolution * 0.001
                && Math.Abs(a.Latitude - b.Latitude) < pixel
                && Math.Abs(a.Longitude - b.Longitude) < pixel;
        }
    }
}
