using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Export;

namespace GeoMap.App.ViewModels;

public sealed record ProjectItem(ProjectInfo Info, bool IsCurrent)
{
    public string Name => Info.Name;
    public string Details => $"{ProjectsViewModel.Points(Info.PointCount)} · {Info.Modified:dd.MM.yyyy HH:mm}";
    public string Marker => IsCurrent ? "● отворен" : "";
}

public sealed partial class ProjectsViewModel : ObservableObject
{
    private readonly ProjectService _projects;
    private readonly CalibrationService _calibration;

    private static readonly (string Label, ExportFormat Format)[] Formats =
    [
        ("CSV: точки, всички атрибути", ExportFormat.Csv),
        ("TXT: точки, номер X Y H код", ExportFormat.Pxyhc),
        ("DXF (AutoCAD): точки, линии, полигони", ExportFormat.Dxf),
        ("GeoJSON: точки, линии, полигони", ExportFormat.GeoJson),
        ("KML (Google Earth): точки, линии, полигони", ExportFormat.Kml),
    ];

    public ProjectsViewModel(ProjectService projects, CalibrationService calibration)
    {
        _projects = projects;
        _calibration = calibration;
        _projects.CurrentChanged += (_, _) => Refresh();
        _projects.PointsChanged += (_, _) => Refresh();
    }

    public ObservableCollection<ProjectItem> Projects { get; } = [];

    [ObservableProperty] private string currentText = "Няма отворен проект.";
    [ObservableProperty] private bool hasCurrent;

    [RelayCommand]
    private Task CalibrationAsync() => Shell.Current.GoToAsync("calibration");

    [RelayCommand]
    private Task DataAsync() => Shell.Current.GoToAsync("data");

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (_projects.Current is not { } project)
            return;
        var points = _projects.Points;
        if (points.Count == 0)
        {
            await Shell.Current.DisplayAlertAsync("Експорт", "Проектът няма точки.", "OK");
            return;
        }

        var choice = await Shell.Current.DisplayActionSheetAsync("Формат", "Отказ", null, Formats.Select(f => f.Label).ToArray());
        var format = Formats.FirstOrDefault(f => f.Label == choice);
        if (format.Label is null)
            return;

        var options = new ExportOptions { ProjectName = project.Name };
        var name = project.Name;
        // GeoJSON and KML are always WGS 84 lon/lat; the plane system matters for the rest (and their attributes).
        if (_calibration.IsApplied && _calibration.Result is { } r)
        {
            var named = !string.IsNullOrWhiteSpace(_calibration.SystemName);
            var system = named ? _calibration.SystemName : "локална";
            const string grid = "КС 2005";
            var which = await Shell.Current.DisplayActionSheetAsync("Координати", "Отказ", null,
                named ? $"Локална ({system})" : "Локална", grid);
            if (which is null or "Отказ")
                return;
            if (which != grid)
            {
                options = options with
                {
                    SystemName = system,
                    Coordinates = p =>
                    {
                        var (x, y) = r.HasHorizontal ? r.TransformHorizontal(p.X, p.Y) : (p.X, p.Y);
                        var h = r.HasVertical && p.EllipsoidalHeight is { } eh ? r.TransformHeight(p.X, p.Y, eh) : p.H;
                        return new ExportCoordinates(x, y, h);
                    },
                };
                name += "_" + SafeFileName(system);
            }
        }

        try
        {
            var dir = Path.Combine(FileSystem.CacheDirectory, "export");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, SafeFileName(name) + PointExporter.FileExtension(format.Format));
            var features = PointExporter.SupportsFeatures(format.Format)
                ? _projects.Features
                    .Select(f => _projects.Vertices(f) is { } v ? new ExportFeature(f, v) : null)
                    .OfType<ExportFeature>().ToList()
                : [];
            await File.WriteAllBytesAsync(path, PointExporter.Export(points, format.Format, options, features));
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = $"{project.Name}: {Points(points.Count)}",
                File = new ShareFile(path, PointExporter.MimeType(format.Format)),
            });
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка при експорт", ex.Message, "OK");
        }
    }

    private static string SafeFileName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(s.Trim().Select(c => bad.Contains(c) || c == ' ' ? '_' : c).ToArray());
    }

    internal static string Points(int n) => n == 1 ? "1 точка" : $"{n} точки";

    [RelayCommand]
    public void Refresh()
    {
        var current = _projects.Current?.FilePath;
        Projects.Clear();
        foreach (var p in _projects.List())
            Projects.Add(new ProjectItem(p, p.FilePath == current));

        HasCurrent = _projects.Current is not null;
        CurrentText = _projects.Current is { } c
            ? $"Отворен: {c.Name} ({Points(_projects.Points.Count)})"
            : "Няма отворен проект.";
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        var name = await Shell.Current.DisplayPromptAsync("Нов проект", "Име на обекта:", "Създай", "Отказ",
            placeholder: "напр. УПИ III-125, кв. 14");
        if (string.IsNullOrWhiteSpace(name))
            return;

        try
        {
            var info = _projects.Create(name);
            _projects.Open(info.FilePath);
            await Shell.Current.GoToAsync("//map");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка", ex.Message, "OK");
        }
    }

    [RelayCommand]
    private async Task OpenAsync(ProjectItem? item)
    {
        if (item is null)
            return;
        try
        {
            _projects.Open(item.Info.FilePath);
            await Shell.Current.GoToAsync("//map");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка", $"Проектът не може да се отвори: {ex.Message}", "OK");
        }
    }

    [RelayCommand]
    private async Task ShareAsync(ProjectItem? item)
    {
        if (item is null)
            return;
        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = item.Name,
            File = new ShareFile(item.Info.FilePath, "application/geopackage+sqlite3"),
        });
    }

    [RelayCommand]
    private async Task DeleteAsync(ProjectItem? item)
    {
        if (item is null)
            return;
        var ok = await Shell.Current.DisplayAlertAsync(
            "Изтриване",
            $"Да се изтрие ли проектът „{item.Name}“ с {item.Info.PointCount} точки? Това не може да се върне.",
            "Изтрий", "Отказ");
        if (!ok)
            return;

        _projects.Delete(item.Info.FilePath);
        Refresh();
    }
}
