namespace GeoMap.Core.Gnss
{
    using System;
    using System.IO;

    /// <summary>
    /// An open link to a receiver: Bluetooth SPP, USB, TCP or the phone's own chip.
    /// <see cref="Input"/> carries NMEA from the receiver; <see cref="Output"/> takes RTCM corrections and commands.
    /// Disposing it closes the link, which also ends a pending read.
    /// </summary>
    public interface IGnssConnection : IAsyncDisposable
    {
        /// <summary>The receiver's name, e.g. its Bluetooth name.</summary>
        public string Name { get; }

        /// <summary>Bytes from the receiver: NMEA, and UBX or other binary answers.</summary>
        public Stream Input { get; }

        /// <summary>Bytes to the receiver: RTCM corrections and configuration commands.</summary>
        public Stream Output { get; }
    }
}
