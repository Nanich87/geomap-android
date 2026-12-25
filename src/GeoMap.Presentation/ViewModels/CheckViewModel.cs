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
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Export;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Graphics;

    /// <summary>The control measurement page: a known point is measured again and compared with its coordinates.</summary>
    public sealed partial class CheckViewModel : MeasuringViewModel
    {
        private const string HorizontalKey = "check.horizontalTolerance";
        private const string VerticalKey = "check.verticalTolerance";

        /// <summary>A project point this close to the receiver is suggested, metres.</summary>
        private const double SuggestWithin = 10;

        private static readonly Color Good = Color.FromArgb("#2E7D32");
        private static readonly Color Bad = Color.FromArgb("#C62828");

        private readonly CalibrationService calibration;
        private readonly IDialogService dialogs;
        private readonly IHaptics haptics;
        private readonly IAppEnvironment environment;
        private readonly IShareService sharing;
        private PointCheck? check;

        /// <summary>Creates the view model with the project's points and suggests the one the receiver is at.</summary>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="ntrip">The corrections, whose source is kept with the result.</param>
        /// <param name="projects">The projects, whose open project has the known points and keeps the results.</param>
        /// <param name="calibration">The calibration, for comparing in the local system.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="haptics">Confirms actions by vibrating.</param>
        /// <param name="environment">Where the app keeps its files.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        public CheckViewModel(GnssService gnss, NtripService ntrip, ProjectService projects, CalibrationService calibration, ISettings settings, IUiThread uiThread, IDialogService dialogs, IHaptics haptics, IAppEnvironment environment, IShareService sharing)
            : base(gnss, ntrip, projects, settings, uiThread)
        {
            this.calibration = calibration;
            this.dialogs = dialogs;
            this.haptics = haptics;
            this.environment = environment;
            this.sharing = sharing;

            HorizontalTolerance = settings.Get(HorizontalKey, 0.05).ToString("0.000", Num);
            VerticalTolerance = settings.Get(VerticalKey, 0.05).ToString("0.000", Num);
            foreach (var p in projects.Points)
            {
                PointNames.Add(p.Name);
            }

            foreach (var c in projects.Current?.GetChecks() ?? [])
            {
                Items.Insert(0, Row(c));
            }

            HasItems = Items.Count > 0;
            SelectedPointIndex = Nearest();
        }

        /// <summary>The known point chosen in the picker; -1 when none.</summary>
        [ObservableProperty]
        public partial int SelectedPointIndex { get; set; } = -1;

        /// <summary>The known coordinates and their system.</summary>
        [ObservableProperty]
        public partial string KnownText { get; set; } = string.Empty;

        /// <summary>The largest horizontal difference allowed, metres, as typed.</summary>
        [ObservableProperty]
        public partial string HorizontalTolerance { get; set; }

        /// <summary>The largest height difference allowed, metres, as typed.</summary>
        [ObservableProperty]
        public partial string VerticalTolerance { get; set; }

        /// <summary>Whether the result is within the tolerances, in words.</summary>
        [ObservableProperty]
        public partial string VerdictText { get; set; } = string.Empty;

        /// <summary>Green within the tolerances, red outside them.</summary>
        [ObservableProperty]
        public partial Color VerdictColor { get; set; } = Colors.Gray;

        /// <summary>The differences in X, Y, height and position, one per line.</summary>
        [ObservableProperty]
        public partial string DeltaText { get; set; } = string.Empty;

        /// <summary>Whether there are saved control measurements.</summary>
        [ObservableProperty]
        public partial bool HasItems { get; set; }

        /// <summary>The project's point names for the picker.</summary>
        public ObservableCollection<string> PointNames { get; } = [];

        /// <summary>The saved control measurements, newest first.</summary>
        public ObservableCollection<CheckItem> Items { get; } = [];

        private SurveyPoint? Known => SelectedPointIndex >= 0 && SelectedPointIndex < Projects.Points.Count ? Projects.Points[SelectedPointIndex] : null;

        /// <summary>Chooses the known point, when the page is opened for it.</summary>
        /// <param name="id">The point's ID.</param>
        public void Select(long id)
        {
            for (var i = 0; i < Projects.Points.Count; i++)
            {
                if (Projects.Points[i].Id == id)
                {
                    SelectedPointIndex = i;
                }
            }
        }

        /// <inheritdoc />
        protected override string? CheckTarget()
        {
            if (Known is null)
            {
                return Strings.ChooseKnownPoint;
            }

            if (!TryParse(HorizontalTolerance, out var horizontal) || !TryParse(VerticalTolerance, out var vertical) ||
                horizontal is not (> 0 and <= 10) || vertical is not (> 0 and <= 10))
            {
                return Strings.CheckToleranceRange;
            }

            Settings.Set(HorizontalKey, horizontal);
            Settings.Set(VerticalKey, vertical);
            return null;
        }

        /// <inheritdoc />
        protected override SurveyPoint Build(PointAverager averager)
        {
            return averager.Build(Known!.Name, receiver: Gnss.DeviceName);
        }

        /// <inheritdoc />
        protected override void Show(SurveyPoint point)
        {
            var known = Known!;
            var (kx, ky, kh) = Plane(known);
            var (mx, my, mh) = Plane(point);
            check = new PointCheck
            {
                PointName = known.Name,
                System = SystemName(),
                KnownX = kx,
                KnownY = ky,
                KnownH = kh,
                MeasuredX = mx,
                MeasuredY = my,
                MeasuredH = mh,
                HorizontalTolerance = Settings.Get(HorizontalKey, 0.05),
                VerticalTolerance = Settings.Get(VerticalKey, 0.05),
                AntennaHeight = point.AntennaHeight,
                Quality = point.Quality,
                Epochs = point.Epochs,
                MeasuredAt = point.EndedAt,
                Corrections = point.Corrections,
            };

            VerdictText = check.IsWithin ? Strings.WithinTolerance : Strings.OutsideTolerance;
            VerdictColor = check.IsWithin ? Good : Bad;
            DeltaText = string.Join(
                Environment.NewLine,
                $"ΔX {Signed(check.DeltaX),7} m",
                $"ΔY {Signed(check.DeltaY),7} m",
                $"ΔH {Signed(check.DeltaH),7} m",
                $"ΔS {CalibrationService.Format(check.Distance),7} m");
            ResultText = string.Join(
                Environment.NewLine,
                $"  {Strings.KnownColumn,11} {Strings.MeasuredColumn,11}",
                Line("X", check.KnownX, check.MeasuredX),
                Line("Y", check.KnownY, check.MeasuredY),
                Line("H", check.KnownH, check.MeasuredH),
                Solution(check));
            if (check.DeltaH is null)
            {
                ResultText += Environment.NewLine + Strings.HeightsNotCompared;
            }
        }

        /// <summary>One coordinate of the comparison: known and measured, in columns.</summary>
        /// <param name="name">The coordinate's letter.</param>
        /// <param name="known">The known value, if any.</param>
        /// <param name="measured">The measured value, if any.</param>
        /// <returns>The line.</returns>
        private static string Line(string name, double? known, double? measured)
        {
            return $"{name} {CalibrationService.Format(known),11} {CalibrationService.Format(measured),11}";
        }

        /// <summary>A difference with its sign, metres; "—" for null.</summary>
        /// <param name="v">The difference, if any.</param>
        /// <returns>The text.</returns>
        private static string Signed(double? v)
        {
            return CalibrationService.Format(v, "+0.000;-0.000;0.000");
        }

        /// <summary>The fix, the number of epochs and, on a second line, the corrections.</summary>
        /// <param name="c">The control measurement.</param>
        /// <returns>The text.</returns>
        private static string Solution(PointCheck c)
        {
            var text = $"{c.Quality.ToDisplayText()} · {c.Epochs} {(c.Epochs == 1 ? Strings.Epoch : Strings.Epochs)}";
            return c.Corrections is CorrectionInfo info ? text + Environment.NewLine + CorrectionText.Format(info) : text;
        }

        /// <summary>A saved control measurement as a row.</summary>
        /// <param name="c">The control measurement.</param>
        /// <returns>The row.</returns>
        private static CheckItem Row(PointCheck c)
        {
            return new CheckItem(
                c,
                $"{c.PointName} · {c.MeasuredAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Num)}",
                $"ΔX {Signed(c.DeltaX)}  ΔY {Signed(c.DeltaY)}  ΔH {Signed(c.DeltaH)}{Environment.NewLine}ΔS {CalibrationService.Format(c.Distance)} m · {Solution(c)}",
                c.IsWithin ? Icons.Check : Icons.Xmark,
                c.IsWithin ? Good : Bad);
        }

        /// <summary>Shows the known coordinates of the chosen point.</summary>
        /// <param name="value">The picker index.</param>
        partial void OnSelectedPointIndexChanged(int value)
        {
            if (Known is not SurveyPoint p)
            {
                KnownText = string.Empty;
                return;
            }

            var (x, y, h) = Plane(p);
            KnownText = $"X {CalibrationService.Format(x)}  Y {CalibrationService.Format(y)}  H {CalibrationService.Format(h)}{Environment.NewLine}{SystemName()}";
        }

        /// <summary>The project point nearest to the receiver, when it is close enough to be the one meant.</summary>
        /// <returns>The point's index; -1 when there is none.</returns>
        private int Nearest()
        {
            var s = Gnss.Snapshot;
            if (Gnss.State != ConnectionState.Connected || !s.HasPosition)
            {
                return -1;
            }

            var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
            var nearest = Projects.Points
                .Select((p, i) => (Index: i, Distance: Math.Sqrt(((p.X - x) * (p.X - x)) + ((p.Y - y) * (p.Y - y)))))
                .Where(p => p.Distance <= SuggestWithin)
                .OrderBy(p => p.Distance)
                .ToList();
            return nearest.Count > 0 ? nearest[0].Index : -1;
        }

        /// <summary>The system the coordinates are compared in.</summary>
        /// <returns>The local system's name, or CCS2005.</returns>
        private string SystemName()
        {
            if (!calibration.IsApplied)
            {
                return Strings.Ccs2005;
            }

            return string.IsNullOrWhiteSpace(calibration.SystemName) ? Strings.LocalSystem : calibration.SystemName;
        }

        /// <summary>
        /// A point in the system in use. With a height calibration only calibrated heights are used, so that a local
        /// height is never compared with one of the receiver.
        /// </summary>
        /// <param name="p">The point.</param>
        /// <returns>The X, the Y and the height, if known.</returns>
        private (double X, double Y, double? H) Plane(SurveyPoint p)
        {
            var (x, y) = calibration.ToLocal(p.X, p.Y) ?? (p.X, p.Y);
            if (calibration.IsApplied && calibration.Result!.HasVertical)
            {
                return (x, y, p.EllipsoidalHeight is double h ? calibration.ToLocalHeight(p.X, p.Y, h) : null);
            }

            return (x, y, p.H);
        }

        /// <summary>Saves the control measurement in the project.</summary>
        [RelayCommand]
        private void Save()
        {
            if (check is null || Projects.Current is not Data.GeoPackageProject project)
            {
                return;
            }

            try
            {
                Items.Insert(0, Row(project.AddCheck(check)));
                HasItems = true;
                Discard();
            }
            catch (Exception ex)
            {
                ErrorText = string.Format(CultureInfo.CurrentCulture, Strings.SaveErrorMessage, ex.Message);
                return;
            }

            try
            {
                haptics.Confirm();
            }
            catch (Exception)
            {
                // No haptics on this phone.
            }
        }

        /// <summary>Drops the result without saving it.</summary>
        [RelayCommand]
        private void Discard()
        {
            check = null;
            Result = null;
            HasResult = false;
            ErrorText = string.Empty;
        }

        /// <summary>Asks for a format and shares the report of the saved control measurements.</summary>
        [RelayCommand]
        private async Task ReportAsync()
        {
            if (Projects.Current is not Data.GeoPackageProject project || project.GetChecks() is not { Count: > 0 } checks)
            {
                return;
            }

            var choice = await dialogs.DisplayActionSheetAsync(Strings.Format, Strings.Cancel, null, Strings.ReportHtml, Strings.ReportCsv);
            if (choice != Strings.ReportHtml && choice != Strings.ReportCsv)
            {
                return;
            }

            try
            {
                var html = choice == Strings.ReportHtml;
                var dir = Path.Combine(environment.CacheDirectory, "export");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, ProjectsViewModel.SafeFileName($"{project.Name}_{Strings.ReportFileName}") + (html ? ".html" : ".csv"));
                await File.WriteAllBytesAsync(path, html ? CheckReport.Html(project.Name, checks, DateTimeOffset.Now) : CheckReport.Csv(checks));
                await sharing.ShareFileAsync(path, $"{project.Name}: {Strings.CheckTitle}", html ? "text/html" : "text/csv");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.ExportError, ex.Message, "OK");
            }
        }

        /// <summary>Deletes a saved control measurement after asking.</summary>
        /// <param name="item">The row.</param>
        [RelayCommand]
        private async Task DeleteAsync(CheckItem? item)
        {
            if (item is null || !await dialogs.DisplayAlertAsync(Strings.Deleting, string.Format(CultureInfo.CurrentCulture, Strings.DeleteCheckQuestion, item.Title), Strings.Delete, Strings.Cancel))
            {
                return;
            }

            Projects.Current?.DeleteCheck(item.Check.Id);
            Items.Remove(item);
            HasItems = Items.Count > 0;
        }
    }
}
