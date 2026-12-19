using GeoMap.Core.Gnss.Messages;

namespace GeoMap.Core.Gnss;

/// <summary>
/// Combines NMEA messages into a <see cref="GnssSnapshot"/>.
/// GGA closes an epoch: <see cref="Apply"/> returns true for it, and the caller publishes the snapshot.
/// </summary>
public sealed class GnssStateTracker
{
    private const double KnotsToMetresPerSecond = 1852.0 / 3600.0;

    // Satellites in view, by talker and signal. NMEA 4.10+ repeats a GSV set for each signal
    // (e.g. L1 and L5), so the same satellites are counted once per talker: the largest signal set.
    private readonly Dictionary<(string Talker, string? Signal), int> _inView = new();
    private readonly TimeProvider _time;
    private GnssSnapshot _current = GnssSnapshot.Empty;
    private DateOnly? _lastDate;

    public GnssStateTracker(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
    }

    public GnssSnapshot Current => _current;

    public bool Apply(NmeaMessage message)
    {
        switch (message)
        {
            case GgaMessage gga:
                _current = _current with
                {
                    ReceivedAt = _time.GetUtcNow(),
                    UtcDateTime = Combine(_lastDate, gga.UtcTime),
                    Quality = gga.Quality,
                    Latitude = gga.Latitude,
                    Longitude = gga.Longitude,
                    AltitudeMsl = gga.AltitudeMsl,
                    GeoidSeparation = gga.GeoidSeparation,
                    SatellitesUsed = gga.SatellitesUsed,
                    Hdop = gga.Hdop ?? _current.Hdop,
                    CorrectionAge = gga.DifferentialAge,
                    ReferenceStationId = gga.ReferenceStationId,
                    SatellitesInView = _inView.Count == 0
                        ? _current.SatellitesInView
                        : _inView.GroupBy(kv => kv.Key.Talker).Sum(g => g.Max(kv => kv.Value)),
                };
                return true;

            case RmcMessage rmc:
                _lastDate = rmc.UtcDate ?? _lastDate;
                _current = _current with
                {
                    SpeedMetresPerSecond = rmc.SpeedKnots * KnotsToMetresPerSecond,
                    CourseDegrees = rmc.CourseDegrees,
                };
                return false;

            case GsaMessage gsa:
                _current = _current with
                {
                    Pdop = gsa.Pdop ?? _current.Pdop,
                    Vdop = gsa.Vdop ?? _current.Vdop,
                };
                return false;

            case GsvMessage gsv:
                _inView[(gsv.Talker, gsv.SignalId)] = gsv.SatellitesInView;
                return false;

            case GstMessage gst:
                _current = _current with
                {
                    HorizontalAccuracy = gst.LatitudeSigma is { } lat && gst.LongitudeSigma is { } lon
                        ? Math.Sqrt(lat * lat + lon * lon)
                        : null,
                    VerticalAccuracy = gst.AltitudeSigma,
                };
                return false;

            case HdtMessage hdt:
                _current = _current with { HeadingDegrees = hdt.HeadingDegrees };
                return false;

            default:
                return false;
        }
    }

    public void Reset()
    {
        _inView.Clear();
        _lastDate = null;
        _current = GnssSnapshot.Empty;
    }

    private static DateTime? Combine(DateOnly? date, TimeOnly? time) =>
        date is { } d && time is { } t ? d.ToDateTime(t, DateTimeKind.Utc) : null;
}
