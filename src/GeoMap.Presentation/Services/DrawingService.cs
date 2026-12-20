namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;

    /// <summary>
    /// The line or polygon being surveyed. Every point recorded while it is active becomes its next vertex; existing
    /// points are added by tapping them on the map. The draft is kept in preferences, so it survives the app being closed.
    /// All calls are on the main thread.
    /// </summary>
    public sealed class DrawingService
    {
        private const string DraftKey = "draw.draft"; // "<project path>|<kind>|<id,id,...>"

        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly List<long> vertices = [];
        private readonly ISettings settings;
        private string? draftProject;

        /// <summary>
        /// Creates the service, restores an unfinished drawing and follows project and point changes.
        /// </summary>
        /// <param name="projects">The projects, where drawings are saved.</param>
        /// <param name="calibration">The calibration, for measuring in the local system.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        public DrawingService(ProjectService projects, CalibrationService calibration, ISettings settings)
        {
            this.settings = settings;
            this.projects = projects;
            this.calibration = calibration;
            this.projects.PointAdded += (_, p) =>
            {
                if (IsActive)
                {
                    AddVertex(p);
                }
            };
            this.projects.CurrentChanged += (_, _) => RestoreDraft();
            this.projects.PointsChanged += (_, _) => DropMissingVertices();
            this.calibration.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
            RestoreDraft();
        }

        /// <summary>Raised when drawing starts or ends or a vertex is added or removed.</summary>
        public event EventHandler? Changed;

        /// <summary>What is being drawn; null when not drawing.</summary>
        public FeatureKind? Kind { get; private set; }

        /// <summary>Whether a line or polygon is being drawn.</summary>
        public bool IsActive => Kind is not null;

        /// <summary>The ids of the vertices so far, in order.</summary>
        public IReadOnlyList<long> VertexIds => vertices;

        /// <summary>The vertices so far as project points (missing ones left out).</summary>
        public IReadOnlyList<SurveyPoint> Vertices =>
            vertices.Select(projects.FindPoint).OfType<SurveyPoint>().ToList();

        /// <summary>Whether there are enough vertices to save the feature.</summary>
        public bool CanFinish => Kind is FeatureKind k && vertices.Count >= SurveyFeature.MinimumVertices(k);

        /// <summary>Starts drawing a line or polygon in the open project.</summary>
        /// <param name="kind">Line or polygon.</param>
        public void Start(FeatureKind kind)
        {
            if (projects.Current is null)
            {
                throw new InvalidOperationException(Strings.OpenOrCreateProject);
            }

            Kind = kind;
            draftProject = projects.Current.FilePath;
            vertices.Clear();
            SaveDraft();
        }

        /// <summary>Adds a vertex. The same point twice in a row is ignored (a double tap).</summary>
        /// <param name="p">The project point to add.</param>
        /// <returns>False when the point was ignored.</returns>
        public bool AddVertex(SurveyPoint p)
        {
            if (!IsActive || (vertices.Count > 0 && vertices[^1] == p.Id))
            {
                return false;
            }

            vertices.Add(p.Id);
            SaveDraft();
            return true;
        }

        /// <summary>Removes the last vertex.</summary>
        public void Undo()
        {
            if (vertices.Count == 0)
            {
                return;
            }

            vertices.RemoveAt(vertices.Count - 1);
            SaveDraft();
        }

        /// <summary>Stops drawing without saving.</summary>
        public void Cancel()
        {
            Kind = null;
            draftProject = null;
            vertices.Clear();
            SaveDraft();
        }

        /// <summary>Saves the drawing as a feature of the project and stops drawing.</summary>
        /// <param name="name">The feature's name.</param>
        /// <param name="code">The feature's code, if any.</param>
        /// <param name="description">The feature's description, if any.</param>
        /// <returns>The saved feature.</returns>
        public SurveyFeature Finish(string name, string? code, string? description)
        {
            if (Kind is not FeatureKind kind || !CanFinish)
            {
                throw new InvalidOperationException(Strings.NotEnoughVertices);
            }

            var saved = projects.AddFeature(new SurveyFeature
            {
                Kind = kind,
                Name = name,
                Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                PointIds = vertices.ToList(),
            });
            Cancel();
            return saved;
        }

        /// <summary>Vertices in the working plane: local when a calibration is applied, otherwise CCS2005.</summary>
        /// <param name="points">The vertex points.</param>
        /// <returns>The X, Y and H of each vertex.</returns>
        public IReadOnlyList<(double X, double Y)> PlaneVertices(IEnumerable<SurveyPoint> points)
        {
            return points.Select(p => calibration.ToLocal(p.X, p.Y) ?? (p.X, p.Y)).ToList();
        }

        /// <summary>
        /// Length (perimeter for a polygon), area and whether the outline crosses itself, in the local system when
        /// calibrated.
        /// </summary>
        /// <returns>The length in metres, the area in square metres (null for a line) and whether the polygon crosses itself.</returns>
        public (double Length, double? Area, bool SelfIntersecting) Measure()
        {
            var plane = PlaneVertices(Vertices);
            var polygon = Kind == FeatureKind.Polygon;
            var length = FeatureGeometry.Length(plane, polygon);
            return polygon
                ? (length, FeatureGeometry.Area(plane), FeatureGeometry.IsSelfIntersecting(plane))
                : (length, null, false);
        }

        /// <summary>Removes vertices whose points were deleted.</summary>
        private void DropMissingVertices()
        {
            // While another project is being opened its points are not this draft's.
            if (!IsActive || projects.Current?.FilePath != draftProject)
            {
                return;
            }

            if (vertices.RemoveAll(id => projects.FindPoint(id) is null) > 0)
            {
                SaveDraft();
            }
        }

        /// <summary>Keeps the drawing in the preferences, so it survives an app restart.</summary>
        private void SaveDraft()
        {
            if (Kind is FeatureKind k && draftProject is string project)
            {
                settings.Set(DraftKey, $"{project}|{(int)k}|{string.Join(",", vertices.Select(i => i.ToString(CultureInfo.InvariantCulture)))}");
            }
            else
            {
                settings.Remove(DraftKey);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Restores a drawing kept by <see cref="SaveDraft"/>, if it belongs to the open project.</summary>
        private void RestoreDraft()
        {
            Kind = null;
            draftProject = null;
            vertices.Clear();
            var draft = settings.Get(DraftKey, string.Empty);
            var parts = draft.Split('|');
            if (parts.Length == 3 && projects.Current?.FilePath == parts[0] && int.TryParse(parts[1], out var kind))
            {
                Kind = (FeatureKind)kind;
                draftProject = parts[0];
                foreach (var id in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && projects.FindPoint(v) is not null)
                    {
                        vertices.Add(v);
                    }
                }
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
