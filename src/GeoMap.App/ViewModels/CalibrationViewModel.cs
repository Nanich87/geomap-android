using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Calibration;

namespace GeoMap.App.ViewModels;

/// <summary>One control point row with its residuals.</summary>
public sealed partial class ControlPointItem : ObservableObject
{
    private readonly Action<ControlPointItem> _changed;
    private bool _loading = true;

    public ControlPointItem(ControlPoint point, ControlResidual? residual, CalibrationOptions options, Action<ControlPointItem> changed)
    {
        Point = point;
        _changed = changed;
        useHorizontal = point.UseHorizontal;
        useVertical = point.UseVertical;

        static string F(double? v) => v?.ToString("0.000", CultureInfo.InvariantCulture) ?? "—";
        KnownText = $"X {F(point.TargetX)}  Y {F(point.TargetY)}  H {F(point.TargetH)}";

        if (residual is null)
        {
            ResidualText = "";
        }
        else
        {
            static string Cm(double? v) => v is { } d ? (d * 100).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) : "—";
            ResidualText = $"vX {Cm(residual.Dx)}  vY {Cm(residual.Dy)}  vH {Cm(residual.Dh)} cm";
            var bad = (residual.HorizontalExceeded && point.TargetX is not null) || residual.VerticalExceeded;
            ResidualColor = bad ? Color.FromArgb("#C62828") : Color.FromArgb("#2E7D32");
            if (!residual.HorizontalUsed && !residual.VerticalUsed)
                ResidualText += " (не участва)";
        }

        CanUseHorizontal = point.TargetX is not null && point.TargetY is not null;
        CanUseVertical = point.TargetH is not null && point.SourceH is not null;
        _loading = false;
    }

    public ControlPoint Point { get; }
    public string Name => Point.Name;
    public string KnownText { get; }
    public string ResidualText { get; }
    public Color ResidualColor { get; } = Colors.Gray;
    public bool CanUseHorizontal { get; }
    public bool CanUseVertical { get; }

    [ObservableProperty] private bool useHorizontal;
    [ObservableProperty] private bool useVertical;

    partial void OnUseHorizontalChanged(bool value)
    {
        if (!_loading)
            _changed(this);
    }

    partial void OnUseVerticalChanged(bool value)
    {
        if (!_loading)
            _changed(this);
    }
}

public sealed partial class CalibrationViewModel : ObservableObject
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    private readonly CalibrationService _calibration;
    private readonly ProjectService _projects;
    private bool _loading;

    public CalibrationViewModel(CalibrationService calibration, ProjectService projects)
    {
        _calibration = calibration;
        _projects = projects;
        _calibration.Changed += (_, _) => Refresh();
        _projects.PointsChanged += (_, _) => Refresh();
        Refresh();
    }

    public string[] HorizontalOptions { get; } = ["Автоматично", "Без", "Транслация (2 пар.)", "Хелмерт (4 пар.)", "Афинна (6 пар.)"];
    public string[] VerticalOptions { get; } = ["Автоматично", "Без", "Поправка (1 пар.)", "Наклонена равнина (3 пар.)"];

    public ObservableCollection<ControlPointItem> Items { get; } = [];
    public ObservableCollection<string> AvailablePoints { get; } = [];

    [ObservableProperty] private string systemName = "";
    [ObservableProperty] private bool isEnabled;
    [ObservableProperty] private int horizontalIndex;
    [ObservableProperty] private int verticalIndex;
    [ObservableProperty] private string summary = "";
    [ObservableProperty] private string warnings = "";
    [ObservableProperty] private bool hasWarnings;

    [ObservableProperty] private int selectedPointIndex = -1;
    [ObservableProperty] private string knownX = "";
    [ObservableProperty] private string knownY = "";
    [ObservableProperty] private string knownH = "";
    [ObservableProperty] private string addError = "";

    partial void OnIsEnabledChanged(bool value)
    {
        if (!_loading)
            _calibration.SetEnabled(value);
    }

    partial void OnHorizontalIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            _calibration.SetOptions((HorizontalMethod)value, _calibration.Options.Vertical);
    }

    partial void OnVerticalIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            _calibration.SetOptions(_calibration.Options.Horizontal, (VerticalMethod)value);
    }

    [RelayCommand]
    private void SaveSystemName() => _calibration.SetSystemName(SystemName);

    [RelayCommand]
    private void Add()
    {
        AddError = "";
        if (SelectedPointIndex < 0 || SelectedPointIndex >= AvailablePoints.Count)
        {
            AddError = "Изберете измерена точка.";
            return;
        }

        var name = AvailablePoints[SelectedPointIndex];
        var point = _projects.Points.FirstOrDefault(p => p.Name == name);
        if (point is null)
            return;

        if (!TryParseOptional(KnownX, out var x) || !TryParseOptional(KnownY, out var y) || !TryParseOptional(KnownH, out var h))
        {
            AddError = "Невалидно число.";
            return;
        }
        if ((x is null) != (y is null))
        {
            AddError = "Въведете и X, и Y (или нито едно за само височина).";
            return;
        }
        if (x is null && h is null)
        {
            AddError = "Въведете известни X/Y, H или и двете.";
            return;
        }

        _calibration.AddFromSurveyPoint(point, x, y, h);
        KnownX = KnownY = KnownH = "";
        SelectedPointIndex = -1;
    }

    [RelayCommand]
    private async Task DeleteAsync(ControlPointItem? item)
    {
        if (item is null)
            return;
        if (await Shell.Current.DisplayAlertAsync("Контролна точка", $"Да се премахне ли {item.Name} от калибрацията?", "Премахни", "Отказ"))
            _calibration.Delete(item.Point.Id);
    }

    // Deferred: the update rebuilds the list, which must not happen inside the check box's own change event.
    private void OnItemChanged(ControlPointItem item) =>
        MainThread.BeginInvokeOnMainThread(() =>
            _calibration.Update(item.Point with { UseHorizontal = item.UseHorizontal, UseVertical = item.UseVertical }));

    private void Refresh()
    {
        _loading = true;
        try
        {
            SystemName = _calibration.SystemName;
            IsEnabled = _calibration.IsEnabled;
            HorizontalIndex = (int)_calibration.Options.Horizontal;
            VerticalIndex = (int)_calibration.Options.Vertical;

            var result = _calibration.Result;
            Items.Clear();
            foreach (var cp in _calibration.ControlPoints)
                Items.Add(new ControlPointItem(cp, result?.Residuals.FirstOrDefault(r => r.Id == cp.Id), _calibration.Options, OnItemChanged));

            var used = _calibration.ControlPoints.Select(c => c.Name).ToHashSet();
            AvailablePoints.Clear();
            foreach (var p in _projects.Points.Where(p => !used.Contains(p.Name)))
                AvailablePoints.Add(p.Name);

            Summary = BuildSummary(result);
            var w = new List<string>();
            if (_calibration.Error is { } error)
                w.Add(error);
            if (result is not null)
                w.AddRange(result.Warnings);
            Warnings = string.Join("\n", w.Select(x => "• " + x));
            HasWarnings = w.Count > 0;
        }
        finally
        {
            _loading = false;
        }
    }

    private static string BuildSummary(CalibrationResult? r)
    {
        if (r is null)
            return "Добавете контролни точки: измерена точка от проекта и нейните известни координати.";

        var sb = new StringBuilder();
        sb.Append("Хоризонтално: ").Append(r.Horizontal switch
        {
            HorizontalMethod.Translation => "транслация",
            HorizontalMethod.Helmert => "Хелмерт",
            HorizontalMethod.Affine => "афинна",
            _ => "няма",
        }).Append($", {r.HorizontalPoints} т.");
        if (r.HorizontalSigma is { } hs)
            sb.Append($", σ {(hs * 100).ToString("0.0", Num)} cm");
        sb.AppendLine();

        if (r.HasHorizontal)
        {
            var rotationSeconds = r.Rotation * 180 / Math.PI * 3600;
            var (tx, ty) = r.Translation;
            if (r.Horizontal != HorizontalMethod.Translation)
                sb.AppendLine($"  мащаб {r.ScalePpm.ToString("+0.0;-0.0;0.0", Num)} ppm, ротация {rotationSeconds.ToString("+0.00;-0.00;0.00", Num)}″");
            sb.AppendLine($"  транслация X {tx.ToString("0.000", Num)}  Y {ty.ToString("0.000", Num)}");
        }

        sb.Append("Вертикално: ").Append(r.Vertical switch
        {
            VerticalMethod.Shift => "поправка",
            VerticalMethod.InclinedPlane => "наклонена равнина",
            _ => "няма",
        }).Append($", {r.VerticalPoints} т.");
        if (r.VerticalSigma is { } vs)
            sb.Append($", σ {(vs * 100).ToString("0.0", Num)} cm");
        if (r.HasVertical)
        {
            sb.AppendLine();
            sb.Append($"  поправка {r.HeightShift.ToString("+0.000;-0.000", Num)} m");
            if (r.Vertical == VerticalMethod.InclinedPlane)
                sb.Append($", наклон X {r.SlopePpm.X.ToString("+0.0;-0.0", Num)} Y {r.SlopePpm.Y.ToString("+0.0;-0.0", Num)} ppm");
        }
        return sb.ToString();
    }

    private static bool TryParseOptional(string? text, out double? value)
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
