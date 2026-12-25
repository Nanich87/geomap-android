namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Gnss.Messages;

    /// <summary>
    /// Combines NMEA messages into a <see cref="GnssSnapshot"/>.
    /// GGA closes an epoch: <see cref="Apply"/> returns true for it, and the caller publishes the snapshot.
    /// </summary>
    public sealed class GnssStateTracker
    {
        private const double KnotsToMetresPerSecond = 1852.0 / 3600.0;

        // Satellites in view, by talker and signal. NMEA 4.10+ repeats a GSV set for each signal
        // (e.g. L1 and L5), so the same satellites are counted once per talker: the largest signal set.
        private readonly Dictionary<(string Talker, string? Signal), int> inView = new();
        private readonly TimeProvider time;
        private readonly SatelliteTracker satellites;
        private GnssSnapshot current = GnssSnapshot.Empty;
        private DateOnly? lastDate;

        /// <summary>Creates an empty state; <paramref name="time"/> stamps the epochs (a fake one in tests).</summary>
        /// <param name="time">The clock; the system clock when null.</param>
        public GnssStateTracker(TimeProvider? time = null)
        {
            this.time = time ?? TimeProvider.System;
            satellites = new SatelliteTracker(this.time);
        }

        /// <summary>The state after the last applied message.</summary>
        public GnssSnapshot Current => current;

        /// <summary>Merges one message into the state. Returns true when it completes an epoch (a GGA).</summary>
        /// <param name="message">The decoded message.</param>
        /// <returns>True after a GGA.</returns>
        public bool Apply(NmeaMessage message)
        {
            switch (message)
            {
                case GgaMessage gga:
                {
                    current = current with
                    {
                        ReceivedAt = time.GetUtcNow(),
                        UtcDateTime = Combine(lastDate, gga.UtcTime),
                        Quality = gga.Quality,
                        Latitude = gga.Latitude,
                        Longitude = gga.Longitude,
                        AltitudeMsl = gga.AltitudeMsl,
                        GeoidSeparation = gga.GeoidSeparation,
                        SatellitesUsed = gga.SatellitesUsed,
                        Hdop = gga.Hdop ?? current.Hdop,
                        CorrectionAge = gga.DifferentialAge,
                        ReferenceStationId = gga.ReferenceStationId,
                        SatellitesInView = inView.Count == 0
                            ? current.SatellitesInView
                            : inView.GroupBy(kv => kv.Key.Talker).Sum(g => g.Max(kv => kv.Value)),
                        Satellites = satellites.CompleteEpoch(),
                    };
                    return true;
                }

                case RmcMessage rmc:
                {
                    lastDate = rmc.UtcDate ?? lastDate;
                    current = current with
                    {
                        SpeedMetresPerSecond = rmc.SpeedKnots * KnotsToMetresPerSecond,
                        CourseDegrees = rmc.CourseDegrees,
                    };
                    return false;
                }

                case GsaMessage gsa:
                {
                    satellites.Apply(gsa);
                    current = current with
                    {
                        Pdop = gsa.Pdop ?? current.Pdop,
                        Vdop = gsa.Vdop ?? current.Vdop,
                    };
                    return false;
                }

                case GsvMessage gsv:
                {
                    satellites.Apply(gsv);
                    inView[(gsv.Talker, gsv.SignalId)] = gsv.SatellitesInView;
                    return false;
                }

                case GstMessage gst:
                {
                    current = current with
                    {
                        HorizontalAccuracy = gst.LatitudeSigma is double lat && gst.LongitudeSigma is double lon
                            ? Math.Sqrt((lat * lat) + (lon * lon))
                            : null,
                        VerticalAccuracy = gst.AltitudeSigma,
                    };
                    return false;
                }

                case HdtMessage hdt:
                {
                    current = current with { HeadingDegrees = hdt.HeadingDegrees };
                    return false;
                }

                default:
                {
                    return false;
                }
            }
        }

        /// <summary>Forgets everything, e.g. after a reconnect.</summary>
        public void Reset()
        {
            inView.Clear();
            satellites.Reset();
            lastDate = null;
            current = GnssSnapshot.Empty;
        }

        /// <summary>A UTC date and time from RMC's date and a time of day, when both are known.</summary>
        /// <param name="date">The date from the last RMC, if any.</param>
        /// <param name="time">The time of day, if any.</param>
        /// <returns>The UTC date and time, or null.</returns>
        private static DateTime? Combine(DateOnly? date, TimeOnly? time)
        {
            return date is DateOnly d && time is TimeOnly t ? d.ToDateTime(t, DateTimeKind.Utc) : null;
        }
    }
}
