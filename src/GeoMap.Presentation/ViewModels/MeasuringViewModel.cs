namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Globalization;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Ntrip;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>
    /// Averaging epochs on one spot: the settings (shared by all measuring pages), the live progress and the result.
    /// What is measured and what happens with it is up to the page.
    /// </summary>
    public abstract partial class MeasuringViewModel : ObservableObject
    {
        private const string AntennaKey = "record.antennaHeight";
        private const string EpochsKey = "record.epochs";
        private const string MinFixKey = "record.minFix";

        private readonly IUiThread uiThread;
        private readonly NtripService ntrip;
        private PointAverager? averager;

        /// <summary>Loads the saved measuring options.</summary>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="ntrip">The corrections, whose source is kept with the point.</param>
        /// <param name="projects">The projects.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        protected MeasuringViewModel(GnssService gnss, NtripService ntrip, ProjectService projects, ISettings settings, IUiThread uiThread)
        {
            this.uiThread = uiThread;
            this.ntrip = ntrip;
            Gnss = gnss;
            Projects = projects;
            Settings = settings;

            AntennaHeight = settings.Get(AntennaKey, 1.8).ToString("0.000", Num);
            Epochs = settings.Get(EpochsKey, 5).ToString(Num);
            MinimumFixIndex = settings.Get(MinFixKey, (int)MinimumFix.RtkFixed);
        }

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

        /// <summary>Numbers are always shown with a decimal point.</summary>
        protected static CultureInfo Num => CultureInfo.InvariantCulture;

        /// <summary>The receiver connection.</summary>
        protected GnssService Gnss { get; }

        /// <summary>The projects.</summary>
        protected ProjectService Projects { get; }

        /// <summary>Keeps the settings between starts.</summary>
        protected ISettings Settings { get; }

        /// <summary>The averaged point; null before the measurement ends.</summary>
        protected SurveyPoint? Result { get; set; }

        /// <summary>Called by the page when it goes away, so the subscription does not outlive it.</summary>
        public void Detach()
        {
            Gnss.SnapshotUpdated -= OnSnapshot;
        }

        /// <summary>Metres as cm under 1 m, otherwise as m.</summary>
        /// <param name="metres">The value in metres.</param>
        /// <returns>The value as text with its unit.</returns>
        protected static string Cm(double metres)
        {
            return metres < 1 ? $"{(metres * 100).ToString("0.0", Num)} cm" : $"{metres.ToString("0.00", Num)} m";
        }

        /// <summary>Accepts both "1.8" and "1,8".</summary>
        /// <param name="text">The typed text, if any.</param>
        /// <param name="value">The number.</param>
        /// <returns>True for a number.</returns>
        protected static bool TryParse(string? text, out double value)
        {
            return double.TryParse(text?.Replace(',', '.'), NumberStyles.Float, Num, out value);
        }

        /// <summary>Checks what the page itself needs before measuring.</summary>
        /// <returns>What is wrong, for the user; null when measuring can start.</returns>
        protected abstract string? CheckTarget();

        /// <summary>Builds the point from the averaged epochs.</summary>
        /// <param name="averager">The averaged epochs; at least one.</param>
        /// <returns>The measured point.</returns>
        protected abstract SurveyPoint Build(PointAverager averager);

        /// <summary>Shows the measured point.</summary>
        /// <param name="point">The measured point.</param>
        protected abstract void Show(SurveyPoint point);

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

        /// <summary>Starts averaging epochs with the chosen options.</summary>
        [RelayCommand]
        private void Measure()
        {
            ErrorText = string.Empty;
            if (Projects.Current is null)
            {
                ErrorText = Strings.NoOpenProject;
                return;
            }

            if (Gnss.State != ConnectionState.Connected)
            {
                ErrorText = Strings.NoConnectedReceiver;
                return;
            }

            if (CheckTarget() is string problem)
            {
                ErrorText = problem;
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

            Settings.Set(AntennaKey, antenna);
            Settings.Set(EpochsKey, n);
            Settings.Set(MinFixKey, MinimumFixIndex);

            averager = new PointAverager(new RecordingOptions
            {
                Epochs = n,
                MinimumFix = (MinimumFix)Math.Clamp(MinimumFixIndex, 0, 3),
                AntennaHeight = antenna,
            });
            Progress = 0;
            ProgressText = Strings.WaitingForEpoch;
            IsMeasuring = true;
            Gnss.SnapshotUpdated += OnSnapshot;
        }

        /// <summary>Stops measuring; the epochs so far give the result, if there are any.</summary>
        [RelayCommand]
        private void Stop()
        {
            Gnss.SnapshotUpdated -= OnSnapshot;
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
            Result = null;
            Measure();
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
                    Gnss.SnapshotUpdated -= OnSnapshot;
                    IsMeasuring = false;
                    Finish();
                }
            });
        }

        /// <summary>
        /// Adds the mountpoint and the distance to the station when the corrections come through the phone. A receiver
        /// can also get them by itself (radio, its own SIM card); then only what it reports is kept.
        /// </summary>
        /// <param name="p">The measured point.</param>
        /// <returns>The point with the source of its corrections.</returns>
        private SurveyPoint WithSource(SurveyPoint p)
        {
            if (p.Corrections is not CorrectionInfo info || Gnss.IsBuiltIn)
            {
                return p;
            }

            var stats = ntrip.GetStats();
            return stats.State == NtripState.Receiving
                ? p with { Corrections = info with { Mountpoint = ntrip.Mountpoint, Baseline = stats.BaselineKm * 1000 } }
                : p;
        }

        /// <summary>Takes the averaged epochs as the result and lets the page show it.</summary>
        private void Finish()
        {
            Result = WithSource(Build(averager!));
            Show(Result);
            HasResult = true;
        }
    }
}
