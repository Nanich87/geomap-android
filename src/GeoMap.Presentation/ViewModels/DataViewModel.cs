namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The project's points, lines and polygons as lists: details, stakeout, rename, delete.</summary>
    public sealed partial class DataViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly StakeoutService stakeout;
        private readonly IDialogService dialogs;
        private readonly INavigationService navigation;

        /// <summary>Creates the view model and follows project changes.</summary>
        /// <param name="projects">The projects, whose open project is listed.</param>
        /// <param name="calibration">The calibration, for local coordinates.</param>
        /// <param name="stakeout">The stakeout, for staking out a row's point or line.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="navigation">Opens the other pages.</param>
        public DataViewModel(ProjectService projects, CalibrationService calibration, StakeoutService stakeout, IDialogService dialogs, INavigationService navigation)
        {
            this.dialogs = dialogs;
            this.navigation = navigation;
            this.projects = projects;
            this.calibration = calibration;
            this.stakeout = stakeout;
            this.projects.PointsChanged += (_, _) => Refresh();
            this.projects.FeaturesChanged += (_, _) => Refresh();
            this.calibration.Changed += (_, _) => Refresh();
            Refresh();
        }

        /// <summary>Which list is shown: points, lines or polygons.</summary>
        [ObservableProperty]
        public partial DataFilter Filter { get; set; } = DataFilter.Points;

        /// <summary>The points tab's caption with the count.</summary>
        [ObservableProperty]
        public partial string PointsTab { get; set; } = string.Empty;

        /// <summary>The lines tab's caption with the count.</summary>
        [ObservableProperty]
        public partial string LinesTab { get; set; } = string.Empty;

        /// <summary>The polygons tab's caption with the count.</summary>
        [ObservableProperty]
        public partial string PolygonsTab { get; set; } = string.Empty;

        /// <summary>What to show when the list is empty.</summary>
        [ObservableProperty]
        public partial string EmptyText { get; set; } = string.Empty;

        /// <summary>The total length or area of the list.</summary>
        [ObservableProperty]
        public partial string SummaryText { get; set; } = string.Empty;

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
            PointsTab = string.Format(CultureInfo.CurrentCulture, Strings.PointsTab, points.Count);
            LinesTab = string.Format(CultureInfo.CurrentCulture, Strings.LinesTab, lines.Count);
            PolygonsTab = string.Format(CultureInfo.CurrentCulture, Strings.PolygonsTab, polygons.Count);

            Items.Clear();
            switch (Filter)
            {
                case DataFilter.Points:
                {
                    foreach (var p in points.Reverse())
                    {
                        Items.Add(new DataItem(Icons.CircleDot, p.Name, PointDetails(p), p, null));
                    }

                    EmptyText = Strings.NoPointsHint;
                    SummaryText = string.Empty;
                    break;
                }

                case DataFilter.Lines:
                {
                    double total = 0;
                    foreach (var f in lines.AsEnumerable().Reverse())
                    {
                        var (details, length, _) = FeatureDetails(f);
                        total += length;
                        Items.Add(new DataItem(Icons.BezierCurve, f.Name, details, null, f));
                    }

                    EmptyText = Strings.NoLinesHint;
                    SummaryText = lines.Count > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.TotalLength, total.ToString("0.00", Num), (Local ? Strings.LocalSuffix : string.Empty)) : string.Empty;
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

                    EmptyText = Strings.NoPolygonsHint;
                    SummaryText = polygons.Count > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.TotalArea, DrawingViewModel.Area(total), (Local ? Strings.LocalSuffix : string.Empty)) : string.Empty;
                    break;
                }
            }
        }

        /// <summary>Updates the tab states and the rows for the chosen list.</summary>
        /// <param name="value">The list to show.</param>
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
        /// <param name="p">The point.</param>
        /// <returns>The X, Y and H.</returns>
        private (double X, double Y) Plane(SurveyPoint p)
        {
            return calibration.ToLocal(p.X, p.Y) ?? (p.X, p.Y);
        }

        /// <summary>A point's coordinates, height, code and quality as the row's text.</summary>
        /// <param name="p">The point.</param>
        /// <returns>The text.</returns>
        private string PointDetails(SurveyPoint p)
        {
            var (x, y) = Plane(p);
            var h = p.EllipsoidalHeight is double eh && calibration.ToLocalHeight(p.X, p.Y, eh) is double lh ? lh : p.H;
            var parts = new List<string>
            {
                // Non-breaking spaces, so that a long line does not part a letter from its number.
                $"X\u00A0{x.ToString("0.000", Num)}  Y\u00A0{y.ToString("0.000", Num)}" + (h is double hv ? $"  H\u00A0{hv.ToString("0.000", Num)}" : string.Empty),
            };
            var info = p.Quality.ToDisplayText();
            if (p.HorizontalAccuracy is double acc)
            {
                info += $" · ±{(acc * 100).ToString("0.0", Num)} cm";
            }

            if (!string.IsNullOrWhiteSpace(p.Code))
            {
                info += $" · {p.Code}";
            }

            parts.Add(info);
            if (p.Corrections is CorrectionInfo corrections)
            {
                parts.Add(CorrectionText.Format(corrections));
            }

            return string.Join(Environment.NewLine, parts);
        }

        /// <summary>A feature's vertex count, length and area as the row's text.</summary>
        /// <param name="f">The line or polygon.</param>
        /// <returns>The text, its length and its area (null for a line).</returns>
        private (string Details, double Length, double? Area) FeatureDetails(SurveyFeature f)
        {
            if (projects.Vertices(f) is not IReadOnlyList<SurveyPoint> v)
            {
                return (Strings.VerticesMissing, 0, null);
            }

            var plane = v.Select(Plane).ToList();
            var polygon = f.Kind == FeatureKind.Polygon;
            var length = FeatureGeometry.Length(plane, polygon);
            var n = v.Count;
            var code = string.IsNullOrWhiteSpace(f.Code) ? string.Empty : $" · {f.Code}";
            var vertices = string.Join(", ", v.Select(p => p.Name));
            if (polygon)
            {
                var area = FeatureGeometry.Area(plane);
                return (string.Format(CultureInfo.CurrentCulture, Strings.PolygonDetails, DrawingViewModel.Area(area), length.ToString("0.00", Num), code, Environment.NewLine, n, vertices), length, area);
            }

            return (string.Format(CultureInfo.CurrentCulture, Strings.LineDetails, length.ToString("0.00", Num), code, Environment.NewLine, n, vertices), length, null);
        }

        /// <summary>Stakes out the row's point, line or polygon boundary and opens the stakeout page.</summary>
        /// <param name="item">The row.</param>
        [RelayCommand]
        private async Task StakeoutAsync(DataItem? item)
        {
            if (item?.Point is SurveyPoint p)
            {
                stakeout.SetTarget(p);
            }
            else if (item?.Feature is SurveyFeature f && projects.Vertices(f) is IReadOnlyList<SurveyPoint> v && f.IsComplete)
            {
                stakeout.SetLine(f, v);
            }
            else
            {
                return;
            }

            await navigation.GoToAsync("//stakeout");
        }

        /// <summary>Opens the control measurement page for the row's point.</summary>
        /// <param name="item">The row.</param>
        [RelayCommand]
        private async Task CheckAsync(DataItem? item)
        {
            if (item?.Point is SurveyPoint p)
            {
                await navigation.GoToAsync($"check?point={p.Id.ToString(Num)}");
            }
        }

        /// <summary>Asks for a feature's new name and code.</summary>
        /// <param name="item">The row.</param>
        [RelayCommand]
        private async Task EditAsync(DataItem? item)
        {
            if (item?.Feature is not SurveyFeature f)
            {
                return;
            }

            var name = await dialogs.DisplayPromptAsync(Strings.Name, Strings.NewName, Strings.Next, Strings.Cancel, initialValue: f.Name, maxLength: 80);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var code = await dialogs.DisplayPromptAsync(Strings.Code, Strings.CodeOptional, Strings.Save, Strings.Cancel, initialValue: f.Code ?? string.Empty, maxLength: 40);
            if (code is null)
            {
                return;
            }

            projects.UpdateFeatureAttributes(f, name.Trim(), string.IsNullOrWhiteSpace(code) ? null : code.Trim(), f.Description);
        }

        /// <summary>Deletes the row's point or feature after asking; a point that is a vertex is refused.</summary>
        /// <param name="item">The row.</param>
        [RelayCommand]
        private async Task DeleteAsync(DataItem? item)
        {
            if (item is null)
            {
                return;
            }

            try
            {
                if (item.Point is SurveyPoint p)
                {
                    if (await dialogs.DisplayAlertAsync(Strings.Deleting, string.Format(CultureInfo.CurrentCulture, Strings.DeletePointQuestion, p.Name), Strings.Delete, Strings.Cancel))
                    {
                        projects.DeletePoint(p.Id);
                    }
                }
                else if (item.Feature is SurveyFeature f)
                {
                    var what = f.Kind == FeatureKind.Polygon ? Strings.PolygonLower : Strings.LineLower;
                    if (await dialogs.DisplayAlertAsync(Strings.Deleting, string.Format(CultureInfo.CurrentCulture, Strings.DeleteFeatureQuestion, what, f.Name), Strings.Delete, Strings.Cancel))
                    {
                        projects.DeleteFeature(f);
                    }
                }
            }
            catch (InvalidOperationException ex)
            {
                await dialogs.DisplayAlertAsync(Strings.CannotDelete, ex.Message, "OK");
            }
        }
    }
}
