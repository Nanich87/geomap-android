namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Export;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The projects page: list, new, open, share, delete, export, data and calibration.</summary>
    public sealed partial class ProjectsViewModel : ObservableObject
    {
        private static readonly (string Label, ExportFormat Format)[] Formats =
        [
            (Strings.ExportCsv, ExportFormat.Csv),
            (Strings.ExportTxt, ExportFormat.Pxyhc),
            (Strings.ExportDxf, ExportFormat.Dxf),
            (Strings.ExportGeoJson, ExportFormat.GeoJson),
            (Strings.ExportKml, ExportFormat.Kml),
        ];

        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly IDialogService dialogs;
        private readonly INavigationService navigation;
        private readonly IAppEnvironment environment;
        private readonly IShareService sharing;

        /// <summary>Creates the view model.</summary>
        /// <param name="projects">The projects.</param>
        /// <param name="calibration">The calibration, for the open project's system name.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="navigation">Opens the other pages.</param>
        /// <param name="environment">Where the app keeps its files.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        public ProjectsViewModel(ProjectService projects, CalibrationService calibration, IDialogService dialogs, INavigationService navigation, IAppEnvironment environment, IShareService sharing)
        {
            this.sharing = sharing;
            this.dialogs = dialogs;
            this.navigation = navigation;
            this.environment = environment;
            this.projects = projects;
            this.calibration = calibration;
            this.projects.CurrentChanged += (_, _) => Refresh();
            this.projects.PointsChanged += (_, _) => Refresh();
        }

        /// <summary>The open project's name and file, or that none is open.</summary>
        [ObservableProperty]
        public partial string CurrentText { get; set; } = Strings.NoOpenProject;

        /// <summary>Whether a project is open.</summary>
        [ObservableProperty]
        public partial bool HasCurrent { get; set; }

        /// <summary>The projects in the folder.</summary>
        public ObservableCollection<ProjectItem> Projects { get; } = [];

        /// <summary>"1 точка" or "n точки".</summary>
        /// <param name="n">The number of points.</param>
        /// <returns>The text.</returns>
        public static string Points(int n)
        {
            return n == 1 ? Strings.OnePoint : string.Format(CultureInfo.CurrentCulture, Strings.PointCount, n);
        }

        /// <summary>Lists the projects again.</summary>
        [RelayCommand]
        public void Refresh()
        {
            var current = projects.Current?.FilePath;
            Projects.Clear();
            foreach (var p in projects.List())
            {
                Projects.Add(new ProjectItem(p, p.FilePath == current));
            }

            HasCurrent = projects.Current is not null;
            CurrentText = projects.Current is Data.GeoPackageProject c
                ? string.Format(CultureInfo.CurrentCulture, Strings.OpenProjectStatus, c.Name, Points(projects.Points.Count))
                : Strings.NoOpenProject;
        }

        /// <summary>A file name from a project name.</summary>
        /// <param name="s">The project's name.</param>
        /// <returns>The name with characters that files cannot have replaced by '_'.</returns>
        private static string SafeFileName(string s)
        {
            var bad = Path.GetInvalidFileNameChars();
            return new string(s.Trim().Select(c => bad.Contains(c) || c == ' ' ? '_' : c).ToArray());
        }

        /// <summary>Opens the calibration page.</summary>
        [RelayCommand]
        private Task CalibrationAsync()
        {
            return navigation.GoToAsync("calibration");
        }

        /// <summary>Opens the control measurement page.</summary>
        [RelayCommand]
        private Task CheckAsync()
        {
            return navigation.GoToAsync("check");
        }

        /// <summary>Opens the import page.</summary>
        [RelayCommand]
        private Task ImportAsync()
        {
            return navigation.GoToAsync("import");
        }

        /// <summary>Opens the data page.</summary>
        [RelayCommand]
        private Task DataAsync()
        {
            return navigation.GoToAsync("data");
        }

        /// <summary>Asks for a format and coordinate system and shares the exported file.</summary>
        [RelayCommand]
        private async Task ExportAsync()
        {
            if (projects.Current is not Data.GeoPackageProject project)
            {
                return;
            }

            var points = projects.Points;
            if (points.Count == 0)
            {
                await dialogs.DisplayAlertAsync(Strings.Export, Strings.ProjectHasNoPoints, "OK");
                return;
            }

            var choice = await dialogs.DisplayActionSheetAsync(Strings.Format, Strings.Cancel, null, Formats.Select(f => f.Label).ToArray());
            var format = Formats.FirstOrDefault(f => f.Label == choice);
            if (format.Label is null)
            {
                return;
            }

            var options = new ExportOptions { ProjectName = project.Name };
            var name = project.Name;

            // GeoJSON and KML are always WGS 84 lon/lat; the plane system matters for the rest (and their attributes).
            if (calibration.IsApplied && calibration.Result is Core.Calibration.CalibrationResult r)
            {
                var named = !string.IsNullOrWhiteSpace(calibration.SystemName);
                var system = named ? calibration.SystemName : Strings.LocalLower;
                var grid = Strings.Ccs2005;
                var which = await dialogs.DisplayActionSheetAsync(
                    Strings.Coordinates,
                    Strings.Cancel,
                    null,
                    named ? string.Format(CultureInfo.CurrentCulture, Strings.LocalWithName, system) : Strings.Local,
                    grid);
                if (which is null || which == Strings.Cancel)
                {
                    return;
                }

                if (which != grid)
                {
                    options = options with
                    {
                        SystemName = system,
                        Coordinates = p =>
                        {
                            var (x, y) = r.HasHorizontal ? r.TransformHorizontal(p.X, p.Y) : (p.X, p.Y);
                            var h = r.HasVertical && p.EllipsoidalHeight is double eh ? r.TransformHeight(p.X, p.Y, eh) : p.H;
                            return new ExportCoordinates(x, y, h);
                        },
                    };
                    name += "_" + SafeFileName(system);
                }
            }

            try
            {
                var dir = Path.Combine(environment.CacheDirectory, "export");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, SafeFileName(name) + PointExporter.FileExtension(format.Format));
                var features = PointExporter.SupportsFeatures(format.Format)
                    ? projects.Features
                        .Select(f => projects.Vertices(f) is System.Collections.Generic.IReadOnlyList<Core.Survey.SurveyPoint> v ? new ExportFeature(f, v) : null)
                        .OfType<ExportFeature>().ToList()
                    : [];
                await File.WriteAllBytesAsync(path, PointExporter.Export(points, format.Format, options, features));
                await sharing.ShareFileAsync(path, $"{project.Name}: {Points(points.Count)}", PointExporter.MimeType(format.Format));
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.ExportError, ex.Message, "OK");
            }
        }

        /// <summary>Asks for a name and creates and opens a project.</summary>
        [RelayCommand]
        private async Task NewAsync()
        {
            var name = await dialogs.DisplayPromptAsync(
                Strings.NewProject,
                Strings.SiteName,
                Strings.Create,
                Strings.Cancel,
                placeholder: Strings.SiteNameExample);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            try
            {
                var info = projects.Create(name);
                projects.Open(info.FilePath);
                await navigation.GoToAsync("//map");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, ex.Message, "OK");
            }
        }

        /// <summary>Opens a project.</summary>
        /// <param name="item">The project's row.</param>
        [RelayCommand]
        private async Task OpenAsync(ProjectItem? item)
        {
            if (item is null)
            {
                return;
            }

            try
            {
                projects.Open(item.Info.FilePath);
                await navigation.GoToAsync("//map");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, string.Format(CultureInfo.CurrentCulture, Strings.CannotOpenProject, ex.Message), "OK");
            }
        }

        /// <summary>Shares a project's .gpkg file (opens in QGIS).</summary>
        /// <param name="item">The project's row.</param>
        [RelayCommand]
        private async Task ShareAsync(ProjectItem? item)
        {
            if (item is null)
            {
                return;
            }

            await sharing.ShareFileAsync(item.Info.FilePath, item.Name, "application/geopackage+sqlite3");
        }

        /// <summary>Deletes a project after asking.</summary>
        /// <param name="item">The project's row.</param>
        [RelayCommand]
        private async Task DeleteAsync(ProjectItem? item)
        {
            if (item is null)
            {
                return;
            }

            var ok = await dialogs.DisplayAlertAsync(
                Strings.Deleting,
                string.Format(CultureInfo.CurrentCulture, Strings.DeleteProjectQuestion, item.Name, item.Info.PointCount),
                Strings.Delete,
                Strings.Cancel);
            if (!ok)
            {
                return;
            }

            projects.Delete(item.Info.FilePath);
            Refresh();
        }
    }
}
