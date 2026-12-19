namespace GeoMap.App.ViewModels
{
    using System;
    using System.Collections.ObjectModel;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.App.Services;
    using GeoMap.Core.Export;
    using Microsoft.Maui.ApplicationModel.DataTransfer;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Graphics;
    using Microsoft.Maui.Storage;

    /// <summary>The projects page: list, new, open, share, delete, export, data and calibration.</summary>
    public sealed partial class ProjectsViewModel : ObservableObject
    {
        private static readonly (string Label, ExportFormat Format)[] Formats =
        [
            ("CSV: точки, всички атрибути", ExportFormat.Csv),
            ("TXT: точки, номер X Y H код", ExportFormat.Pxyhc),
            ("DXF (AutoCAD): точки, линии, полигони", ExportFormat.Dxf),
            ("GeoJSON: точки, линии, полигони", ExportFormat.GeoJson),
            ("KML (Google Earth): точки, линии, полигони", ExportFormat.Kml),
        ];

        private readonly ProjectService projects;
        private readonly CalibrationService calibration;

        /// <summary>Creates the view model.</summary>
        /// <param name="projects">The projects.</param>
        /// <param name="calibration">The calibration, for the open project's system name.</param>
        public ProjectsViewModel(ProjectService projects, CalibrationService calibration)
        {
            this.projects = projects;
            this.calibration = calibration;
            this.projects.CurrentChanged += (_, _) => Refresh();
            this.projects.PointsChanged += (_, _) => Refresh();
        }

        /// <summary>The open project's name and file, or that none is open.</summary>
        [ObservableProperty]
        public partial string CurrentText { get; set; } = "Няма отворен проект.";

        /// <summary>Whether a project is open.</summary>
        [ObservableProperty]
        public partial bool HasCurrent { get; set; }

        /// <summary>The projects in the folder.</summary>
        public ObservableCollection<ProjectItem> Projects { get; } = [];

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
                ? $"Отворен: {c.Name} ({Points(projects.Points.Count)})"
                : "Няма отворен проект.";
        }

        /// <summary>"1 точка" or "n точки".</summary>
        /// <param name="n">The number of points.</param>
        /// <returns>The text.</returns>
        internal static string Points(int n)
        {
            return n == 1 ? "1 точка" : $"{n} точки";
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
            return Shell.Current.GoToAsync("calibration");
        }

        /// <summary>Opens the data page.</summary>
        [RelayCommand]
        private Task DataAsync()
        {
            return Shell.Current.GoToAsync("data");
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
                await Shell.Current.DisplayAlertAsync("Експорт", "Проектът няма точки.", "OK");
                return;
            }

            var choice = await Shell.Current.DisplayActionSheetAsync("Формат", "Отказ", null, Formats.Select(f => f.Label).ToArray());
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
                var system = named ? calibration.SystemName : "локална";
                const string grid = "КС 2005";
                var which = await Shell.Current.DisplayActionSheetAsync(
                    "Координати",
                    "Отказ",
                    null,
                    named ? $"Локална ({system})" : "Локална",
                    grid);
                if (which is null or "Отказ")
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
                var dir = Path.Combine(FileSystem.CacheDirectory, "export");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, SafeFileName(name) + PointExporter.FileExtension(format.Format));
                var features = PointExporter.SupportsFeatures(format.Format)
                    ? projects.Features
                        .Select(f => projects.Vertices(f) is System.Collections.Generic.IReadOnlyList<Core.Survey.SurveyPoint> v ? new ExportFeature(f, v) : null)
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

        /// <summary>Asks for a name and creates and opens a project.</summary>
        [RelayCommand]
        private async Task NewAsync()
        {
            var name = await Shell.Current.DisplayPromptAsync(
                "Нов проект",
                "Име на обекта:",
                "Създай",
                "Отказ",
                placeholder: "напр. УПИ III-125, кв. 14");
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            try
            {
                var info = projects.Create(name);
                projects.Open(info.FilePath);
                await Shell.Current.GoToAsync("//map");
            }
            catch (Exception ex)
            {
                await Shell.Current.DisplayAlertAsync("Грешка", ex.Message, "OK");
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
                await Shell.Current.GoToAsync("//map");
            }
            catch (Exception ex)
            {
                await Shell.Current.DisplayAlertAsync("Грешка", $"Проектът не може да се отвори: {ex.Message}", "OK");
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

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = item.Name,
                File = new ShareFile(item.Info.FilePath, "application/geopackage+sqlite3"),
            });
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

            var ok = await Shell.Current.DisplayAlertAsync(
                "Изтриване",
                $"Да се изтрие ли проектът „{item.Name}“ с {item.Info.PointCount} точки? Това не може да се върне.",
                "Изтрий",
                "Отказ");
            if (!ok)
            {
                return;
            }

            projects.Delete(item.Info.FilePath);
            Refresh();
        }
    }
}
