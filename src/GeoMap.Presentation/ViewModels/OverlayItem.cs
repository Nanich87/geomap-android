namespace GeoMap.Presentation.ViewModels
{
    using System;
    using CommunityToolkit.Mvvm.ComponentModel;
    using GeoMap.Presentation.Services;

    /// <summary>One row of the layer list.</summary>
    /// <param name="overlay">The layer.</param>
    /// <param name="status">Its status line.</param>
    /// <param name="isFirst">Whether it is the top layer.</param>
    /// <param name="isLast">Whether it is the bottom layer.</param>
    public sealed partial class OverlayItem(MapOverlay overlay, string status, bool isFirst, bool isLast) : ObservableObject
    {
        /// <summary>Whether the layer is shown on the map.</summary>
        [ObservableProperty]
        public partial bool Visible { get; set; } = overlay.Visible;

        /// <summary>The layer shown.</summary>
        public MapOverlay Overlay { get; } = overlay;

        /// <summary>The layer's title.</summary>
        public string Title => Overlay.Title;

        /// <summary>The layer type, service and status line.</summary>
        public string Details => (Overlay.IsMbTiles ? $"MBTiles · {Overlay.ServiceTitle}" : $"{(Overlay.IsWms ? "WMS" : "WFS")} · {Overlay.ServiceTitle}") +
                                 (status.Length > 0 ? $"{Environment.NewLine}{status}" : string.Empty);

        /// <summary>Whether the layer can go one place up (it is not on top).</summary>
        public bool CanMoveUp => !isLast;

        /// <summary>Whether the layer can go one place down (it is not lowest).</summary>
        public bool CanMoveDown => !isFirst;
    }
}
