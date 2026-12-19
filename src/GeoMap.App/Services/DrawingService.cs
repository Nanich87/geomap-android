using System.Globalization;
using GeoMap.Core.Survey;

namespace GeoMap.App.Services;

/// <summary>
/// The line or polygon being surveyed. Every point recorded while it is active becomes its next vertex; existing
/// points are added by tapping them on the map. The draft is kept in preferences, so it survives the app being closed.
/// All calls are on the main thread.
/// </summary>
public sealed class DrawingService
{
    private const string DraftKey = "draw.draft"; // "<project path>|<kind>|<id,id,...>"

    private readonly ProjectService _projects;
    private readonly CalibrationService _calibration;
    private readonly List<long> _vertices = [];
    private string? _draftProject;

    public DrawingService(ProjectService projects, CalibrationService calibration)
    {
        _projects = projects;
        _calibration = calibration;
        _projects.PointAdded += (_, p) =>
        {
            if (IsActive)
                AddVertex(p);
        };
        _projects.CurrentChanged += (_, _) => RestoreDraft();
        _projects.PointsChanged += (_, _) => DropMissingVertices();
        _calibration.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        RestoreDraft();
    }

    public FeatureKind? Kind { get; private set; }
    public bool IsActive => Kind is not null;
    public IReadOnlyList<long> VertexIds => _vertices;

    public event EventHandler? Changed;

    public IReadOnlyList<SurveyPoint> Vertices =>
        _vertices.Select(_projects.FindPoint).OfType<SurveyPoint>().ToList();

    public void Start(FeatureKind kind)
    {
        if (_projects.Current is null)
            throw new InvalidOperationException("Отворете или създайте проект от „Проекти“.");
        Kind = kind;
        _draftProject = _projects.Current.FilePath;
        _vertices.Clear();
        SaveDraft();
    }

    /// <summary>Adds a vertex. The same point twice in a row is ignored (a double tap).</summary>
    public bool AddVertex(SurveyPoint p)
    {
        if (!IsActive || (_vertices.Count > 0 && _vertices[^1] == p.Id))
            return false;
        _vertices.Add(p.Id);
        SaveDraft();
        return true;
    }

    public void Undo()
    {
        if (_vertices.Count == 0)
            return;
        _vertices.RemoveAt(_vertices.Count - 1);
        SaveDraft();
    }

    public void Cancel()
    {
        Kind = null;
        _draftProject = null;
        _vertices.Clear();
        SaveDraft();
    }

    public bool CanFinish => Kind is { } k && _vertices.Count >= SurveyFeature.MinimumVertices(k);

    public SurveyFeature Finish(string name, string? code, string? description)
    {
        if (Kind is not { } kind || !CanFinish)
            throw new InvalidOperationException("Няма достатъчно върхове.");
        var saved = _projects.AddFeature(new SurveyFeature
        {
            Kind = kind,
            Name = name,
            Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            PointIds = _vertices.ToList(),
        });
        Cancel();
        return saved;
    }

    /// <summary>Vertices in the working plane: local when a calibration is applied, otherwise CCS2005.</summary>
    public IReadOnlyList<(double X, double Y)> PlaneVertices(IEnumerable<SurveyPoint> points) =>
        points.Select(p => _calibration.ToLocal(p.X, p.Y) ?? (p.X, p.Y)).ToList();

    public (double Length, double? Area, bool SelfIntersecting) Measure()
    {
        var plane = PlaneVertices(Vertices);
        var polygon = Kind == FeatureKind.Polygon;
        var length = FeatureGeometry.Length(plane, polygon);
        return polygon
            ? (length, FeatureGeometry.Area(plane), FeatureGeometry.IsSelfIntersecting(plane))
            : (length, null, false);
    }

    private void DropMissingVertices()
    {
        // While another project is being opened its points are not this draft's.
        if (!IsActive || _projects.Current?.FilePath != _draftProject)
            return;
        if (_vertices.RemoveAll(id => _projects.FindPoint(id) is null) > 0)
            SaveDraft();
    }

    private void SaveDraft()
    {
        if (Kind is { } k && _draftProject is { } project)
            Preferences.Default.Set(DraftKey, $"{project}|{(int)k}|{string.Join(",", _vertices.Select(i => i.ToString(CultureInfo.InvariantCulture)))}");
        else
            Preferences.Default.Remove(DraftKey);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RestoreDraft()
    {
        Kind = null;
        _draftProject = null;
        _vertices.Clear();
        var draft = Preferences.Default.Get(DraftKey, "");
        var parts = draft.Split('|');
        if (parts.Length == 3 && _projects.Current?.FilePath == parts[0] && int.TryParse(parts[1], out var kind))
        {
            Kind = (FeatureKind)kind;
            _draftProject = parts[0];
            foreach (var id in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && _projects.FindPoint(v) is not null)
                    _vertices.Add(v);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
