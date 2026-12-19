namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.Linq;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Stakeout;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Graphics;

    /// <summary>The stakeout page: target choice, distance and direction, and the arrow.</summary>
    public sealed partial class StakeoutViewModel : ObservableObject
    {
        private const string ToleranceKey = "stakeout.tolerance";
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly StakeoutService stakeout;
        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly ISettings settings;
        private readonly IHaptics haptics;
        private bool wasOnTarget;

        /// <summary>Creates the view model and follows the target, the position and the project.</summary>
        /// <param name="stakeout">The stakeout.</param>
        /// <param name="projects">The projects, for the point picker.</param>
        /// <param name="calibration">The calibration, for the coordinate system.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="haptics">Confirms actions by vibrating.</param>
        public StakeoutViewModel(StakeoutService stakeout, ProjectService projects, CalibrationService calibration, ISettings settings, IHaptics haptics)
        {
            this.haptics = haptics;
            this.settings = settings;
            this.stakeout = stakeout;
            this.projects = projects;
            this.calibration = calibration;
            Tolerance = settings.Get(ToleranceKey, 0.02).ToString("0.000", Num);

            this.stakeout.StateChanged += (_, _) => Update();
            this.stakeout.TargetChanged += (_, _) => UpdateTarget();
            this.projects.PointsChanged += (_, _) => RefreshPoints();
            this.calibration.Changed += (_, _) => UpdateTarget();
            RefreshPoints();
            UpdateTarget();
            Update();
        }

        /// <summary>Raised when the arrow needs redrawing.</summary>
        public event EventHandler? Redraw;

        /// <summary>The project point chosen in the picker; -1 when none.</summary>
        [ObservableProperty]
        public partial int SelectedPointIndex { get; set; } = -1;

        /// <summary>The target's name and coordinates.</summary>
        [ObservableProperty]
        public partial string TargetText { get; set; } = Strings.ChooseStakeoutPoint;

        /// <summary>Whether a target is set.</summary>
        [ObservableProperty]
        public partial bool HasTarget { get; set; }

        /// <summary>Whether the page shows only the large distance and arrow.</summary>
        [ObservableProperty]
        public partial bool IsFocus { get; set; }

        /// <summary>The coordinate system of the shown values: CCS2005 or the local one.</summary>
        [ObservableProperty]
        public partial string SystemText { get; set; } = string.Empty;

        /// <summary>The X typed for a target that is not a project point.</summary>
        [ObservableProperty]
        public partial string ManualX { get; set; } = string.Empty;

        /// <summary>The Y typed for a target that is not a project point.</summary>
        [ObservableProperty]
        public partial string ManualY { get; set; } = string.Empty;

        /// <summary>The height typed for the target (optional).</summary>
        [ObservableProperty]
        public partial string ManualH { get; set; } = string.Empty;

        /// <summary>Why the typed target was not accepted; empty when it was.</summary>
        [ObservableProperty]
        public partial string ManualError { get; set; } = string.Empty;

        /// <summary>The distance in metres under which the target counts as reached.</summary>
        [ObservableProperty]
        public partial string Tolerance { get; set; }

        /// <summary>The horizontal distance to the target.</summary>
        [ObservableProperty]
        public partial string DistanceText { get; set; } = "—";

        /// <summary>Green on the target, amber within a metre, red farther away.</summary>
        [ObservableProperty]
        public partial Color DistanceColor { get; set; } = Colors.Gray;

        /// <summary>Forward or back to the target when the heading is known, otherwise north or south.</summary>
        [ObservableProperty]
        public partial string Line1 { get; set; } = string.Empty;

        /// <summary>Right or left to the target when the heading is known, otherwise east or west.</summary>
        [ObservableProperty]
        public partial string Line2 { get; set; } = string.Empty;

        /// <summary>The coordinate differences ΔX and ΔY to the target.</summary>
        [ObservableProperty]
        public partial string DeltaText { get; set; } = string.Empty;

        /// <summary>The cut or fill to the target height.</summary>
        [ObservableProperty]
        public partial string HeightText { get; set; } = string.Empty;

        /// <summary>The direction to walk, relative to the heading when it is known.</summary>
        [ObservableProperty]
        public partial string DirectionText { get; set; } = string.Empty;

        /// <summary>The current fix, e.g. "RTK Fixed".</summary>
        [ObservableProperty]
        public partial string FixText { get; set; } = string.Empty;

        /// <summary>The colour of the fix: green for RTK Fixed, amber for Float, blue for DGPS, red for autonomous.</summary>
        [ObservableProperty]
        public partial Color FixColor { get; set; } = Colors.Gray;

        /// <summary>The project's point names for the picker.</summary>
        public ObservableCollection<string> PointNames { get; } = [];

        /// <summary>The arrow's angle on screen, degrees clockwise from up; null without a direction.</summary>
        public double? ArrowAngle { get; private set; }

        /// <summary>Whether the target is within the tolerance.</summary>
        public bool OnTarget { get; private set; }

        private double ToleranceValue => settings.Get(ToleranceKey, 0.02);

        /// <summary>The phone compass heading (magnetic, degrees) from the page; null when the compass stops.</summary>
        /// <param name="magneticHeading">The heading, or null.</param>
        public void SetCompass(double? magneticHeading)
        {
            stakeout.CompassHeading = magneticHeading;
        }

        /// <summary>Metres as cm under 1 m, otherwise as m with mm.</summary>
        /// <param name="v">The distance in metres.</param>
        /// <returns>The distance as text with its unit.</returns>
        private static string Metres(double v)
        {
            return v < 1 ? $"{(v * 100).ToString("0.0", Num)} cm" : $"{v.ToString("0.000", Num)} m";
        }

        /// <summary>Reads an optional number (comma or dot); false when the text is not a number.</summary>
        /// <param name="text">The typed text, if any.</param>
        /// <param name="value">The number, or null for an empty field.</param>
        /// <returns>True for a number or an empty field.</returns>
        private static bool TryParse(string? text, out double? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            if (double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, Num, out var v))
            {
                value = v;
                return true;
            }

            return false;
        }

        /// <summary>Stakes out the point chosen in the picker.</summary>
        /// <param name="value">The picker index.</param>
        partial void OnSelectedPointIndexChanged(int value)
        {
            if (value < 0 || value >= PointNames.Count)
            {
                return;
            }

            var p = projects.Points.FirstOrDefault(x => x.Name == PointNames[value]);
            if (p is not null)
            {
                stakeout.SetTarget(p);
            }
        }

        /// <summary>Stakes out typed coordinates, in the local system when calibrated.</summary>
        [RelayCommand]
        private void SetManual()
        {
            ManualError = string.Empty;
            if (!TryParse(ManualX, out var x) || !TryParse(ManualY, out var y) || x is null || y is null)
            {
                ManualError = Strings.EnterXY;
                return;
            }

            if (!TryParse(ManualH, out var h))
            {
                ManualError = Strings.InvalidHeight;
                return;
            }

            stakeout.SetTarget(Strings.ManualTarget, x.Value, y.Value, h, local: calibration.IsApplied && calibration.Result?.HasHorizontal == true);
            SelectedPointIndex = -1;
        }

        /// <summary>Goes to the next point in the list.</summary>
        [RelayCommand]
        private void Next()
        {
            if (PointNames.Count == 0)
            {
                return;
            }

            var i = SelectedPointIndex;
            SelectedPointIndex = i < 0 || i >= PointNames.Count - 1 ? 0 : i + 1;
        }

        /// <summary>Clears the target.</summary>
        [RelayCommand]
        private void ClearTarget()
        {
            stakeout.Clear();
            SelectedPointIndex = -1;
            IsFocus = false;
        }

        /// <summary>Switches the large view for the last metres on or off.</summary>
        [RelayCommand]
        private void ToggleFocus()
        {
            IsFocus = !IsFocus;
            Redraw?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Saves the typed tolerance.</summary>
        [RelayCommand]
        private void SaveTolerance()
        {
            if (TryParse(Tolerance, out var t) && t is > 0 and < 10)
            {
                settings.Set(ToleranceKey, t.Value);
            }

            Tolerance = ToleranceValue.ToString("0.000", Num);
        }

        /// <summary>Fills the point picker again, keeping the chosen point.</summary>
        private void RefreshPoints()
        {
            var current = SelectedPointIndex >= 0 && SelectedPointIndex < PointNames.Count ? PointNames[SelectedPointIndex] : null;
            PointNames.Clear();
            foreach (var p in projects.Points)
            {
                PointNames.Add(p.Name);
            }

            if (current is not null)
            {
                SelectedPointIndex = PointNames.IndexOf(current);
            }
        }

        /// <summary>Shows the target and the coordinate system it is in.</summary>
        private void UpdateTarget()
        {
            var local = calibration.IsApplied && calibration.Result?.HasHorizontal == true;
            SystemText = local
                ? string.Format(CultureInfo.CurrentCulture, Strings.LocalSystemName, (string.IsNullOrEmpty(calibration.SystemName) ? string.Empty : $": {calibration.SystemName}"))
                : Strings.Ccs2005;

            if (stakeout.Target is not StakeTarget t)
            {
                HasTarget = false;
                TargetText = Strings.ChooseStakeoutPoint;
                return;
            }

            HasTarget = true;
            var (x, y) = local ? calibration.ToLocal(t.GridX, t.GridY)!.Value : (t.GridX, t.GridY);
            TargetText = string.Format(CultureInfo.CurrentCulture, Strings.TargetXY, t.Name, x.ToString("0.000", Num), y.ToString("0.000", Num));
        }

        /// <summary>Shows distance, direction, offsets, cut/fill and the arrow for the current state.</summary>
        private void Update()
        {
            var state = stakeout.State;
            var tol = ToleranceValue;

            if (state is null)
            {
                DistanceText = stakeout.Target is null ? "—" : Strings.NoPositionLower;
                DistanceColor = Colors.Gray;
                Line1 = Line2 = DeltaText = HeightText = DirectionText = string.Empty;
                FixText = string.Empty;
                ArrowAngle = null;
                OnTarget = false;
                Redraw?.Invoke(this, EventArgs.Empty);
                return;
            }

            var s = state.Solution;
            var snap = state.Snapshot;
            OnTarget = s.IsWithin(tol);
            DistanceText = Metres(s.Distance);
            DistanceColor = OnTarget ? Color.FromArgb("#2E7D32") : s.Distance < 1 ? Color.FromArgb("#F9A825") : Color.FromArgb("#C62828");

            if (s.Forward is double f && s.Right is double r)
            {
                Line1 = f >= 0 ? string.Format(CultureInfo.CurrentCulture, Strings.Forward, Metres(f)) : string.Format(CultureInfo.CurrentCulture, Strings.Backward, Metres(-f));
                Line2 = r >= 0 ? string.Format(CultureInfo.CurrentCulture, Strings.Right, Metres(r)) : string.Format(CultureInfo.CurrentCulture, Strings.Left, Metres(-r));
                ArrowAngle = s.RelativeBearing;
                DirectionText = state.HeadingSource switch
                {
                    HeadingSource.DualAntenna => Strings.HeadingTwoAntennas,
                    HeadingSource.Course => Strings.HeadingMovement,
                    HeadingSource.Compass => Strings.HeadingCompass,
                    _ => string.Empty,
                };
            }
            else
            {
                Line1 = s.DeltaX >= 0 ? string.Format(CultureInfo.CurrentCulture, Strings.North, Metres(s.DeltaX)) : string.Format(CultureInfo.CurrentCulture, Strings.South, Metres(-s.DeltaX));
                Line2 = s.DeltaY >= 0 ? string.Format(CultureInfo.CurrentCulture, Strings.East, Metres(s.DeltaY)) : string.Format(CultureInfo.CurrentCulture, Strings.West, Metres(-s.DeltaY));
                ArrowAngle = s.Azimuth;
                DirectionText = Strings.ArrowNorthUp;
            }

            DeltaText = $"ΔX {s.DeltaX.ToString("+0.000;-0.000", Num)}  ΔY {s.DeltaY.ToString("+0.000;-0.000", Num)}" +
                        (s.Azimuth is double az ? $"  α {StakeoutMath.DegreesToGon(az).ToString("0.0000", Num)}ᵍ" : string.Empty);

            HeightText = s.DeltaH switch
            {
                null => string.Empty,
                > 0 => string.Format(CultureInfo.CurrentCulture, Strings.Fill, Metres(s.DeltaH.Value)),
                < 0 => string.Format(CultureInfo.CurrentCulture, Strings.Cut, Metres(-s.DeltaH.Value)),
                _ => Strings.HeightOnGrade,
            };

            FixText = snap.Quality.ToDisplayText() +
                      (snap.HorizontalAccuracy is double ha ? $" · ±{Metres(ha)}" : string.Empty) +
                      (state.InLocalSystem ? Strings.LocalTag : string.Empty);
            FixColor = MapViewModel.ColorFor(snap.Quality);

            if (OnTarget && !wasOnTarget)
            {
                try
                {
                    haptics.Vibrate(TimeSpan.FromMilliseconds(250));
                }
                catch (Exception)
                {
                    // No vibrator or no permission: the colour still says it.
                }
            }

            wasOnTarget = OnTarget;

            Redraw?.Invoke(this, EventArgs.Empty);
        }
    }
}
