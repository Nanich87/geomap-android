using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeoMap.Core.Survey;
using GeoMap.Data;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace GeoMap.App.Services
{
    /// <summary>A project file in the list: path, name, number of points and last change.</summary>
    public sealed record ProjectInfo(string FilePath, string Name, int PointCount, DateTime Modified);

    /// <summary>
    /// Project files (GeoPackage) in the app's data folder, and the currently open project.
    /// Registered as a singleton. All calls are on the main thread.
    /// </summary>
    public sealed class ProjectService
    {
        private const string LastProjectKey = "project.lastPath";

        private readonly List<SurveyPoint> points = [];
        private readonly List<SurveyFeature> features = [];

        /// <summary>Creates the service; the last project is opened by <see cref="RestoreLast"/>.</summary>
        public ProjectService()
        {
            Directory.CreateDirectory(ProjectsDirectory);
        }

        /// <summary>Raised when a project is opened or closed.</summary>
        public event EventHandler? CurrentChanged;

        /// <summary>Raised when points are added, changed or deleted.</summary>
        public event EventHandler? PointsChanged;

        /// <summary>Raised when lines or polygons are added, changed or deleted.</summary>
        public event EventHandler? FeaturesChanged;

        /// <summary>A point was just recorded (the drawing tool appends it as a vertex).</summary>
        public event EventHandler<SurveyPoint>? PointAdded;

        /// <summary>The folder with the project files.</summary>
        public string ProjectsDirectory { get; } = Path.Combine(FileSystem.AppDataDirectory, "projects");

        /// <summary>The open project; null when none.</summary>
        public GeoPackageProject? Current { get; private set; }

        /// <summary>Points of the current project, in recording order.</summary>
        public IReadOnlyList<SurveyPoint> Points => points;

        /// <summary>Lines and polygons of the open project.</summary>
        public IReadOnlyList<SurveyFeature> Features => features;

        /// <summary>The projects in the folder, newest first; unreadable files are left out.</summary>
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

        /// <summary>Creates a project file with this name and opens it.</summary>
        public ProjectInfo Create(string name)
        {
            name = name.Trim();
            if (name.Length == 0)
            {
                throw new ArgumentException("Името е празно.", nameof(name));
            }

            var path = UniquePath(SafeFileName(name));
            var project = GeoPackageProject.Create(path, name);
            return new ProjectInfo(path, project.Name, 0, File.GetLastWriteTime(path));
        }

        /// <summary>Opens a project and remembers it for the next start.</summary>
        public void Open(string path)
        {
            var project = GeoPackageProject.Open(path);
            Current = project;
            Preferences.Default.Set(LastProjectKey, path);
            ReloadPoints();
            CurrentChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Closes the open project.</summary>
        public void Close()
        {
            Current = null;
            Preferences.Default.Remove(LastProjectKey);
            points.Clear();
            features.Clear();
            CurrentChanged?.Invoke(this, EventArgs.Empty);
            PointsChanged?.Invoke(this, EventArgs.Empty);
            FeaturesChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Opens the project used last time, if it is still there.</summary>
        public void RestoreLast()
        {
            var path = Preferences.Default.Get<string?>(LastProjectKey, null);
            if (path is null || !File.Exists(path))
            {
                return;
            }

            try
            {
                Open(path);
            }
            catch (Exception)
            {
                Preferences.Default.Remove(LastProjectKey);
            }
        }

        /// <summary>Deletes a project file, closing it first if it is open.</summary>
        public void Delete(string path)
        {
            if (Current?.FilePath == path)
            {
                Close();
            }

            File.Delete(path);
        }

        /// <summary>The suggested name for the next point.</summary>
        public string NextPointName()
        {
            return PointNaming.Next(Current?.LastPointName());
        }

        /// <summary>Saves a recorded point in the open project and raises the point events.</summary>
        public SurveyPoint AddPoint(SurveyPoint point)
        {
            var project = Current ?? throw new InvalidOperationException("Няма отворен проект.");
            var saved = project.AddPoint(point);
            points.Add(saved);
            PointsChanged?.Invoke(this, EventArgs.Empty);
            PointAdded?.Invoke(this, saved);
            return saved;
        }

        /// <summary>Deletes a point. Throws <see cref="InvalidOperationException"/> if a line or polygon uses it.</summary>
        public void DeletePoint(long id)
        {
            if (Current?.DeletePoint(id) == true)
            {
                points.RemoveAll(p => p.Id == id);
                PointsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>The open project's point with this id; null when there is none.</summary>
        public SurveyPoint? FindPoint(long id)
        {
            return points.FirstOrDefault(p => p.Id == id);
        }

        /// <summary>The feature's vertices as points; null if one is missing (should not happen: points are protected).</summary>
        public IReadOnlyList<SurveyPoint>? Vertices(SurveyFeature f)
        {
            var list = new List<SurveyPoint>(f.PointIds.Count);
            foreach (var id in f.PointIds)
            {
                if (FindPoint(id) is not { } p)
                {
                    return null;
                }

                list.Add(p);
            }

            return list;
        }

        /// <summary>The suggested name for the next line or polygon, e.g. "Линия 2".</summary>
        public string NextFeatureName(FeatureKind kind)
        {
            var last = Current?.LastFeatureName(kind);
            return last is null ? (kind == FeatureKind.Polygon ? "Полигон 1" : "Линия 1") : PointNaming.Next(last);
        }

        /// <summary>Saves a line or polygon in the open project.</summary>
        public SurveyFeature AddFeature(SurveyFeature feature)
        {
            var project = Current ?? throw new InvalidOperationException("Няма отворен проект.");
            var vertices = Vertices(feature) ?? throw new InvalidOperationException("Някой от върховете липсва.");
            var saved = project.AddFeature(feature, vertices);
            features.Add(saved);
            FeaturesChanged?.Invoke(this, EventArgs.Empty);
            return saved;
        }

        /// <summary>Changes a feature's name, code and description.</summary>
        public void UpdateFeatureAttributes(SurveyFeature f, string name, string? code, string? description)
        {
            Current?.UpdateFeatureAttributes(f.Kind, f.Id, name, code, description);
            var i = features.FindIndex(x => x.Kind == f.Kind && x.Id == f.Id);
            if (i >= 0)
            {
                features[i] = features[i] with { Name = name, Code = code, Description = description };
            }

            FeaturesChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Deletes a line or polygon (its points stay).</summary>
        public void DeleteFeature(SurveyFeature f)
        {
            if (Current?.DeleteFeature(f.Kind, f.Id) == true)
            {
                features.RemoveAll(x => x.Kind == f.Kind && x.Id == f.Id);
                FeaturesChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>A file name from a project name: invalid characters replaced by '_'.</summary>
        private static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
            var safe = new string(chars).Trim().Trim('.');
            if (safe.Length > 60)
            {
                safe = safe[..60];
            }

            return safe.Length == 0 ? "project" : safe;
        }

        /// <summary>Reads the points and features of the open project again.</summary>
        private void ReloadPoints()
        {
            points.Clear();
            features.Clear();
            if (Current is not null)
            {
                points.AddRange(Current.GetPoints());
                features.AddRange(Current.GetFeatures());
            }

            PointsChanged?.Invoke(this, EventArgs.Empty);
            FeaturesChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>A path in the folder that is not taken yet: "name.gpkg", "name 2.gpkg", …</summary>
        private string UniquePath(string baseName)
        {
            var path = Path.Combine(ProjectsDirectory, baseName + ".gpkg");
            for (var i = 2; File.Exists(path); i++)
            {
                path = Path.Combine(ProjectsDirectory, $"{baseName}-{i}.gpkg");
            }

            return path;
        }
    }
}
