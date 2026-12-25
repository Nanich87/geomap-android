namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Stakeout;
    using GeoMap.Core.Survey;

    /// <summary>
    /// Current stakeout target (a point, a line, or a station on a line) and the live solution towards it. Works in the
    /// local system when a calibration is applied, otherwise in CCS2005. Heights are ground heights (antenna height removed).
    /// </summary>
    public sealed class StakeoutService
    {
        /// <summary>Below this speed the GNSS course is noise.</summary>
        private const double MinSpeedForCourse = 0.5;

        private readonly GnssService gnss;
        private readonly CalibrationService calibration;
        private readonly ISettings settings;
        private readonly IUiThread uiThread;

        /// <summary>Creates the service; it recomputes on every epoch while there is a target.</summary>
        /// <param name="gnss">The receiver, for the current position.</param>
        /// <param name="calibration">The calibration, for local targets and values.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public StakeoutService(GnssService gnss, CalibrationService calibration, ISettings settings, IUiThread uiThread)
        {
            this.settings = settings;
            this.uiThread = uiThread;
            this.gnss = gnss;
            this.calibration = calibration;
            this.gnss.SnapshotUpdated += (_, s) => uiThread.Post(() => Recompute(s));
            this.calibration.Changed += (_, _) => Recompute(this.gnss.Snapshot);
        }

        /// <summary>Raised when the target changes.</summary>
        public event EventHandler? TargetChanged;

        /// <summary>Raised when the stakeout state changes (every epoch with a target).</summary>
        public event EventHandler? StateChanged;

        /// <summary>The point to stake out; null when none.</summary>
        public StakeTarget? Target { get; private set; }

        /// <summary>The line to stake out; null when none. A <see cref="Target"/> next to it is a station on it.</summary>
        public StakeLine? Line { get; private set; }

        /// <summary>Where to go now; null without a target or a position.</summary>
        public StakeoutState? State { get; private set; }

        /// <summary>Phone compass heading (magnetic, degrees), set by the stakeout page while it is visible.</summary>
        public double? CompassHeading { get; set; }

        /// <summary>Magnetic declination in Bulgaria, about 5.5° east (2026). Only used for the compass hint.</summary>
        public double MagneticDeclination { get; set; } = 5.5;

        /// <summary>The antenna height set on the recording screen, metres.</summary>
        public double AntennaHeight => settings.Get("record.antennaHeight", 1.8);

        /// <summary>Stakes out a project point.</summary>
        /// <param name="p">The point.</param>
        public void SetTarget(SurveyPoint p)
        {
            SetTarget(new StakeTarget(p.Name, p.X, p.Y, p.EllipsoidalHeight, p.H, null));
        }

        /// <summary>A typed target. In the local system it is converted to grid with the inverse calibration.</summary>
        /// <param name="name">The target's name.</param>
        /// <param name="x">The X.</param>
        /// <param name="y">The Y.</param>
        /// <param name="h">The height, if any.</param>
        /// <param name="local">Whether the values are in the local system rather than CCS2005.</param>
        public void SetTarget(string name, double x, double y, double? h, bool local)
        {
            if (local && calibration.Result is { HasHorizontal: true } r && calibration.IsApplied)
            {
                var (gx, gy) = r.InverseHorizontal(x, y);
                SetTarget(new StakeTarget(name, gx, gy, null, null, h));
            }
            else
            {
                SetTarget(new StakeTarget(name, x, y, null, h, null));
            }
        }

        /// <summary>Sets the target, or clears it with null. Any line is let go.</summary>
        /// <param name="target">The target, or null.</param>
        public void SetTarget(StakeTarget? target)
        {
            Line = null;
            Target = target;
            TargetChanged?.Invoke(this, EventArgs.Empty);
            Recompute(gnss.Snapshot);
        }

        /// <summary>Stakes out a project line or polygon boundary.</summary>
        /// <param name="feature">The line or polygon.</param>
        /// <param name="vertices">Its vertices, in order.</param>
        public void SetLine(SurveyFeature feature, IReadOnlyList<SurveyPoint> vertices)
        {
            var v = vertices.Select(p => new StakeTarget(p.Name, p.X, p.Y, p.EllipsoidalHeight, p.H, null)).ToList();
            SetLine(new StakeLine(feature.Name, v, feature.Kind == FeatureKind.Polygon));
        }

        /// <summary>Stakes out a line, or clears it with null. Any point target is let go.</summary>
        /// <param name="line">The line, or null.</param>
        public void SetLine(StakeLine? line)
        {
            Line = line;
            Target = null;
            TargetChanged?.Invoke(this, EventArgs.Empty);
            Recompute(gnss.Snapshot);
        }

        /// <summary>
        /// Stakes out the point at <paramref name="station"/> along the line, <paramref name="offset"/> metres to its
        /// right (negative: left), in the working system. The line stays, so its station and offset are still shown.
        /// </summary>
        /// <param name="station">The chainage, metres from the first vertex.</param>
        /// <param name="offset">The offset square to the line, metres.</param>
        /// <returns>False when there is no line or the station is off it.</returns>
        public bool SetStation(double station, double offset)
        {
            if (Line is not StakeLine line)
            {
                return false;
            }

            var local = calibration.IsApplied && calibration.Result?.HasHorizontal == true;
            var plane = line.Vertices.Select(v => Plane(v, local)).ToList();
            if (LineStakeoutMath.PointAt(Heights(plane, line, v => v.EllipsoidalH), line.Closed, station, offset) is not var (px, py, ell))
            {
                return false;
            }

            var receiverH = LineStakeoutMath.PointAt(Heights(plane, line, v => v.ReceiverH), line.Closed, station, offset)?.H;
            var localH = LineStakeoutMath.PointAt(Heights(plane, line, v => v.LocalH), line.Closed, station, offset)?.H;
            var (gx, gy) = local && calibration.Result is Core.Calibration.CalibrationResult r ? r.InverseHorizontal(px, py) : (px, py);

            var name = $"{line.Name} {LineStakeoutMath.FormatStation(station)}";
            if (Math.Abs(offset) > 1e-9)
            {
                name += $" {offset.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture)}";
            }

            Target = new StakeTarget(name, gx, gy, ell, receiverH, localH);
            TargetChanged?.Invoke(this, EventArgs.Empty);
            Recompute(gnss.Snapshot);
            return true;
        }

        /// <summary>Goes back from a station to the whole line.</summary>
        public void ClearStation()
        {
            if (Line is null || Target is null)
            {
                return;
            }

            Target = null;
            TargetChanged?.Invoke(this, EventArgs.Empty);
            Recompute(gnss.Snapshot);
        }

        /// <summary>Clears the target and the line.</summary>
        public void Clear()
        {
            SetTarget((StakeTarget?)null);
        }

        /// <summary>The plane vertices with one kind of their heights.</summary>
        /// <param name="plane">The vertices in the working plane.</param>
        /// <param name="line">The line, for its heights.</param>
        /// <param name="height">Picks the height of a vertex.</param>
        /// <returns>The vertices with heights.</returns>
        private static List<(double X, double Y, double? H)> Heights(List<(double X, double Y)> plane, StakeLine line, Func<StakeTarget, double?> height)
        {
            return plane.Select((p, i) => (p.X, p.Y, height(line.Vertices[i]))).ToList();
        }

        /// <summary>A grid point in the working plane: local when a horizontal calibration is applied.</summary>
        /// <param name="t">The point.</param>
        /// <param name="local">Whether the working plane is the local system.</param>
        /// <returns>The plane X and Y.</returns>
        private (double X, double Y) Plane(StakeTarget t, bool local)
        {
            return local ? calibration.ToLocal(t.GridX, t.GridY)!.Value : (t.GridX, t.GridY);
        }

        /// <summary>A target's height in the height model in use: calibrated local heights, or receiver (MSL) heights.</summary>
        /// <param name="t">The target.</param>
        /// <param name="localHeights">Whether calibrated local heights are in use.</param>
        /// <returns>The height, if known.</returns>
        private double? TargetHeight(StakeTarget t, bool localHeights)
        {
            if (!localHeights)
            {
                return t.ReceiverH;
            }

            return t.LocalH ?? (t.EllipsoidalH is double te ? calibration.ToLocalHeight(t.GridX, t.GridY, te) : null);
        }

        /// <summary>
        /// Computes where to go from the epoch <paramref name="s"/> and raises <see cref="StateChanged"/>.
        /// </summary>
        /// <param name="s">The latest epoch.</param>
        private void Recompute(GnssSnapshot s)
        {
            if ((Target is null && Line is null) || !s.HasPosition)
            {
                State = null;
                StateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            var (gx, gy) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
            var groundEll = s.EllipsoidalHeight - AntennaHeight;
            var groundMsl = s.AltitudeMsl - AntennaHeight;

            // Working plane: local when a horizontal calibration is applied.
            var local = calibration.ToLocal(gx, gy) is not null;
            var (cx, cy) = local ? calibration.ToLocal(gx, gy)!.Value : (gx, gy);

            // Heights in one consistent model: calibrated local heights if available, else receiver (MSL) heights.
            var localHeights = groundEll is double ge && calibration.ToLocalHeight(gx, gy, ge) is not null;
            var currentH = localHeights ? calibration.ToLocalHeight(gx, gy, groundEll!.Value) : groundMsl;

            // The line: station and offset; without a point target it leads to the nearest point on it.
            LineStakeoutSolution? onLine = null;
            if (Line is StakeLine line)
            {
                var plane = line.Vertices.Select(v => Plane(v, local)).ToList();
                onLine = LineStakeoutMath.Solve(cx, cy, Heights(plane, line, v => TargetHeight(v, localHeights)), line.Closed);
            }

            double tx, ty;
            double? targetH;
            if (Target is StakeTarget t)
            {
                (tx, ty) = Plane(t, local);
                targetH = TargetHeight(t, localHeights);
            }
            else if (onLine is LineStakeoutSolution ls)
            {
                (tx, ty, targetH) = (ls.NearestX, ls.NearestY, ls.DesignH);
            }
            else
            {
                State = null;
                StateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            // Heading: dual antenna, else GNSS course when moving, else the phone compass. All turned into the working plane.
            double? trueHeading = null;
            var source = HeadingSource.None;
            if (s.HeadingDegrees is double hdt)
            {
                trueHeading = hdt;
                source = HeadingSource.DualAntenna;
            }
            else if (s.CourseDegrees is double cog && s.SpeedMetresPerSecond >= MinSpeedForCourse)
            {
                trueHeading = cog;
                source = HeadingSource.Course;
            }
            else if (CompassHeading is double mag)
            {
                trueHeading = mag + MagneticDeclination;
                source = HeadingSource.Compass;
            }

            double? heading = null;
            if (trueHeading is double th)
            {
                var grid = th + Ccs2005.TrueNorthGridAzimuth(s.Latitude!.Value, s.Longitude!.Value);
                if (local && calibration.Result is Core.Calibration.CalibrationResult r)
                {
                    grid += r.Rotation * 180 / Math.PI;
                }

                heading = StakeoutMath.Normalize360(grid);
            }

            State = new StakeoutState(StakeoutMath.Solve(cx, cy, currentH, tx, ty, targetH, heading), local, source, s, gx, gy, onLine);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
