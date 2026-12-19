using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Coordinates;
using GeoMap.Core.Stakeout;
using GeoMap.Core.Survey;

namespace GeoMap.App.ViewModels;

/// <summary>A vertex of a measurement: a project point, the receiver position or a place tapped on the map.</summary>
public sealed record MeasurePoint(double Latitude, double Longitude, double GridX, double GridY,
    double? EllipsoidalHeight, double? MslHeight, string? Name);

/// <summary>Map measuring tools: distance (polyline), area (polygon) and the angle at a vertex.</summary>
public sealed partial class MeasureViewModel : ObservableObject
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;
    private const string ModeKey = "measure.mode";

    private readonly CalibrationService _calibration;
    private readonly GnssService _gnss;
    private readonly List<MeasurePoint> _points = [];

    public MeasureViewModel(CalibrationService calibration, GnssService gnss)
    {
        _calibration = calibration;
        _gnss = gnss;
        _calibration.Changed += (_, _) => Update();
        mode = (MeasureMode)Preferences.Default.Get(ModeKey, (int)MeasureMode.Distance);
        Update();
    }

    public IReadOnlyList<MeasurePoint> Points => _points;

    /// <summary>The geometry changed: the map redraws.</summary>
    public event EventHandler? Changed;

    [ObservableProperty] private bool isActive;
    [ObservableProperty] private MeasureMode mode;
    [ObservableProperty] private string resultText = "";
    [ObservableProperty] private string detailText = "";
    [ObservableProperty] private string hintText = "";
    [ObservableProperty] private bool canUndo;

    public bool IsDistance => Mode == MeasureMode.Distance;
    public bool IsArea => Mode == MeasureMode.Area;
    public bool IsAngle => Mode == MeasureMode.Angle;

    partial void OnModeChanging(MeasureMode oldValue, MeasureMode newValue)
    {
        // Distance and area share their vertices; the three points of an angle mean something else.
        if (oldValue == MeasureMode.Angle || newValue == MeasureMode.Angle)
            _points.Clear();
    }

    partial void OnModeChanged(MeasureMode value)
    {
        Preferences.Default.Set(ModeKey, (int)value);
        OnPropertyChanged(nameof(IsDistance));
        OnPropertyChanged(nameof(IsArea));
        OnPropertyChanged(nameof(IsAngle));
        Update();
    }

    [RelayCommand]
    private void Start()
    {
        IsActive = true;
        Update();
    }

    [RelayCommand]
    private void Close()
    {
        IsActive = false;
        _points.Clear();
        Update();
    }

    [RelayCommand]
    private void SetDistance() => Mode = MeasureMode.Distance;

    [RelayCommand]
    private void SetArea() => Mode = MeasureMode.Area;

    [RelayCommand]
    private void SetAngle() => Mode = MeasureMode.Angle;

    [RelayCommand]
    private void Undo()
    {
        if (_points.Count == 0)
            return;
        _points.RemoveAt(_points.Count - 1);
        Update();
    }

    [RelayCommand]
    private void Clear()
    {
        _points.Clear();
        Update();
    }

    [RelayCommand]
    private async Task AddPositionAsync()
    {
        var s = _gnss.Snapshot;
        if (!s.HasPosition)
        {
            await Shell.Current.DisplayAlertAsync("Няма позиция", "Приемникът още няма позиция.", "OK");
            return;
        }
        var antenna = Preferences.Default.Get("record.antennaHeight", 1.8);
        var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
        Add(new MeasurePoint(s.Latitude.Value, s.Longitude.Value, x, y,
            s.EllipsoidalHeight - antenna, s.AltitudeMsl - antenna, "позиция"));
    }

    public void AddMapLocation(double latitude, double longitude)
    {
        var (x, y) = Ccs2005.FromGeographic(latitude, longitude);
        Add(new MeasurePoint(latitude, longitude, x, y, null, null, null));
    }

    public void AddSurveyPoint(SurveyPoint p) =>
        Add(new MeasurePoint(p.Latitude, p.Longitude, p.X, p.Y, p.EllipsoidalHeight, p.H, p.Name));

    private void Add(MeasurePoint p)
    {
        if (!IsActive)
            return;
        if (Mode == MeasureMode.Angle && _points.Count >= 3)
            _points.Clear(); // a fourth tap starts a new angle
        _points.Add(p);
        Update();
    }

    /// <summary>Horizontal length of each segment in the working plane, for the map labels.</summary>
    public IReadOnlyList<double> SegmentLengths()
    {
        var v = _points.Select(Plane).ToList();
        return Enumerable.Range(1, Math.Max(0, v.Count - 1)).Select(i => MeasureMath.Segment(v[i - 1], v[i]).Distance).ToList();
    }

    private bool Local => _calibration.IsApplied && _calibration.Result?.HasHorizontal == true;

    /// <summary>The vertex in the working plane (local when calibrated) with a height in one model.</summary>
    private MeasureVertex Plane(MeasurePoint p)
    {
        var (x, y) = _calibration.ToLocal(p.GridX, p.GridY) ?? (p.GridX, p.GridY);
        var h = p.EllipsoidalHeight is { } eh && _calibration.ToLocalHeight(p.GridX, p.GridY, eh) is { } lh ? lh : p.MslHeight;
        return new MeasureVertex(x, y, h);
    }

    private void Update()
    {
        CanUndo = _points.Count > 0;
        var v = _points.Select(Plane).ToList();
        var n = v.Count;
        var suffix = Local ? " (лок.)" : "";
        ResultText = DetailText = "";

        switch (Mode)
        {
            case MeasureMode.Distance:
                HintText = n == 0
                    ? "Докоснете картата или точка. Точките от проекта се прилепват."
                    : "Добавете още върхове. Сумата е хоризонтална.";
                if (n >= 2)
                {
                    var seg = MeasureMath.Segment(v[^2], v[^1]);
                    ResultText = n > 2
                        ? $"Σ {MeasureMath.Length(v, false).ToString("0.00", Num)} m{suffix}"
                        : $"{seg.Distance.ToString("0.000", Num)} m{suffix}";
                    var parts = new List<string>();
                    if (n > 2)
                        parts.Add($"посл. {seg.Distance.ToString("0.000", Num)} m");
                    parts.Add($"α {Gon(seg.AzimuthDegrees)}");
                    if (seg.DeltaH is { } dh)
                        parts.Add($"ΔH {Signed(dh, 3)} m · наклон {Signed(seg.GradePercent!.Value, 1)} %\nнаклонено {seg.SlopeDistance!.Value.ToString("0.000", Num)} m");
                    DetailText = string.Join(" · ", parts);
                }
                break;

            case MeasureMode.Area:
                HintText = n < 3 ? $"Нужни са поне 3 върха ({n} от 3)." : "Добавете още върхове или изчистете.";
                if (n >= 3)
                {
                    ResultText = DrawingViewModel.Area(MeasureMath.Area(v)) + suffix;
                    DetailText = $"P {MeasureMath.Length(v, true).ToString("0.00", Num)} m · {n} върха";
                    var plane = v.Select(p => (p.X, p.Y)).ToList();
                    if (FeatureGeometry.IsSelfIntersecting(plane))
                        DetailText += "\nСтраните се пресичат: площта не е вярна.";
                }
                else if (n == 2)
                {
                    DetailText = $"{MeasureMath.Segment(v[0], v[1]).Distance.ToString("0.000", Num)} m";
                }
                break;

            case MeasureMode.Angle:
                HintText = n switch
                {
                    0 => "1/3: докоснете началото на първото рамо (задна точка).",
                    1 => "2/3: докоснете върха на ъгъла (станция).",
                    2 => "3/3: докоснете края на второто рамо (предна точка).",
                    _ => "Ъгълът е по часовника от първото към второто рамо. Ново докосване започва нов ъгъл.",
                };
                if (n == 3 && MeasureMath.Angle(v[0], v[1], v[2]) is { } a)
                {
                    ResultText = $"β {Gon(a.Clockwise)}";
                    var arms = $"рамена {MeasureMath.Segment(v[1], v[0]).Distance.ToString("0.000", Num)} / {MeasureMath.Segment(v[1], v[2]).Distance.ToString("0.000", Num)} m";
                    DetailText = $"{MeasureMath.ToDms(a.Clockwise)} · вътрешен {Gon(a.Interior)} ({MeasureMath.ToDms(a.Interior)})\n{arms}";
                }
                else if (n == 3)
                {
                    ResultText = "Рамо с нулева дължина";
                }
                break;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>With a sign, and no "-0.0" when the value rounds to zero.</summary>
    private static string Signed(double value, int decimals)
    {
        var r = Math.Round(value, decimals);
        var text = Math.Abs(r).ToString("0." + new string('0', decimals), Num);
        return r > 0 ? "+" + text : r < 0 ? "-" + text : text;
    }

    private static string Gon(double degrees) => $"{StakeoutMath.DegreesToGon(degrees).ToString("0.0000", Num)}ᵍ";
}
