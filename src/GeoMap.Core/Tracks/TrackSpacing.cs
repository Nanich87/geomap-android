namespace GeoMap.Core.Tracks
{
    /// <summary>How often a track takes a point.</summary>
    public enum TrackSpacing
    {
        /// <summary>Every second.</summary>
        EverySecond,

        /// <summary>After moving 5 metres.</summary>
        Every5Metres,

        /// <summary>After moving 10 metres.</summary>
        Every10Metres,
    }
}
