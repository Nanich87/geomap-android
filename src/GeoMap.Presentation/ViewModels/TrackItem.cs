namespace GeoMap.Presentation.ViewModels
{
    using CommunityToolkit.Mvvm.ComponentModel;
    using GeoMap.Presentation.Services;

    /// <summary>One row of the tracks page: a saved track, its length and whether it is on the map.</summary>
    public sealed partial class TrackItem : ObservableObject
    {
        /// <summary>Creates the row; the details show only the size until the file is read.</summary>
        /// <param name="info">The saved track.</param>
        /// <param name="details">The second line.</param>
        /// <param name="isShown">Whether the track is on the map.</param>
        public TrackItem(TrackInfo info, string details, bool isShown)
        {
            Info = info;
            Details = details;
            IsShown = isShown;
        }

        /// <summary>The saved track.</summary>
        public TrackInfo Info { get; }

        /// <summary>The name, from the start time.</summary>
        public string Name => Info.Name;

        /// <summary>The length, points and size.</summary>
        [ObservableProperty]
        public partial string Details { get; set; }

        /// <summary>Whether the track is on the map.</summary>
        [ObservableProperty]
        public partial bool IsShown { get; set; }
    }
}
