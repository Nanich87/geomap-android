using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using GeoMap.Core.Survey;

namespace GeoMap.App.ViewModels;

public enum DataFilter
{
    Points,
    Lines,
    Polygons,
}

public sealed record DataItem(string Icon, string Name, string Details, SurveyPoint? Point, SurveyFeature? Feature)
{
    public bool IsPoint => Point is not null;
}

/// <summary>The project's points, lines and polygons as lists: details, stakeout, rename, delete.</summary>
public sealed partial class DataViewModel : ObservableObject
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    private readonly ProjectService _projects;
    private readonly CalibrationService _calibration;
    private readonly StakeoutService _stakeout;

    public DataViewModel(ProjectService projects, CalibrationService calibration, StakeoutService stakeout)
    {
        _projects = projects;
        _calibration = calibration;
        _stakeout = stakeout;
        _projects.PointsChanged += (_, _) => Refresh();
        _projects.FeaturesChanged += (_, _) => Refresh();
        _calibration.Changed += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<DataItem> Items { get; } = [];

    [ObservableProperty] private DataFilter filter = DataFilter.Points;
    [ObservableProperty] private string pointsTab = "";
    [ObservableProperty] private string linesTab = "";
    [ObservableProperty] private string polygonsTab = "";
    [ObservableProperty] private string emptyText = "";
    [ObservableProperty] private string summaryText = "";

    public bool IsPoints => Filter == DataFilter.Points;
    public bool IsLines => Filter == DataFilter.Lines;
    public bool IsPolygons => Filter == DataFilter.Polygons;

    partial void OnFilterChanged(DataFilter value)
    {
        OnPropertyChanged(nameof(IsPoints));
        OnPropertyChanged(nameof(IsLines));
        OnPropertyChanged(nameof(IsPolygons));
        Refresh();
    }

    [RelayCommand]
    private void ShowPoints() => Filter = DataFilter.Points;

    [RelayCommand]
    private void ShowLines() => Filter = DataFilter.Lines;

    [RelayCommand]
    private void ShowPolygons() => Filter = DataFilter.Polygons;

    private bool Local => _calibration.IsApplied && _calibration.Result?.HasHorizontal == true;

    private (double X, double Y) Plane(SurveyPoint p) => _calibration.ToLocal(p.X, p.Y) ?? (p.X, p.Y);

    public void Refresh()
    {
        var points = _projects.Points;
        var lines = _projects.Features.Where(f => f.Kind == FeatureKind.Line).ToList();
        var polygons = _projects.Features.Where(f => f.Kind == FeatureKind.Polygon).ToList();
        PointsTab = $"Точки ({points.Count})";
        LinesTab = $"Линии ({lines.Count})";
        PolygonsTab = $"Полигони ({polygons.Count})";

        Items.Clear();
        switch (Filter)
        {
            case DataFilter.Points:
                foreach (var p in points.Reverse())
                    Items.Add(new DataItem(Icons.CircleDot, p.Name, PointDetails(p), p, null));
                EmptyText = "Няма точки. Запишете с ＋ на картата.";
                SummaryText = "";
                break;
            case DataFilter.Lines:
            {
                double total = 0;
                foreach (var f in lines.AsEnumerable().Reverse())
                {
                    var (details, length, _) = FeatureDetails(f);
                    total += length;
                    Items.Add(new DataItem(Icons.BezierCurve, f.Name, details, null, f));
                }
                EmptyText = "Няма линии. Започнете от бутона за чертане на картата.";
                SummaryText = lines.Count > 0 ? $"Обща дължина {total.ToString("0.00", Num)} m{(Local ? " (лок.)" : "")}" : "";
                break;
            }
            case DataFilter.Polygons:
            {
                double total = 0;
                foreach (var f in polygons.AsEnumerable().Reverse())
                {
                    var (details, _, area) = FeatureDetails(f);
                    total += area ?? 0;
                    Items.Add(new DataItem(Icons.DrawPolygon, f.Name, details, null, f));
                }
                EmptyText = "Няма полигони. Започнете от бутона за чертане на картата.";
                SummaryText = polygons.Count > 0 ? $"Обща площ {DrawingViewModel.Area(total)}{(Local ? " (лок.)" : "")}" : "";
                break;
            }
        }
    }

    private string PointDetails(SurveyPoint p)
    {
        var (x, y) = Plane(p);
        var h = p.EllipsoidalHeight is { } eh && _calibration.ToLocalHeight(p.X, p.Y, eh) is { } lh ? lh : p.H;
        var parts = new List<string>
        {
            $"X {x.ToString("0.000", Num)}  Y {y.ToString("0.000", Num)}" + (h is { } hv ? $"  H {hv.ToString("0.000", Num)}" : ""),
        };
        var info = p.Quality.ToDisplayText();
        if (p.HorizontalAccuracy is { } acc)
            info += $" · ±{(acc * 100).ToString("0.0", Num)} cm";
        if (!string.IsNullOrWhiteSpace(p.Code))
            info += $" · {p.Code}";
        parts.Add(info);
        return string.Join("\n", parts);
    }

    private (string Details, double Length, double? Area) FeatureDetails(SurveyFeature f)
    {
        if (_projects.Vertices(f) is not { } v)
            return ("липсват върхове", 0, null);
        var plane = v.Select(Plane).ToList();
        var polygon = f.Kind == FeatureKind.Polygon;
        var length = FeatureGeometry.Length(plane, polygon);
        var n = v.Count;
        var code = string.IsNullOrWhiteSpace(f.Code) ? "" : $" · {f.Code}";
        var vertices = string.Join(", ", v.Select(p => p.Name));
        if (polygon)
        {
            var area = FeatureGeometry.Area(plane);
            return ($"{DrawingViewModel.Area(area)} · P {length.ToString("0.00", Num)} m{code}\n{n} върха: {vertices}", length, area);
        }
        return ($"{length.ToString("0.00", Num)} m{code}\n{n} върха: {vertices}", length, null);
    }

    [RelayCommand]
    private async Task StakeoutAsync(DataItem? item)
    {
        if (item?.Point is not { } p)
            return;
        _stakeout.SetTarget(p);
        await Shell.Current.GoToAsync("//stakeout");
    }

    [RelayCommand]
    private async Task EditAsync(DataItem? item)
    {
        if (item?.Feature is not { } f)
            return;
        var name = await Shell.Current.DisplayPromptAsync("Име", "Ново име:", "Напред", "Отказ", initialValue: f.Name, maxLength: 80);
        if (string.IsNullOrWhiteSpace(name))
            return;
        var code = await Shell.Current.DisplayPromptAsync("Код", "Код (по избор):", "Запази", "Отказ", initialValue: f.Code ?? "", maxLength: 40);
        if (code is null)
            return;
        _projects.UpdateFeatureAttributes(f, name.Trim(), string.IsNullOrWhiteSpace(code) ? null : code.Trim(), f.Description);
    }

    [RelayCommand]
    private async Task DeleteAsync(DataItem? item)
    {
        if (item is null)
            return;
        try
        {
            if (item.Point is { } p)
            {
                if (await Shell.Current.DisplayAlertAsync("Изтриване", $"Да изтрия ли точка {p.Name}?", "Изтрий", "Отказ"))
                    _projects.DeletePoint(p.Id);
            }
            else if (item.Feature is { } f)
            {
                var what = f.Kind == FeatureKind.Polygon ? "полигон" : "линия";
                if (await Shell.Current.DisplayAlertAsync("Изтриване", $"Да изтрия ли {what} „{f.Name}“? Точките-върхове остават.", "Изтрий", "Отказ"))
                    _projects.DeleteFeature(f);
            }
        }
        catch (InvalidOperationException ex)
        {
            await Shell.Current.DisplayAlertAsync("Не може да се изтрие", ex.Message, "OK");
        }
    }
}
