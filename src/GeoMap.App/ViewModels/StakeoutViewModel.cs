using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using GeoMap.Core.Stakeout;

namespace GeoMap.App.ViewModels;

public sealed partial class StakeoutViewModel : ObservableObject
{
    private const string ToleranceKey = "stakeout.tolerance";
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    private readonly StakeoutService _stakeout;
    private readonly ProjectService _projects;
    private readonly CalibrationService _calibration;
    private bool _wasOnTarget;

    public StakeoutViewModel(StakeoutService stakeout, ProjectService projects, CalibrationService calibration)
    {
        _stakeout = stakeout;
        _projects = projects;
        _calibration = calibration;
        tolerance = Preferences.Default.Get(ToleranceKey, 0.02).ToString("0.000", Num);

        _stakeout.StateChanged += (_, _) => Update();
        _stakeout.TargetChanged += (_, _) => UpdateTarget();
        _projects.PointsChanged += (_, _) => RefreshPoints();
        _calibration.Changed += (_, _) => UpdateTarget();
        RefreshPoints();
        UpdateTarget();
        Update();
    }

    /// <summary>Raised when the arrow needs redrawing.</summary>
    public event EventHandler? Redraw;

    public ObservableCollection<string> PointNames { get; } = [];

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

    public double? ArrowAngle { get; private set; }
    public bool OnTarget { get; private set; }

    partial void OnSelectedPointIndexChanged(int value)
    {
        if (value < 0 || value >= PointNames.Count)
            return;
        var p = _projects.Points.FirstOrDefault(x => x.Name == PointNames[value]);
        if (p is not null)
            _stakeout.SetTarget(p);
    }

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
        _stakeout.SetTarget("ръчна", x.Value, y.Value, h, local: _calibration.IsApplied && _calibration.Result?.HasHorizontal == true);
        SelectedPointIndex = -1;
    }

    [RelayCommand]
    private void Next()
    {
        if (PointNames.Count == 0)
            return;
        var i = SelectedPointIndex;
        SelectedPointIndex = i < 0 || i >= PointNames.Count - 1 ? 0 : i + 1;
    }

    [RelayCommand]
    private void ClearTarget()
    {
        _stakeout.Clear();
        SelectedPointIndex = -1;
        IsFocus = false;
    }

    [RelayCommand]
    private void ToggleFocus()
    {
        IsFocus = !IsFocus;
        Redraw?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SaveTolerance()
    {
        if (TryParse(Tolerance, out var t) && t is > 0 and < 10)
            Preferences.Default.Set(ToleranceKey, t.Value);
        Tolerance = ToleranceValue.ToString("0.000", Num);
    }

    public void SetCompass(double? magneticHeading) => _stakeout.CompassHeading = magneticHeading;

    private double ToleranceValue => Preferences.Default.Get(ToleranceKey, 0.02);

    private void RefreshPoints()
    {
        var current = SelectedPointIndex >= 0 && SelectedPointIndex < PointNames.Count ? PointNames[SelectedPointIndex] : null;
        PointNames.Clear();
        foreach (var p in _projects.Points)
            PointNames.Add(p.Name);
        if (current is not null)
            SelectedPointIndex = PointNames.IndexOf(current);
    }

    private void UpdateTarget()
    {
        var local = _calibration.IsApplied && _calibration.Result?.HasHorizontal == true;
        SystemText = local
            ? $"Локална система{(string.IsNullOrEmpty(_calibration.SystemName) ? "" : $": {_calibration.SystemName}")}"
            : "КС 2005";

        if (_stakeout.Target is not { } t)
        {
            HasTarget = false;
            TargetText = "Изберете точка за трасиране.";
            return;
        }

        HasTarget = true;
        var (x, y) = local ? _calibration.ToLocal(t.GridX, t.GridY)!.Value : (t.GridX, t.GridY);
        TargetText = $"Цел {t.Name}:  X {x.ToString("0.000", Num)}  Y {y.ToString("0.000", Num)}";
    }

    private void Update()
    {
        var state = _stakeout.State;
        var tol = ToleranceValue;

        if (state is null)
        {
            DistanceText = _stakeout.Target is null ? "—" : "няма позиция";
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

        if (OnTarget && !_wasOnTarget)
        {
            try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(250)); }
            catch (Exception) { /* no vibrator or no permission: the colour still says it */ }
        }
        _wasOnTarget = OnTarget;

        Redraw?.Invoke(this, EventArgs.Empty);
    }

    private static string Metres(double v) =>
        v < 1 ? $"{(v * 100).ToString("0.0", Num)} cm" : $"{v.ToString("0.000", Num)} m";

    private static bool TryParse(string? text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, Num, out var v))
        {
            value = v;
            return true;
        }
        return false;
    }
}
