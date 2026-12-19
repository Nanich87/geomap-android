namespace GeoMap.Core.Ntrip
{
    /// <summary>Reference station position from message 1005 or 1006 (antenna reference point, ECEF).</summary>
    /// <param name="StationId">The reference station ID.</param>
    /// <param name="X">The ECEF X, metres.</param>
    /// <param name="Y">The ECEF Y, metres.</param>
    /// <param name="Z">The ECEF Z, metres.</param>
    /// <param name="AntennaHeight">The antenna height, metres (message 1006 only).</param>
    public sealed record RtcmStation(int StationId, double X, double Y, double Z, double? AntennaHeight)
    {
        /// <summary>The station position as latitude, longitude (degrees) and ellipsoidal height (m).</summary>
        public (double Latitude, double Longitude, double Height) Geodetic => Rtcm3.EcefToGeodetic(X, Y, Z);
    }
}
