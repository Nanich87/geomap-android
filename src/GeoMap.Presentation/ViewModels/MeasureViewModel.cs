namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Stakeout;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>Map measuring tools: distance (polyline), area (polygon) and the angle at a vertex.</summary>
    public sealed partial class MeasureViewModel : ObservableObject
    {
        private const string ModeKey = "measure.mode";
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly CalibrationService calibration;
        private readonly GnssService gnss;
        private readonly List<MeasurePoint> points = [];
        private readonly IDialogService dialogs;
        private readonly ISettings settings;

        /// <summary>Creates the view model with the last used mode.</summary>
        /// <param name="calibration">The calibration, for local measurements.</param>
        /// <param name="gnss">The receiver, for adding the current position.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        public MeasureViewModel(CalibrationService calibration, GnssService gnss, IDialogService dialogs, ISettings settings)
        {
            this.dialogs = dialogs;
            this.settings = settings;
            this.calibration = calibration;
            this.gnss = gnss;
            this.calibration.Changed += (_, _) => Update();
            Mode = (MeasureMode)settings.Get(ModeKey, (int)MeasureMode.Distance);
            Update();
        }

        /// <summary>The geometry changed: the map redraws.</summary>
        public event EventHandler? Changed;

        /// <summary>Whether the measuring tool is shown on the map.</summary>
        [ObservableProperty]
        public partial bool IsActive { get; set; }

        /// <summary>What is measured: distance, area or angle.</summary>
        [ObservableProperty]
        public partial MeasureMode Mode { get; set; }

        /// <summary>The main result: length, area or angle.</summary>
        [ObservableProperty]
        public partial string ResultText { get; set; } = string.Empty;

        /// <summary>Details under the result: segments, perimeter or the two arms of the angle.</summary>
        [ObservableProperty]
        public partial string DetailText { get; set; } = string.Empty;

        /// <summary>What to do next, e.g. "Tap the vertex of the angle".</summary>
        [ObservableProperty]
        public partial string HintText { get; set; } = string.Empty;

        /// <summary>Whether there is a point to remove.</summary>
        [ObservableProperty]
        public partial bool CanUndo { get; set; }

        /// <summary>The measured points, in order.</summary>
        public IReadOnlyList<MeasurePoint> Points => points;

        /// <summary>Whether distances are measured.</summary>
        public bool IsDistance => Mode == MeasureMode.Distance;

        /// <summary>Whether an area is measured.</summary>
        public bool IsArea => Mode == MeasureMode.Area;

        /// <summary>Whether an angle is measured.</summary>
        public bool IsAngle => Mode == MeasureMode.Angle;

        private bool Local => calibration.IsApplied && calibration.Result?.HasHorizontal == true;

        /// <summary>Adds the tapped map location (no height).</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        public void AddMapLocation(double latitude, double longitude)
        {
            var (x, y) = Ccs2005.FromGeographic(latitude, longitude);
            Add(new MeasurePoint(latitude, longitude, x, y, null, null, null));
        }

        /// <summary>Adds a project point, with its heights.</summary>
        /// <param name="p">The project point.</param>
        public void AddSurveyPoint(SurveyPoint p)
        {
            Add(new MeasurePoint(p.Latitude, p.Longitude, p.X, p.Y, p.EllipsoidalHeight, p.H, p.Name));
        }

        /// <summary>Horizontal length of each segment in the working plane, for the map labels.</summary>
        /// <returns>The lengths in metres, in order.</returns>
        public IReadOnlyList<double> SegmentLengths()
        {
            var v = points.Select(Plane).ToList();
            return Enumerable.Range(1, Math.Max(0, v.Count - 1)).Select(i => MeasureMath.Segment(v[i - 1], v[i]).Distance).ToList();
        }

        /// <summary>With a sign, and no "-0.0" when the value rounds to zero.</summary>
        /// <param name="value">The value.</param>
        /// <param name="decimals">The number of decimals.</param>
        /// <returns>The value as text, e.g. "+1.25".</returns>
        private static string Signed(double value, int decimals)
        {
            var r = Math.Round(value, decimals);
            var text = Math.Abs(r).ToString("0." + new string('0', decimals), Num);
            return r > 0 ? "+" + text : r < 0 ? "-" + text : text;
        }

        /// <summary>An angle in degrees as gon with 4 decimals.</summary>
        /// <param name="degrees">The angle in degrees.</param>
        /// <returns>The angle as text, e.g. "123.4567ᵍ".</returns>
        private static string Gon(double degrees)
        {
            return $"{StakeoutMath.DegreesToGon(degrees).ToString("0.0000", Num)}ᵍ";
        }

        /// <summary>
        /// Clears the points when switching to or from angles, whose three points mean something else.
        /// </summary>
        /// <param name="oldValue">The mode until now.</param>
        /// <param name="newValue">The new mode.</param>
        partial void OnModeChanging(MeasureMode oldValue, MeasureMode newValue)
        {
            // Distance and area share their vertices; the three points of an angle mean something else.
            if (oldValue == MeasureMode.Angle || newValue == MeasureMode.Angle)
            {
                points.Clear();
            }
        }

        /// <summary>Remembers the mode and updates the result.</summary>
        /// <param name="value">The new mode.</param>
        partial void OnModeChanged(MeasureMode value)
        {
            settings.Set(ModeKey, (int)value);
            OnPropertyChanged(nameof(IsDistance));
            OnPropertyChanged(nameof(IsArea));
            OnPropertyChanged(nameof(IsAngle));
            Update();
        }

        /// <summary>Starts measuring.</summary>
        [RelayCommand]
        private void Start()
        {
            IsActive = true;
            Update();
        }

        /// <summary>Stops measuring and clears the points.</summary>
        [RelayCommand]
        private void Close()
        {
            IsActive = false;
            points.Clear();
            Update();
        }

        /// <summary>Measures distances.</summary>
        [RelayCommand]
        private void SetDistance()
        {
            Mode = MeasureMode.Distance;
        }

        /// <summary>Measures an area.</summary>
        [RelayCommand]
        private void SetArea()
        {
            Mode = MeasureMode.Area;
        }

        /// <summary>Measures an angle.</summary>
        [RelayCommand]
        private void SetAngle()
        {
            Mode = MeasureMode.Angle;
        }

        /// <summary>Removes the last point.</summary>
        [RelayCommand]
        private void Undo()
        {
            if (points.Count == 0)
            {
                return;
            }

            points.RemoveAt(points.Count - 1);
            Update();
        }

        /// <summary>Removes all points.</summary>
        [RelayCommand]
        private void Clear()
        {
            points.Clear();
            Update();
        }

        /// <summary>Adds the receiver's position (ground point, antenna height removed).</summary>
        [RelayCommand]
        private async Task AddPositionAsync()
        {
            var s = gnss.Snapshot;
            if (!s.HasPosition)
            {
                await dialogs.DisplayAlertAsync(Strings.NoPositionTitle, Strings.ReceiverHasNoPosition, "OK");
                return;
            }

            var antenna = settings.Get("record.antennaHeight", 1.8);
            var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
            Add(new MeasurePoint(
                s.Latitude.Value,
                s.Longitude.Value,
                x,
                y,
                s.EllipsoidalHeight - antenna,
                s.AltitudeMsl - antenna,
                Strings.PositionLower));
        }

        /// <summary>Adds a point; a fourth point in angle mode starts a new angle.</summary>
        /// <param name="p">The point.</param>
        private void Add(MeasurePoint p)
        {
            if (!IsActive)
            {
                return;
            }

            if (Mode == MeasureMode.Angle && points.Count >= 3)
            {
                points.Clear(); // a fourth tap starts a new angle
            }

            points.Add(p);
            Update();
        }

        /// <summary>The vertex in the working plane (local when calibrated) with a height in one model.</summary>
        /// <param name="p">The point.</param>
        /// <returns>The vertex.</returns>
        private MeasureVertex Plane(MeasurePoint p)
        {
            var (x, y) = calibration.ToLocal(p.GridX, p.GridY) ?? (p.GridX, p.GridY);
            var h = p.EllipsoidalHeight is double eh && calibration.ToLocalHeight(p.GridX, p.GridY, eh) is double lh ? lh : p.MslHeight;
            return new MeasureVertex(x, y, h);
        }

        /// <summary>Computes the result text for the current mode and points.</summary>
        private void Update()
        {
            CanUndo = points.Count > 0;
            var v = points.Select(Plane).ToList();
            var n = v.Count;
            var suffix = Local ? Strings.LocalSuffix : string.Empty;
            ResultText = DetailText = string.Empty;

            switch (Mode)
            {
                case MeasureMode.Distance:
                {
                    HintText = n == 0
                        ? Strings.MeasureHint
                        : Strings.AddMoreVerticesHorizontal;
                    if (n >= 2)
                    {
                        var seg = MeasureMath.Segment(v[^2], v[^1]);
                        ResultText = n > 2
                            ? $"Σ {MeasureMath.Length(v, false).ToString("0.00", Num)} m{suffix}"
                            : $"{seg.Distance.ToString("0.000", Num)} m{suffix}";
                        var parts = new List<string>();
                        if (n > 2)
                        {
                            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.LastSegment, seg.Distance.ToString("0.000", Num)));
                        }

                        parts.Add($"α {Gon(seg.AzimuthDegrees)}");
                        if (seg.DeltaH is double dh)
                        {
                            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.SegmentHeights, Signed(dh, 3), Signed(seg.GradePercent!.Value, 1), Environment.NewLine, seg.SlopeDistance!.Value.ToString("0.000", Num)));
                        }

                        DetailText = string.Join(" · ", parts);
                    }

                    break;
                }

                case MeasureMode.Area:
                {
                    HintText = n < 3 ? string.Format(CultureInfo.CurrentCulture, Strings.NeedsThreeVertices, n) : Strings.AddMoreVerticesOrClear;
                    if (n >= 3)
                    {
                        ResultText = DrawingViewModel.Area(MeasureMath.Area(v)) + suffix;
                        DetailText = string.Format(CultureInfo.CurrentCulture, Strings.PerimeterAndVertices, MeasureMath.Length(v, true).ToString("0.00", Num), n);
                        var plane = v.Select(p => (p.X, p.Y)).ToList();
                        if (FeatureGeometry.IsSelfIntersecting(plane))
                        {
                            DetailText += string.Format(CultureInfo.CurrentCulture, Strings.SidesCrossAreaWrong, Environment.NewLine);
                        }
                    }
                    else if (n == 2)
                    {
                        DetailText = $"{MeasureMath.Segment(v[0], v[1]).Distance.ToString("0.000", Num)} m";
                    }

                    break;
                }

                case MeasureMode.Angle:
                {
                    HintText = n switch
                    {
                        0 => Strings.AngleStep1,
                        1 => Strings.AngleStep2,
                        2 => Strings.AngleStep3,
                        _ => Strings.AngleHint,
                    };
                    if (n == 3 && MeasureMath.Angle(v[0], v[1], v[2]) is MeasureAngle a)
                    {
                        ResultText = $"β {Gon(a.Clockwise)}";
                        var arms = string.Format(CultureInfo.CurrentCulture, Strings.ArmLengths, MeasureMath.Segment(v[1], v[0]).Distance.ToString("0.000", Num), MeasureMath.Segment(v[1], v[2]).Distance.ToString("0.000", Num));
                        DetailText = string.Format(CultureInfo.CurrentCulture, Strings.AngleResult, MeasureMath.ToDms(a.Clockwise), Gon(a.Interior), MeasureMath.ToDms(a.Interior), Environment.NewLine, arms);
                    }
                    else if (n == 3)
                    {
                        ResultText = Strings.ZeroLengthArm;
                    }

                    break;
                }
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
