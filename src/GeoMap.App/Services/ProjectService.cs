using GeoMap.Core.Survey;
using GeoMap.Data;

namespace GeoMap.App.Services;

public sealed record ProjectInfo(string FilePath, string Name, int PointCount, DateTime Modified);

/// <summary>
/// Project files (GeoPackage) in the app's data folder, and the currently open project.
/// Registered as a singleton. All calls are on the main thread.
/// </summary>
public sealed class ProjectService
{
    private const string LastProjectKey = "project.lastPath";

    private readonly List<SurveyPoint> _points = [];
    private readonly List<SurveyFeature> _features = [];

    public ProjectService()
    {
        Directory.CreateDirectory(ProjectsDirectory);
    }

    public string ProjectsDirectory { get; } = Path.Combine(FileSystem.AppDataDirectory, "projects");

    public GeoPackageProject? Current { get; private set; }

    /// <summary>Points of the current project, in recording order.</summary>
    public IReadOnlyList<SurveyPoint> Points => _points;
    public IReadOnlyList<SurveyFeature> Features => _features;

    public event EventHandler? CurrentChanged;
    public event EventHandler? PointsChanged;
    public event EventHandler? FeaturesChanged;

    /// <summary>A point was just recorded (the drawing tool appends it as a vertex).</summary>
    public event EventHandler<SurveyPoint>? PointAdded;

    public IReadOnlyList<ProjectInfo> List()
    {
        var list = new List<ProjectInfo>();
        foreach (var path in Directory.EnumerateFiles(ProjectsDirectory, "*.gpkg"))
        {
            try
            {
                var p = GeoPackageProject.Open(path);
                list.Add(new ProjectInfo(path, p.Name, p.CountPoints(), File.GetLastWriteTime(path)));
            }
            catch (Exception)
            {
                // Not a GeoMap project, or damaged: skip it rather than break the list.
            }
        }
        return list.OrderByDescending(p => p.Modified).ToList();
    }

    public ProjectInfo Create(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
            throw new ArgumentException("Името е празно.", nameof(name));

        var path = UniquePath(SafeFileName(name));
        var project = GeoPackageProject.Create(path, name);
        return new ProjectInfo(path, project.Name, 0, File.GetLastWriteTime(path));
    }

    public void Open(string path)
    {
        var project = GeoPackageProject.Open(path);
        Current = project;
        Preferences.Default.Set(LastProjectKey, path);
        ReloadPoints();
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Close()
    {
        Current = null;
        Preferences.Default.Remove(LastProjectKey);
        _points.Clear();
        _features.Clear();
        CurrentChanged?.Invoke(this, EventArgs.Empty);
        PointsChanged?.Invoke(this, EventArgs.Empty);
        FeaturesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the project used last time, if it is still there.</summary>
    public void RestoreLast()
    {
        var path = Preferences.Default.Get<string?>(LastProjectKey, null);
        if (path is null || !File.Exists(path))
            return;
        try
        {
            Open(path);
        }
        catch (Exception)
        {
            Preferences.Default.Remove(LastProjectKey);
        }
    }

    public void Delete(string path)
    {
        if (Current?.FilePath == path)
            Close();
        File.Delete(path);
    }

    public string NextPointName() => PointNaming.Next(Current?.LastPointName());

    public SurveyPoint AddPoint(SurveyPoint point)
    {
        var project = Current ?? throw new InvalidOperationException("Няма отворен проект.");
        var saved = project.AddPoint(point);
        _points.Add(saved);
        PointsChanged?.Invoke(this, EventArgs.Empty);
        PointAdded?.Invoke(this, saved);
        return saved;
    }

    /// <summary>Deletes a point. Throws <see cref="InvalidOperationException"/> if a line or polygon uses it.</summary>
    public void DeletePoint(long id)
    {
        if (Current?.DeletePoint(id) == true)
        {
            _points.RemoveAll(p => p.Id == id);
            PointsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public SurveyPoint? FindPoint(long id) => _points.FirstOrDefault(p => p.Id == id);

    /// <summary>The feature's vertices as points; null if one is missing (should not happen: points are protected).</summary>
    public IReadOnlyList<SurveyPoint>? Vertices(SurveyFeature f)
    {
        var list = new List<SurveyPoint>(f.PointIds.Count);
        foreach (var id in f.PointIds)
        {
            if (FindPoint(id) is not { } p)
                return null;
            list.Add(p);
        }
        return list;
    }

    public string NextFeatureName(FeatureKind kind)
    {
        var last = Current?.LastFeatureName(kind);
        return last is null ? (kind == FeatureKind.Polygon ? "Полигон 1" : "Линия 1") : PointNaming.Next(last);
    }

    public SurveyFeature AddFeature(SurveyFeature feature)
    {
        var project = Current ?? throw new InvalidOperationException("Няма отворен проект.");
        var vertices = Vertices(feature) ?? throw new InvalidOperationException("Някой от върховете липсва.");
        var saved = project.AddFeature(feature, vertices);
        _features.Add(saved);
        FeaturesChanged?.Invoke(this, EventArgs.Empty);
        return saved;
    }

    public void UpdateFeatureAttributes(SurveyFeature f, string name, string? code, string? description)
    {
        Current?.UpdateFeatureAttributes(f.Kind, f.Id, name, code, description);
        var i = _features.FindIndex(x => x.Kind == f.Kind && x.Id == f.Id);
        if (i >= 0)
            _features[i] = _features[i] with { Name = name, Code = code, Description = description };
        FeaturesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteFeature(SurveyFeature f)
    {
        if (Current?.DeleteFeature(f.Kind, f.Id) == true)
        {
            _features.RemoveAll(x => x.Kind == f.Kind && x.Id == f.Id);
            FeaturesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ReloadPoints()
    {
        _points.Clear();
        _features.Clear();
        if (Current is not null)
        {
            _points.AddRange(Current.GetPoints());
            _features.AddRange(Current.GetFeatures());
        }
        PointsChanged?.Invoke(this, EventArgs.Empty);
        FeaturesChanged?.Invoke(this, EventArgs.Empty);
    }

    private string UniquePath(string baseName)
    {
        var path = Path.Combine(ProjectsDirectory, baseName + ".gpkg");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(ProjectsDirectory, $"{baseName}-{i}.gpkg");
        return path;
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var safe = new string(chars).Trim().Trim('.');
        if (safe.Length > 60)
            safe = safe[..60];
        return safe.Length == 0 ? "project" : safe;
    }
}
