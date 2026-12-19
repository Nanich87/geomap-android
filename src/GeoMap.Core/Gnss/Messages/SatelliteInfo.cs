namespace GeoMap.Core.Gnss.Messages
{
    /// <summary>One satellite reported in a GSV sentence.</summary>
    /// <param name="Id">The satellite ID.</param>
    /// <param name="ElevationDegrees">The elevation, degrees.</param>
    /// <param name="AzimuthDegrees">The azimuth, degrees from true north.</param>
    /// <param name="Snr">The signal-to-noise ratio, dB-Hz; null when not tracked.</param>
    public sealed record SatelliteInfo(int Id, int? ElevationDegrees, int? AzimuthDegrees, int? Snr);
}
