namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using GeoMap.Core.Ntrip;

    /// <summary>
    /// What the NTRIP page shows: state, error, data rate, correction age, base station and baseline.
    /// </summary>
    /// <param name="State">The client's state.</param>
    /// <param name="Error">The last error, if any.</param>
    /// <param name="Bytes">The bytes received.</param>
    /// <param name="BytesPerSecond">The data rate.</param>
    /// <param name="SecondsSinceData">The time since the last data, if any came.</param>
    /// <param name="Messages">The RTCM message types and their counts.</param>
    /// <param name="Station">The reference station, once 1005/1006 arrived.</param>
    /// <param name="BaselineKm">The distance from the station to the receiver, km.</param>
    /// <param name="CrcErrors">The frames with a wrong CRC.</param>
    /// <param name="Reconnects">How many times the connection was opened again.</param>
    /// <param name="LastGgaSentAt">When the last GGA was sent to the caster.</param>
    public sealed record NtripStats(
        NtripState State,
        string? Error,
        long Bytes,
        double BytesPerSecond,
        double? SecondsSinceData,
        IReadOnlyList<(int Type, int Count)> Messages,
        RtcmStation? Station,
        double? BaselineKm,
        long CrcErrors,
        int Reconnects,
        DateTimeOffset? LastGgaSentAt);
}
