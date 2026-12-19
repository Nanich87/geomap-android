using GeoMap.Core.Coordinates;
using GeoMap.Core.Gnss;

namespace GeoMap.Core.Survey;

/// <summary>Which epochs a measurement accepts.</summary>
public enum MinimumFix
{
    Any,
    Dgps,
    RtkFloat,
    RtkFixed,
}

public sealed record RecordingOptions
{
    /// <summary>Accepted epochs to average. 1 records a single epoch.</summary>
    public int Epochs { get; init; } = 5;
    public MinimumFix MinimumFix { get; init; } = MinimumFix.RtkFixed;

    /// <summary>Reject epochs with a larger GST horizontal accuracy (metres). Null: no limit.</summary>
    public double? MaxHorizontalAccuracy { get; init; }

    /// <summary>Antenna height above the mark, metres (to the antenna reference point / phase centre).</summary>
    public double AntennaHeight { get; init; }
}

public enum EpochResult
{
    Accepted,
    RejectedNoPosition,
    RejectedFix,
    RejectedAccuracy,
}

/// <summary>
/// Collects epochs for one point and averages them. Feed it every epoch; it accepts or rejects each one.
/// Averaging is done in CCS2005 metres so the standard deviations are in metres.
/// </summary>
public sealed class PointAverager
{
    private readonly RecordingOptions _options;
    private readonly List<Sample> _samples = [];
    private FixQuality _worst = FixQuality.RtkFixed;

    public PointAverager(RecordingOptions options)
    {
        if (options.Epochs < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "At least one epoch is needed.");
        _options = options;
    }

    public int Accepted => _samples.Count;
    public int Rejected { get; private set; }
    public bool IsComplete => _samples.Count >= _options.Epochs;
    public RecordingOptions Options => _options;

    public EpochResult Add(GnssSnapshot s)
    {
        if (IsComplete)
            return EpochResult.Accepted;

        var result = Check(s);
        if (result != EpochResult.Accepted)
        {
            Rejected++;
            return result;
        }

        var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
        _samples.Add(new Sample(s, x, y));
        if (Rank(s.Quality) < Rank(_worst))
            _worst = s.Quality;
        return EpochResult.Accepted;
    }

    /// <summary>Standard deviations so far (metres), for live feedback. Null under two epochs.</summary>
    public (double X, double Y, double? H)? CurrentStdDev =>
        _samples.Count < 2
            ? null
            : (StdDev(_samples.Select(p => p.X)), StdDev(_samples.Select(p => p.Y)),
               HeightSamples() is { Count: >= 2 } h ? StdDev(h) : null);

    /// <summary>The averaged point. Needs at least one accepted epoch.</summary>
    public SurveyPoint Build(string name, string? code = null, string? description = null, string? receiver = null)
    {
        if (_samples.Count == 0)
            throw new InvalidOperationException("No accepted epochs.");

        var n = _samples.Count;
        var x = _samples.Average(p => p.X);
        var y = _samples.Average(p => p.Y);
        var (lat, lon) = Ccs2005.ToGeographic(x, y);

        var msl = HeightSamples();
        var ell = _samples.Where(p => p.Snapshot.EllipsoidalHeight is not null).Select(p => p.Snapshot.EllipsoidalHeight!.Value).ToList();

        return new SurveyPoint
        {
            Name = name,
            Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            X = x,
            Y = y,
            H = msl.Count > 0 ? msl.Average() - _options.AntennaHeight : null,
            Latitude = lat,
            Longitude = lon,
            EllipsoidalHeight = ell.Count > 0 ? ell.Average() - _options.AntennaHeight : null,
            AntennaHeight = _options.AntennaHeight,
            Quality = _worst,
            Satellites = AverageOrNull(_samples.Select(p => (double?)p.Snapshot.SatellitesUsed)) is { } sats ? (int)Math.Round(sats) : null,
            Hdop = AverageOrNull(_samples.Select(p => p.Snapshot.Hdop)),
            Pdop = AverageOrNull(_samples.Select(p => p.Snapshot.Pdop)),
            HorizontalAccuracy = AverageOrNull(_samples.Select(p => p.Snapshot.HorizontalAccuracy)),
            VerticalAccuracy = AverageOrNull(_samples.Select(p => p.Snapshot.VerticalAccuracy)),
            StdDevX = n >= 2 ? StdDev(_samples.Select(p => p.X)) : null,
            StdDevY = n >= 2 ? StdDev(_samples.Select(p => p.Y)) : null,
            StdDevH = msl.Count >= 2 ? StdDev(msl) : null,
            Epochs = n,
            StartedAt = _samples[0].Snapshot.ReceivedAt,
            EndedAt = _samples[^1].Snapshot.ReceivedAt,
            Receiver = receiver,
        };
    }

    private EpochResult Check(GnssSnapshot s)
    {
        if (!s.HasPosition)
            return EpochResult.RejectedNoPosition;

        var ok = _options.MinimumFix switch
        {
            MinimumFix.Any => true,
            MinimumFix.Dgps => s.Quality is FixQuality.Dgps or FixQuality.RtkFloat or FixQuality.RtkFixed,
            MinimumFix.RtkFloat => s.Quality.IsRtk(),
            MinimumFix.RtkFixed => s.Quality == FixQuality.RtkFixed,
            _ => false,
        };
        if (!ok)
            return EpochResult.RejectedFix;

        if (_options.MaxHorizontalAccuracy is { } max && s.HorizontalAccuracy is { } acc && acc > max)
            return EpochResult.RejectedAccuracy;

        return EpochResult.Accepted;
    }

    private List<double> HeightSamples() =>
        _samples.Where(p => p.Snapshot.AltitudeMsl is not null).Select(p => p.Snapshot.AltitudeMsl!.Value).ToList();

    /// <summary>Higher is better.</summary>
    private static int Rank(FixQuality q) => q switch
    {
        FixQuality.RtkFixed => 5,
        FixQuality.RtkFloat => 4,
        FixQuality.Dgps => 3,
        FixQuality.Autonomous or FixQuality.Pps => 2,
        _ => 1,
    };

    private static double? AverageOrNull(IEnumerable<double?> values)
    {
        var list = values.Where(v => v is not null).Select(v => v!.Value).ToList();
        return list.Count > 0 ? list.Average() : null;
    }

    /// <summary>Sample standard deviation (n − 1).</summary>
    private static double StdDev(IEnumerable<double> values)
    {
        var list = values as IList<double> ?? values.ToList();
        var mean = list.Average();
        var sum = list.Sum(v => (v - mean) * (v - mean));
        return Math.Sqrt(sum / (list.Count - 1));
    }

    private sealed record Sample(GnssSnapshot Snapshot, double X, double Y);
}
