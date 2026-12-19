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
    public sealed partial class RecordPointViewModel : ObservableObject
    {
        private const string AntennaKey = "record.antennaHeight";
        private const string EpochsKey = "record.epochs";
        private const string MinFixKey = "record.minFix";
        private const string CodeKey = "record.lastCode";

        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly GnssService gnss;
        private readonly ProjectService projects;
        private readonly ISettings settings;
        private readonly IUiThread uiThread;
        private readonly IHaptics haptics;
        private PointAverager? averager;
        private SurveyPoint? result;

        /// <summary>Creates the view model with the saved recording options.</summary>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="projects">The projects, where the point is saved.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        /// <param name="haptics">Confirms actions by vibrating.</param>
        public RecordPointViewModel(GnssService gnss, ProjectService projects, ISettings settings, IUiThread uiThread, IHaptics haptics)
        {
            this.haptics = haptics;
            this.settings = settings;
            this.uiThread = uiThread;
            this.gnss = gnss;
            this.projects = projects;

            Name = projects.NextPointName();
            Code = settings.Get(CodeKey, string.Empty);
            AntennaHeight = settings.Get(AntennaKey, 1.8).ToString("0.000", Num);
            Epochs = settings.Get(EpochsKey, 5).ToString(Num);
            MinimumFixIndex = settings.Get(MinFixKey, (int)MinimumFix.RtkFixed);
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

        /// <summary>The antenna height in metres, as typed.</summary>
        [ObservableProperty]
        public partial string AntennaHeight { get; set; }

        /// <summary>How many epochs to average, as typed.</summary>
        [ObservableProperty]
        public partial string Epochs { get; set; }

        /// <summary>The weakest fix accepted, as the picker index of <see cref="Core.Survey.MinimumFix"/>.</summary>
        [ObservableProperty]
        public partial int MinimumFixIndex { get; set; }

        /// <summary>Whether epochs are being collected.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsIdle))]
        public partial bool IsMeasuring { get; set; }

        /// <summary>Whether a measured result waits to be saved.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsIdle))]
        public partial bool HasResult { get; set; }

        /// <summary>How many epochs were collected, e.g. "7 / 10".</summary>
        [ObservableProperty]
        public partial string ProgressText { get; set; } = string.Empty;

        /// <summary>The share of epochs collected, 0 to 1.</summary>
        [ObservableProperty]
        public partial double Progress { get; set; }

        /// <summary>The averaged coordinates and their spread.</summary>
        [ObservableProperty]
        public partial string ResultText { get; set; } = string.Empty;

        /// <summary>Why the measurement could not be done; empty when it could.</summary>
        [ObservableProperty]
        public partial string ErrorText { get; set; } = string.Empty;

        /// <summary>The minimum fix choices for the picker, in the order of <see cref="MinimumFix"/>.</summary>
        public string[] MinimumFixOptions { get; } = [Strings.AnyFix, Strings.DgpsOrBetter, Strings.RtkFloatOrFixed, Strings.RtkFixedOnly];

        /// <summary>Whether neither measuring nor showing a result.</summary>
        public bool IsIdle => !IsMeasuring && !HasResult;

        /// <summary>Called by the page when it goes away, so the subscription does not outlive it.</summary>
        public void Detach()
        {
            gnss.SnapshotUpdated -= OnSnapshot;
        }

        /// <summary>Why an epoch was skipped, for the progress line.</summary>
        /// <param name="r">Why the averager skipped the epoch.</param>
        /// <param name="s">The epoch.</param>
        /// <returns>The reason in words.</returns>
        private static string RejectReason(EpochResult r, GnssSnapshot s)
        {
            return r switch
            {
                EpochResult.RejectedNoPosition => Strings.SkippedNoPosition,
                EpochResult.RejectedFix => string.Format(CultureInfo.CurrentCulture, Strings.SkippedReason, s.Quality.ToDisplayText()),
                EpochResult.RejectedAccuracy => Strings.SkippedLowAccuracy,
                _ => string.Empty,
            };
        }

        /// <summary>Metres as cm under 1 m, otherwise as m.</summary>
        /// <param name="metres">The value in metres.</param>
        /// <returns>The value as text with its unit.</returns>
        private static string Cm(double metres)
        {
            return metres < 1 ? $"{(metres * 100).ToString("0.0", Num)} cm" : $"{metres.ToString("0.00", Num)} m";
        }

        /// <summary>Accepts both "1.8" and "1,8".</summary>
        /// <param name="text">The typed text, if any.</param>
        /// <param name="value">The number.</param>
        /// <returns>True for a number.</returns>
        private static bool TryParse(string? text, out double value)
        {
            return double.TryParse(text?.Replace(',', '.'), NumberStyles.Float, Num, out value);
        }

        /// <summary>Starts averaging epochs with the chosen options.</summary>
        [RelayCommand]
        private void Measure()
        {
            ErrorText = string.Empty;
            if (projects.Current is null)
            {
                ErrorText = Strings.NoOpenProject;
                return;
            }

            if (gnss.State != ConnectionState.Connected)
            {
                ErrorText = Strings.NoConnectedReceiver;
                return;
            }

            if (string.IsNullOrWhiteSpace(Name))
            {
                ErrorText = Strings.EnterPointName;
                return;
            }

            if (projects.Current.PointNameExists(Name.Trim()))
            {
                ErrorText = string.Format(CultureInfo.CurrentCulture, Strings.PointExists, Name.Trim());
                return;
            }

            if (!TryParse(AntennaHeight, out var antenna) || antenna is < 0 or > 10)
            {
                ErrorText = Strings.AntennaHeightRange;
                return;
            }

            if (!int.TryParse(Epochs, NumberStyles.Integer, Num, out var n) || n is < 1 or > 3600)
            {
                ErrorText = Strings.EpochsRange;
                return;
            }

            settings.Set(AntennaKey, antenna);
            settings.Set(EpochsKey, n);
            settings.Set(MinFixKey, MinimumFixIndex);

            averager = new PointAverager(new RecordingOptions
            {
                Epochs = n,
                MinimumFix = (MinimumFix)Math.Clamp(MinimumFixIndex, 0, 3),
                AntennaHeight = antenna,
            });
            Progress = 0;
            ProgressText = Strings.WaitingForEpoch;
            IsMeasuring = true;
            gnss.SnapshotUpdated += OnSnapshot;
        }

        /// <summary>Stops measuring; the epochs so far give the result, if there are any.</summary>
        [RelayCommand]
        private void Stop()
        {
            gnss.SnapshotUpdated -= OnSnapshot;
            IsMeasuring = false;

            // Stopping early keeps what was measured, if anything.
            if (averager is { Accepted: > 0 })
            {
                Finish();
            }
        }

        /// <summary>Measures the point again.</summary>
        [RelayCommand]
        private void Repeat()
        {
            HasResult = false;
            result = null;
            Measure();
        }

        /// <summary>Saves the measured point in the project and closes the sheet.</summary>
        [RelayCommand]
        private void Save()
        {
            if (result is null)
            {
                return;
            }

            try
            {
                projects.AddPoint(result);
                settings.Set(CodeKey, Code?.Trim() ?? string.Empty);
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
            gnss.SnapshotUpdated -= OnSnapshot;
            IsMeasuring = false;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Offers each epoch to the averager and shows the progress.</summary>
        /// <param name="sender">The GNSS service.</param>
        /// <param name="s">The epoch.</param>
        private void OnSnapshot(object? sender, GnssSnapshot s)
        {
            uiThread.Post(() =>
            {
                if (!IsMeasuring || averager is null)
                {
                    return;
                }

                var result = averager.Add(s);
                var total = averager.Options.Epochs;
                Progress = (double)averager.Accepted / total;

                var text = $"{averager.Accepted} / {total} {(total == 1 ? Strings.Epoch : Strings.Epochs)}";
                if (averager.CurrentStdDev is { } sd)
                {
                    text += $" · σ X {Cm(sd.X)} Y {Cm(sd.Y)}" + (sd.H is double h ? $" H {Cm(h)}" : string.Empty);
                }

                if (result != EpochResult.Accepted)
                {
                    text += Environment.NewLine + RejectReason(result, s);
                }

                ProgressText = text;

                if (averager.IsComplete)
                {
                    gnss.SnapshotUpdated -= OnSnapshot;
                    IsMeasuring = false;
                    Finish();
                }
            });
        }

        /// <summary>Builds the point from the averaged epochs and shows its coordinates and quality.</summary>
        private void Finish()
        {
            result = averager!.Build(Name.Trim(), Code, Description, gnss.DeviceName);
            var r = result;
            ResultText =
                $"X {r.X.ToString("0.000", Num)}   Y {r.Y.ToString("0.000", Num)}{Environment.NewLine}" +
                string.Format(CultureInfo.CurrentCulture, Strings.HeightAndAntenna, (r.H is double h ? h.ToString("0.000", Num) : "—"), r.AntennaHeight.ToString("0.000", Num), Environment.NewLine) +
                $"{r.Quality.ToDisplayText()} · {r.Epochs} {(r.Epochs == 1 ? Strings.Epoch : Strings.Epochs)}" +
                (r.StdDevX is double sx && r.StdDevY is double sy ? $" · σ {Cm(Math.Sqrt((sx * sx) + (sy * sy)))} / {(r.StdDevH is double sh ? Cm(sh) : "—")}" : string.Empty);
            HasResult = true;
        }
    }
}
