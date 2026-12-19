using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using GeoMap.Core.Stakeout;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace GeoMap.App.ViewModels
{
    /// <summary>The stakeout page: target choice, distance and direction, and the arrow.</summary>
    public sealed partial class StakeoutViewModel : ObservableObject
    {
        private const string ToleranceKey = "stakeout.tolerance";
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly StakeoutService stakeout;
        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private bool wasOnTarget;

        [ObservableProperty] private int selectedPointIndex = -1;
        [ObservableProperty] private string targetText = "Изберете точка за трасиране.";
        [ObservableProperty] private bool hasTarget;
        [ObservableProperty] private bool isFocus;
        [ObservableProperty] private string systemText = "";

        [ObservableProperty] private string manualX = "";
        [ObservableProperty] private string manualY = "";
        [ObservableProperty] private string manualH = "";
        [ObservableProperty] private string manualError = "";
        [ObservableProperty] private string tolerance;

        [ObservableProperty] private string distanceText = "—";
        [ObservableProperty] private Color distanceColor = Colors.Gray;
        [ObservableProperty] private string line1 = "";
        [ObservableProperty] private string line2 = "";
        [ObservableProperty] private string deltaText = "";
        [ObservableProperty] private string heightText = "";
        [ObservableProperty] private string directionText = "";
        [ObservableProperty] private string fixText = "";
        [ObservableProperty] private Color fixColor = Colors.Gray;

        /// <summary>Creates the view model and follows the target, the position and the project.</summary>
        public StakeoutViewModel(StakeoutService stakeout, ProjectService projects, CalibrationService calibration)
        {
            this.stakeout = stakeout;
            this.projects = projects;
            this.calibration = calibration;
            tolerance = Preferences.Default.Get(ToleranceKey, 0.02).ToString("0.000", Num);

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

        /// <summary>The project's point names for the picker.</summary>
        public ObservableCollection<string> PointNames { get; } = [];

        /// <summary>The arrow's angle on screen, degrees clockwise from up; null without a direction.</summary>
        public double? ArrowAngle { get; private set; }

        /// <summary>Whether the target is within the tolerance.</summary>
        public bool OnTarget { get; private set; }

        private double ToleranceValue => Preferences.Default.Get(ToleranceKey, 0.02);

        /// <summary>The phone compass heading (magnetic, degrees) from the page; null when the compass stops.</summary>
        public void SetCompass(double? magneticHeading)
        {
            stakeout.CompassHeading = magneticHeading;
        }

        /// <summary>Metres as cm under 1 m, otherwise as m with mm.</summary>
        private static string Metres(double v)
        {
            return v < 1 ? $"{(v * 100).ToString("0.0", Num)} cm" : $"{v.ToString("0.000", Num)} m";
        }

        /// <summary>Reads an optional number (comma or dot); false when the text is not a number.</summary>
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
        partial void OnSelectedPointIndexChanged(int value)
        {
            if (value < 0 || value >= PointNames.Count)
                return;
            var p = projects.Points.FirstOrDefault(x => x.Name == PointNames[value]);
            if (p is not null)
                stakeout.SetTarget(p);
        }

        /// <summary>Stakes out typed coordinates, in the local system when calibrated.</summary>
        [RelayCommand]
        private void SetManual()
        {
            ManualError = "";
            if (!TryParse(ManualX, out var x) || !TryParse(ManualY, out var y) || x is null || y is null)
            {
                ManualError = "Въведете X и Y.";
                return;
            }

            if (!TryParse(ManualH, out var h))
            {
                ManualError = "Невалидна височина.";
                return;
            }

            stakeout.SetTarget("ръчна", x.Value, y.Value, h, local: calibration.IsApplied && calibration.Result?.HasHorizontal == true);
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
                Preferences.Default.Set(ToleranceKey, t.Value);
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
                ? $"Локална система{(string.IsNullOrEmpty(calibration.SystemName) ? "" : $": {calibration.SystemName}")}"
                : "КС 2005";

            if (stakeout.Target is not { } t)
            {
                HasTarget = false;
                TargetText = "Изберете точка за трасиране.";
                return;
            }

            HasTarget = true;
            var (x, y) = local ? calibration.ToLocal(t.GridX, t.GridY)!.Value : (t.GridX, t.GridY);
            TargetText = $"Цел {t.Name}:  X {x.ToString("0.000", Num)}  Y {y.ToString("0.000", Num)}";
        }

        /// <summary>Shows distance, direction, offsets, cut/fill and the arrow for the current state.</summary>
        private void Update()
        {
            var state = stakeout.State;
            var tol = ToleranceValue;

            if (state is null)
            {
                DistanceText = stakeout.Target is null ? "—" : "няма позиция";
                DistanceColor = Colors.Gray;
                Line1 = Line2 = DeltaText = HeightText = DirectionText = "";
                FixText = "";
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

            if (s.Forward is { } f && s.Right is { } r)
            {
                Line1 = f >= 0 ? $"Напред {Metres(f)}" : $"Назад {Metres(-f)}";
                Line2 = r >= 0 ? $"Надясно {Metres(r)}" : $"Наляво {Metres(-r)}";
                ArrowAngle = s.RelativeBearing;
                DirectionText = state.HeadingSource switch
                {
                    HeadingSource.DualAntenna => "посока: две антени",
                    HeadingSource.Course => "посока: движение",
                    HeadingSource.Compass => "посока: компас",
                    _ => "",
                };
            }
            else
            {
                Line1 = s.DeltaX >= 0 ? $"На север {Metres(s.DeltaX)}" : $"На юг {Metres(-s.DeltaX)}";
                Line2 = s.DeltaY >= 0 ? $"На изток {Metres(s.DeltaY)}" : $"На запад {Metres(-s.DeltaY)}";
                ArrowAngle = s.Azimuth;
                DirectionText = "стрелката е спрямо север";
            }

            DeltaText = $"ΔX {s.DeltaX.ToString("+0.000;-0.000", Num)}  ΔY {s.DeltaY.ToString("+0.000;-0.000", Num)}" +
                        (s.Azimuth is { } az ? $"  α {StakeoutMath.DegreesToGon(az).ToString("0.0000", Num)}ᵍ" : "");

            HeightText = s.DeltaH switch
            {
                null => "",
                > 0 => $"Насип {Metres(s.DeltaH.Value)}",
                < 0 => $"Изкоп {Metres(-s.DeltaH.Value)}",
                _ => "Кота: на ниво",
            };

            FixText = snap.Quality.ToDisplayText() +
                      (snap.HorizontalAccuracy is { } ha ? $" · ±{Metres(ha)}" : "") +
                      (state.InLocalSystem ? " · локална" : "");
            FixColor = MapViewModel.ColorFor(snap.Quality);

            if (OnTarget && !wasOnTarget)
            {
                try
                {
                    Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(250));
                }
                catch (Exception) { /* no vibrator or no permission: the colour still says it */ }
            }

            wasOnTarget = OnTarget;

            Redraw?.Invoke(this, EventArgs.Empty);
        }
    }
}
