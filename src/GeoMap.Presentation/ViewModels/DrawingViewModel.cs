namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Globalization;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The drawing toolbar over the map: new line or polygon, vertices, live length and area, finish.</summary>
    public sealed partial class DrawingViewModel : ObservableObject
    {
        private const string LastCodeKey = "draw.lastCode";
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly DrawingService drawing;
        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly IDialogService dialogs;
        private readonly ISettings settings;
        private readonly IHaptics haptics;

        /// <summary>Creates the view model and follows the drawing.</summary>
        /// <param name="drawing">The drawing.</param>
        /// <param name="projects">The projects, for the names.</param>
        /// <param name="calibration">The calibration, for local measurements.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="haptics">Confirms actions by vibrating.</param>
        public DrawingViewModel(DrawingService drawing, ProjectService projects, CalibrationService calibration, IDialogService dialogs, ISettings settings, IHaptics haptics)
        {
            this.haptics = haptics;
            this.dialogs = dialogs;
            this.settings = settings;
            this.drawing = drawing;
            this.projects = projects;
            this.calibration = calibration;
            this.drawing.Changed += (_, _) => Update();
            this.projects.CurrentChanged += (_, _) => Update();
            Update();
        }

        /// <summary>Whether a line or polygon is being drawn.</summary>
        [ObservableProperty]
        public partial bool IsActive { get; set; }

        /// <summary>What is being drawn, e.g. "New polygon".</summary>
        [ObservableProperty]
        public partial string TitleText { get; set; } = string.Empty;

        /// <summary>The live length or area of the drawing.</summary>
        [ObservableProperty]
        public partial string MeasureText { get; set; } = string.Empty;

        /// <summary>What to do next, e.g. how many vertices are still needed.</summary>
        [ObservableProperty]
        public partial string HintText { get; set; } = string.Empty;

        /// <summary>A warning about the drawing, e.g. crossing sides; empty when there is none.</summary>
        [ObservableProperty]
        public partial string WarningText { get; set; } = string.Empty;

        /// <summary>Whether the drawing has enough vertices to be saved.</summary>
        [ObservableProperty]
        public partial bool CanFinish { get; set; }

        /// <summary>Whether there is a vertex to remove.</summary>
        [ObservableProperty]
        public partial bool CanUndo { get; set; }

        /// <summary>Whether a project is open, so drawings can be saved.</summary>
        [ObservableProperty]
        public partial bool HasProject { get; set; }

        /// <summary>m², plus decares (1 дка = 1000 m², the usual unit for land in Bulgaria) for larger areas.</summary>
        /// <param name="a">The area in square metres.</param>
        /// <returns>The area as text, e.g. "1234.5 m² (1.235 дка)"; decares from 500 m² up.</returns>
        public static string Area(double a)
        {
            return a >= 500 ? string.Format(CultureInfo.CurrentCulture, Strings.AreaWithDecares, a.ToString("0.0", Num), (a / 1000).ToString("0.000", Num)) : $"{a.ToString("0.0", Num)} m²";
        }

        /// <summary>Asks line or polygon and starts drawing.</summary>
        [RelayCommand]
        private async Task StartAsync()
        {
            if (projects.Current is null)
            {
                await dialogs.DisplayAlertAsync(Strings.NoProjectTitle, Strings.OpenOrCreateProject, "OK");
                return;
            }

            string line = Strings.Line, polygon = Strings.Polygon;
            var choice = await dialogs.DisplayActionSheetAsync(Strings.NewFeature, Strings.Cancel, null, line, polygon);
            if (choice == line)
            {
                drawing.Start(FeatureKind.Line);
            }
            else if (choice == polygon)
            {
                drawing.Start(FeatureKind.Polygon);
            }
        }

        /// <summary>Removes the last vertex.</summary>
        [RelayCommand]
        private void Undo()
        {
            drawing.Undo();
        }

        /// <summary>Stops drawing without saving, after asking when there are vertices.</summary>
        [RelayCommand]
        private async Task CancelAsync()
        {
            if (drawing.VertexIds.Count > 0 &&
                !await dialogs.DisplayAlertAsync(Strings.DiscardFeatureTitle, Strings.DiscardFeatureQuestion, Strings.DiscardFeature, Strings.Continue))
            {
                return;
            }

            drawing.Cancel();
        }

        /// <summary>Saves the drawing after asking its name and code; warns when the outline crosses itself.</summary>
        [RelayCommand]
        private async Task FinishAsync()
        {
            if (!drawing.CanFinish || drawing.Kind is not FeatureKind kind)
            {
                return;
            }

            var (_, _, crossing) = drawing.Measure();
            if (crossing && !await dialogs.DisplayAlertAsync(
                Strings.SelfIntersectingPolygon,
                Strings.SelfIntersectingWarning,
                Strings.SaveAnyway,
                Strings.Back))
            {
                return;
            }

            var title = kind == FeatureKind.Polygon ? Strings.SavePolygon : Strings.SaveLine;
            var name = await dialogs.DisplayPromptAsync(
                title,
                Strings.NameColon,
                Strings.Next,
                Strings.Cancel,
                initialValue: projects.NextFeatureName(kind),
                maxLength: 80);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var code = await dialogs.DisplayPromptAsync(
                title,
                Strings.CodeOptionalExample,
                Strings.Save,
                Strings.Cancel,
                initialValue: settings.Get(LastCodeKey, string.Empty),
                maxLength: 40);
            if (code is null)
            {
                return;
            }

            try
            {
                drawing.Finish(name.Trim(), code, null);
                settings.Set(LastCodeKey, code.Trim());
                try
                {
                    haptics.Confirm();
                }
                catch (Exception)
                {
                    // Haptics are optional; some phones have no vibrator.
                }
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.SaveError, ex.Message, "OK");
            }
        }

        /// <summary>Updates the bar: kind, vertex count, length and area.</summary>
        private void Update()
        {
            HasProject = projects.Current is not null;
            IsActive = drawing.IsActive;
            if (drawing.Kind is not FeatureKind kind)
            {
                return;
            }

            var n = drawing.VertexIds.Count;
            var min = SurveyFeature.MinimumVertices(kind);
            TitleText = $"{(kind == FeatureKind.Polygon ? Strings.Polygon : Strings.Line)} · {n} {(n == 1 ? Strings.Vertex : Strings.Vertices)}";
            CanFinish = drawing.CanFinish;
            CanUndo = n > 0;

            var (length, area, crossing) = drawing.Measure();
            var local = calibration.IsApplied && calibration.Result?.HasHorizontal == true ? Strings.LocalSuffix : string.Empty;
            MeasureText = n < 2
                ? string.Empty
                : area is double a && n >= 3
                    ? $"{Area(a)} · P {length.ToString("0.00", Num)} m{local}"
                    : $"{length.ToString("0.00", Num)} m{local}";
            WarningText = crossing ? Strings.SidesCross : string.Empty;
            HintText = n < min
                ? string.Format(CultureInfo.CurrentCulture, Strings.MeasureOrTapPoint, min)
                : Strings.AddMoreVerticesOrSave;
        }
    }
}
