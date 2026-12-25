namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Globalization;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>Measuring one point: settings, live averaging progress, result, save.</summary>
    public sealed partial class RecordPointViewModel : MeasuringViewModel
    {
        private const string CodeKey = "record.lastCode";

        private readonly IHaptics haptics;

        /// <summary>Creates the view model with the saved recording options.</summary>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="ntrip">The corrections, whose source is kept with the point.</param>
        /// <param name="projects">The projects, where the point is saved.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        /// <param name="haptics">Confirms actions by vibrating.</param>
        public RecordPointViewModel(GnssService gnss, NtripService ntrip, ProjectService projects, ISettings settings, IUiThread uiThread, IHaptics haptics)
            : base(gnss, ntrip, projects, settings, uiThread)
        {
            this.haptics = haptics;

            Name = projects.NextPointName();
            Code = settings.Get(CodeKey, string.Empty);
        }

        /// <summary>Raised when the page should close (saved or cancelled).</summary>
        public event EventHandler? CloseRequested;

        /// <summary>The point's name; the next free name is suggested.</summary>
        [ObservableProperty]
        public partial string Name { get; set; }

        /// <summary>The point's code, e.g. "ОГР"; the last one is suggested.</summary>
        [ObservableProperty]
        public partial string Code { get; set; }

        /// <summary>A free-text description of the point.</summary>
        [ObservableProperty]
        public partial string Description { get; set; } = string.Empty;

        /// <inheritdoc />
        protected override string? CheckTarget()
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                return Strings.EnterPointName;
            }

            if (Projects.Current!.PointNameExists(Name.Trim()))
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.PointExists, Name.Trim());
            }

            return null;
        }

        /// <inheritdoc />
        protected override SurveyPoint Build(PointAverager averager)
        {
            return averager.Build(Name.Trim(), Code, Description, Gnss.DeviceName);
        }

        /// <inheritdoc />
        protected override void Show(SurveyPoint point)
        {
            ResultText =
                $"X {point.X.ToString("0.000", Num)}   Y {point.Y.ToString("0.000", Num)}{Environment.NewLine}" +
                string.Format(CultureInfo.CurrentCulture, Strings.HeightAndAntenna, (point.H is double h ? h.ToString("0.000", Num) : "—"), point.AntennaHeight.ToString("0.000", Num), Environment.NewLine) +
                $"{point.Quality.ToDisplayText()} · {point.Epochs} {(point.Epochs == 1 ? Strings.Epoch : Strings.Epochs)}" +
                (point.StdDevX is double sx && point.StdDevY is double sy ? $" · σ {Cm(Math.Sqrt((sx * sx) + (sy * sy)))} / {(point.StdDevH is double sh ? Cm(sh) : "—")}" : string.Empty);
            if (point.Corrections is CorrectionInfo info)
            {
                ResultText += Environment.NewLine + CorrectionText.Format(info);
            }
        }

        /// <summary>Saves the measured point in the project and closes the sheet.</summary>
        [RelayCommand]
        private void Save()
        {
            if (Result is null)
            {
                return;
            }

            try
            {
                Projects.AddPoint(Result);
                Settings.Set(CodeKey, Code?.Trim() ?? string.Empty);
                try
                {
                    haptics.Confirm();
                }
                catch (Exception)
                {
                    // No haptics on this phone.
                }

                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                ErrorText = string.Format(CultureInfo.CurrentCulture, Strings.SaveErrorMessage, ex.Message);
            }
        }

        /// <summary>Stops measuring and closes the sheet without saving.</summary>
        [RelayCommand]
        private void Cancel()
        {
            Detach();
            IsMeasuring = false;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
