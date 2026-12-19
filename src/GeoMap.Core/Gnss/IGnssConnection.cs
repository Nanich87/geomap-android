namespace GeoMap.Core.Gnss;

/// <summary>
/// An open link to a receiver: Bluetooth SPP now, maybe USB or TCP later.
/// <see cref="Input"/> carries NMEA from the receiver; <see cref="Output"/> takes RTCM corrections and commands.
/// Disposing it closes the link, which also ends a pending read.
/// </summary>
public interface IGnssConnection : IAsyncDisposable
{
    string Name { get; }
    Stream Input { get; }
    Stream Output { get; }
}
