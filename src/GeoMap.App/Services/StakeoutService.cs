using GeoMap.Core.Coordinates;
using GeoMap.Core.Gnss;
using GeoMap.Core.Stakeout;
using GeoMap.Core.Survey;

namespace GeoMap.App.Services;

/// <summary>
/// A stakeout target, kept in grid (CCS2005) terms plus whatever heights are known for it.
/// <see cref="LocalH"/> is set when the target was typed in the calibrated local system.
/// </summary>
public sealed record StakeTarget(string Name, double GridX, double GridY, double? EllipsoidalH, double? ReceiverH, double? LocalH);

public enum HeadingSource
{
    None,
    DualAntenna,
    Course,
    Compass,
}

public sealed record StakeoutState(
    StakeoutSolution Solution,
    bool InLocalSystem,
    HeadingSource HeadingSource,
    GnssSnapshot Snapshot,
    double CurrentGridX,
    double CurrentGridY);

/// <summary>
/// Current stakeout target and the live solution towards it. Works in the local system when a calibration is
/// applied, otherwise in CCS2005. Heights are ground heights (antenna height removed).
/// </summary>
public sealed class StakeoutService
{
    /// <summary>Below this speed the GNSS course is noise.</summary>
    private const double MinSpeedForCourse = 0.5;

    private readonly GnssService _gnss;
    private readonly CalibrationService _calibration;

    public StakeoutService(GnssService gnss, CalibrationService calibration)
    {
        _gnss = gnss;
        _calibration = calibration;
        _gnss.SnapshotUpdated += (_, s) => MainThread.BeginInvokeOnMainThread(() => Recompute(s));
        _calibration.Changed += (_, _) => Recompute(_gnss.Snapshot);
    }

    public StakeTarget? Target { get; private set; }
    public StakeoutState? State { get; private set; }

    /// <summary>Phone compass heading (magnetic, degrees), set by the stakeout page while it is visible.</summary>
    public double? CompassHeading { get; set; }

    /// <summary>Magnetic declination in Bulgaria, about 5.5° east (2026). Only used for the compass hint.</summary>
    public double MagneticDeclination { get; set; } = 5.5;

    public double AntennaHeight => Preferences.Default.Get("record.antennaHeight", 1.8);

    public event EventHandler? TargetChanged;
    public event EventHandler? StateChanged;

    public void SetTarget(SurveyPoint p) =>
        SetTarget(new StakeTarget(p.Name, p.X, p.Y, p.EllipsoidalHeight, p.H, null));

    /// <summary>A typed target. In the local system it is converted to grid with the inverse calibration.</summary>
    public void SetTarget(string name, double x, double y, double? h, bool local)
    {
        if (local && _calibration.Result is { HasHorizontal: true } r && _calibration.IsApplied)
        {
            var (gx, gy) = r.InverseHorizontal(x, y);
            SetTarget(new StakeTarget(name, gx, gy, null, null, h));
        }
        else
        {
            SetTarget(new StakeTarget(name, x, y, null, h, null));
        }
    }

    public void SetTarget(StakeTarget? target)
    {
        Target = target;
        TargetChanged?.Invoke(this, EventArgs.Empty);
        Recompute(_gnss.Snapshot);
    }

    public void Clear() => SetTarget((StakeTarget?)null);

    private void Recompute(GnssSnapshot s)
    {
        if (Target is not { } t || !s.HasPosition)
        {
            State = null;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var (gx, gy) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
        var groundEll = s.EllipsoidalHeight - AntennaHeight;
        var groundMsl = s.AltitudeMsl - AntennaHeight;

        // Working plane: local when a horizontal calibration is applied.
        var local = _calibration.ToLocal(gx, gy) is not null;
        var (cx, cy) = local ? _calibration.ToLocal(gx, gy)!.Value : (gx, gy);
        var (tx, ty) = local ? _calibration.ToLocal(t.GridX, t.GridY)!.Value : (t.GridX, t.GridY);

        // Heights in one consistent model: calibrated local heights if available, else receiver (MSL) heights.
        double? currentH, targetH;
        if (groundEll is { } ge && _calibration.ToLocalHeight(gx, gy, ge) is { } lh)
        {
            currentH = lh;
            targetH = t.LocalH ?? (t.EllipsoidalH is { } te ? _calibration.ToLocalHeight(t.GridX, t.GridY, te) : null);
        }
        else
        {
            currentH = groundMsl;
            targetH = t.ReceiverH;
        }

        // Heading: dual antenna, else GNSS course when moving, else the phone compass. All turned into the working plane.
        double? trueHeading = null;
        var source = HeadingSource.None;
        if (s.HeadingDegrees is { } hdt)
        {
            trueHeading = hdt;
            source = HeadingSource.DualAntenna;
        }
        else if (s.CourseDegrees is { } cog && s.SpeedMetresPerSecond >= MinSpeedForCourse)
        {
            trueHeading = cog;
            source = HeadingSource.Course;
        }
        else if (CompassHeading is { } mag)
        {
            trueHeading = mag + MagneticDeclination;
            source = HeadingSource.Compass;
        }

        double? heading = null;
        if (trueHeading is { } th)
        {
            var grid = th + Ccs2005.TrueNorthGridAzimuth(s.Latitude!.Value, s.Longitude!.Value);
            if (local && _calibration.Result is { } r)
                grid += r.Rotation * 180 / Math.PI;
            heading = StakeoutMath.Normalize360(grid);
        }

        State = new StakeoutState(StakeoutMath.Solve(cx, cy, currentH, tx, ty, targetH, heading), local, source, s, gx, gy);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
