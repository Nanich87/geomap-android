namespace GeoMap.Core.Gnss.Messages
{
    /// <summary>A decoded NMEA message.</summary>
    /// <param name="Talker">The talker ID, e.g. "GN" or "GP".</param>
    public abstract record NmeaMessage(string Talker);
}
