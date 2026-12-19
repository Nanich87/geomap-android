using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using GeoMap.Core.Survey;
using Microsoft.Maui.Controls;

namespace GeoMap.App.ViewModels
{
    /// <summary>Which list the data page shows.</summary>
    public enum DataFilter
    {
        Points,
        Lines,
        Polygons,
    }

    /// <summary>One row of the data page: a point or a feature with its icon and details.</summary>
    public sealed record DataItem(string Icon, string Name, string Details, SurveyPoint? Point, SurveyFeature? Feature)
    {
        /// <summary>Whether the row is a point (it can be staked out).</summary>
        public bool IsPoint => Point is not null;
    }

    /// <summary>The project's points, lines and polygons as lists: details, stakeout, rename, delete.</summary>
    public sealed partial class DataViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly StakeoutService stakeout;

        [ObservableProperty] private DataFilter filter = DataFilter.Points;
        [ObservableProperty] private string pointsTab = "";
        [ObservableProperty] private string linesTab = "";
        [ObservableProperty] private string polygonsTab = "";
        [ObservableProperty] private string emptyText = "";
        [ObservableProperty] private string summaryText = "";

        /// <summary>Creates the view model and follows project changes.</summary>
        public DataViewModel(ProjectService projects, CalibrationService calibration, StakeoutService stakeout)
        {
            this.projects = projects;
            this.calibration = calibration;
            this.stakeout = stakeout;
            this.projects.PointsChanged += (_, _) => Refresh();
            this.projects.FeaturesChanged += (_, _) => Refresh();
            this.calibration.Changed += (_, _) => Refresh();
            Refresh();
        }

        /// <summary>The rows of the chosen list.</summary>
        public ObservableCollection<DataItem> Items { get; } = [];

        /// <summary>Whether the points are shown.</summary>
        public bool IsPoints => Filter == DataFilter.Points;

        /// <summary>Whether the lines are shown.</summary>
        public bool IsLines => Filter == DataFilter.Lines;

        /// <summary>Whether the polygons are shown.</summary>
        public bool IsPolygons => Filter == DataFilter.Polygons;

        private bool Local => calibration.IsApplied && calibration.Result?.HasHorizontal == true;

        /// <summary>Rebuilds the rows and the totals from the open project.</summary>
        public void Refresh()
        {
            var points = projects.Points;
            var lines = projects.Features.Where(f => f.Kind == FeatureKind.Line).ToList();
            var polygons = projects.Features.Where(f => f.Kind == FeatureKind.Polygon).ToList();
            PointsTab = $"Точки ({points.Count})";
            LinesTab = $"Линии ({lines.Count})";
            PolygonsTab = $"Полигони ({polygons.Count})";

            Items.Clear();
            switch (Filter)
            {
                case DataFilter.Points:
                    foreach (var p in points.Reverse())
                    {
                        Items.Add(new DataItem(Icons.CircleDot, p.Name, PointDetails(p), p, null));
                    }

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

        /// <summary>Updates the tab states and the rows for the chosen list.</summary>
        partial void OnFilterChanged(DataFilter value)
        {
            OnPropertyChanged(nameof(IsPoints));
            OnPropertyChanged(nameof(IsLines));
            OnPropertyChanged(nameof(IsPolygons));
            Refresh();
        }

        /// <summary>Shows the points.</summary>
        [RelayCommand]
        private void ShowPoints()
        {
            Filter = DataFilter.Points;
        }

        /// <summary>Shows the lines.</summary>
        [RelayCommand]
        private void ShowLines()
        {
            Filter = DataFilter.Lines;
        }

        /// <summary>Shows the polygons.</summary>
        [RelayCommand]
        private void ShowPolygons()
        {
            Filter = DataFilter.Polygons;
        }

        /// <summary>A point's plane coordinates: local when calibrated, otherwise CCS2005.</summary>
        private (double X, double Y) Plane(SurveyPoint p)
        {
            return calibration.ToLocal(p.X, p.Y) ?? (p.X, p.Y);
        }

        /// <summary>A point's coordinates, height, code and quality as the row's text.</summary>
        private string PointDetails(SurveyPoint p)
        {
            var (x, y) = Plane(p);
            var h = p.EllipsoidalHeight is { } eh && calibration.ToLocalHeight(p.X, p.Y, eh) is { } lh ? lh : p.H;
            var parts = new List<string>
            {
                $"X {x.ToString("0.000", Num)}  Y {y.ToString("0.000", Num)}" + (h is { } hv ? $"  H {hv.ToString("0.000", Num)}" : ""),
            };
            var info = p.Quality.ToDisplayText();
            if (p.HorizontalAccuracy is { } acc)
            {
                info += $" · ±{(acc * 100).ToString("0.0", Num)} cm";
            }

            if (!string.IsNullOrWhiteSpace(p.Code))
            {
                info += $" · {p.Code}";
            }

            parts.Add(info);
            return string.Join("\n", parts);
        }

        /// <summary>A feature's vertex count, length and area as the row's text.</summary>
        private (string Details, double Length, double? Area) FeatureDetails(SurveyFeature f)
        {
            if (projects.Vertices(f) is not { } v)
            {
                return ("липсват върхове", 0, null);
            }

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

        /// <summary>Stakes out the row's point and opens the stakeout page.</summary>
        [RelayCommand]
        private async Task StakeoutAsync(DataItem? item)
        {
            if (item?.Point is not { } p)
            {
                return;
            }

            stakeout.SetTarget(p);
            await Shell.Current.GoToAsync("//stakeout");
        }

        /// <summary>Asks for a feature's new name and code.</summary>
        [RelayCommand]
        private async Task EditAsync(DataItem? item)
        {
            if (item?.Feature is not { } f)
            {
                return;
            }

            var name = await Shell.Current.DisplayPromptAsync("Име", "Ново име:", "Напред", "Отказ", initialValue: f.Name, maxLength: 80);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var code = await Shell.Current.DisplayPromptAsync("Код", "Код (по избор):", "Запази", "Отказ", initialValue: f.Code ?? "", maxLength: 40);
            if (code is null)
            {
                return;
            }

            projects.UpdateFeatureAttributes(f, name.Trim(), string.IsNullOrWhiteSpace(code) ? null : code.Trim(), f.Description);
        }

        /// <summary>Deletes the row's point or feature after asking; a point that is a vertex is refused.</summary>
        [RelayCommand]
        private async Task DeleteAsync(DataItem? item)
        {
            if (item is null)
            {
                return;
            }

            try
            {
                if (item.Point is { } p)
                {
                    if (await Shell.Current.DisplayAlertAsync("Изтриване", $"Да изтрия ли точка {p.Name}?", "Изтрий", "Отказ"))
                    {
                        projects.DeletePoint(p.Id);
                    }
                }
                else if (item.Feature is { } f)
                {
                    var what = f.Kind == FeatureKind.Polygon ? "полигон" : "линия";
                    if (await Shell.Current.DisplayAlertAsync("Изтриване", $"Да изтрия ли {what} „{f.Name}“? Точките-върхове остават.", "Изтрий", "Отказ"))
                    {
                        projects.DeleteFeature(f);
                    }
                }
            }
            catch (InvalidOperationException ex)
            {
                await Shell.Current.DisplayAlertAsync("Не може да се изтрие", ex.Message, "OK");
            }
        }
    }
}
