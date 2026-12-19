using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using GeoMap.Core.Survey;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace GeoMap.App.ViewModels
{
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
        private PointAverager? averager;
        private SurveyPoint? result;

        [ObservableProperty] private string name;
        [ObservableProperty] private string code;
        [ObservableProperty] private string description = "";
        [ObservableProperty] private string antennaHeight;
        [ObservableProperty] private string epochs;
        [ObservableProperty] private int minimumFixIndex;

        [ObservableProperty][NotifyPropertyChangedFor(nameof(IsIdle))] private bool isMeasuring;
        [ObservableProperty][NotifyPropertyChangedFor(nameof(IsIdle))] private bool hasResult;
        [ObservableProperty] private string progressText = "";
        [ObservableProperty] private double progress;
        [ObservableProperty] private string resultText = "";
        [ObservableProperty] private string errorText = "";

        /// <summary>Creates the view model with the saved recording options.</summary>
        public RecordPointViewModel(GnssService gnss, ProjectService projects)
        {
            this.gnss = gnss;
            this.projects = projects;

            name = projects.NextPointName();
            code = Preferences.Default.Get(CodeKey, "");
            antennaHeight = Preferences.Default.Get(AntennaKey, 1.8).ToString("0.000", Num);
            epochs = Preferences.Default.Get(EpochsKey, 5).ToString(Num);
            minimumFixIndex = Preferences.Default.Get(MinFixKey, (int)MinimumFix.RtkFixed);
        }

        /// <summary>Raised when the page should close (saved or cancelled).</summary>
        public event EventHandler? CloseRequested;

        /// <summary>The minimum fix choices for the picker, in the order of <see cref="MinimumFix"/>.</summary>
        public string[] MinimumFixOptions { get; } = ["Всяко решение", "DGPS или по-добро", "RTK Float или Fixed", "Само RTK Fixed"];

        /// <summary>Whether neither measuring nor showing a result.</summary>
        public bool IsIdle => !IsMeasuring && !HasResult;

        /// <summary>Called by the page when it goes away, so the subscription does not outlive it.</summary>
        public void Detach()
        {
            gnss.SnapshotUpdated -= OnSnapshot;
        }

        /// <summary>Why an epoch was skipped, for the progress line.</summary>
        private static string RejectReason(EpochResult r, GnssSnapshot s)
        {
            return r switch
            {
                EpochResult.RejectedNoPosition => "Пропусната: няма позиция",
                EpochResult.RejectedFix => $"Пропусната: {s.Quality.ToDisplayText()}",
                EpochResult.RejectedAccuracy => "Пропусната: ниска точност",
                _ => "",
            };
        }

        /// <summary>Metres as cm under 1 m, otherwise as m.</summary>
        private static string Cm(double metres)
        {
            return metres < 1 ? $"{(metres * 100).ToString("0.0", Num)} cm" : $"{metres.ToString("0.00", Num)} m";
        }

        /// <summary>Accepts both "1.8" and "1,8".</summary>
        private static bool TryParse(string? text, out double value)
        {
            return double.TryParse(text?.Replace(',', '.'), NumberStyles.Float, Num, out value);
        }

        /// <summary>Starts averaging epochs with the chosen options.</summary>
        [RelayCommand]
        private void Measure()
        {
            ErrorText = "";
            if (projects.Current is null)
            {
                ErrorText = "Няма отворен проект.";
                return;
            }

            if (gnss.State != ConnectionState.Connected)
            {
                ErrorText = "Няма свързан приемник.";
                return;
            }

            if (string.IsNullOrWhiteSpace(Name))
            {
                ErrorText = "Въведете номер на точката.";
                return;
            }

            if (projects.Current.PointNameExists(Name.Trim()))
            {
                ErrorText = $"Точка „{Name.Trim()}“ вече съществува.";
                return;
            }

            if (!TryParse(AntennaHeight, out var antenna) || antenna is < 0 or > 10)
            {
                ErrorText = "Височината на антената трябва да е между 0 и 10 m.";
                return;
            }

            if (!int.TryParse(Epochs, NumberStyles.Integer, Num, out var n) || n is < 1 or > 3600)
            {
                ErrorText = "Броят епохи трябва да е между 1 и 3600.";
                return;
            }

            Preferences.Default.Set(AntennaKey, antenna);
            Preferences.Default.Set(EpochsKey, n);
            Preferences.Default.Set(MinFixKey, MinimumFixIndex);

            averager = new PointAverager(new RecordingOptions
            {
                Epochs = n,
                MinimumFix = (MinimumFix)Math.Clamp(MinimumFixIndex, 0, 3),
                AntennaHeight = antenna,
            });
            Progress = 0;
            ProgressText = "Изчакване на епоха…";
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
                Preferences.Default.Set(CodeKey, Code?.Trim() ?? "");
                try
                {
                    HapticFeedback.Default.Perform(HapticFeedbackType.LongPress);
                }
                catch (Exception) { /* no haptics on this phone */ }

                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                ErrorText = $"Грешка при запис: {ex.Message}";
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
        private void OnSnapshot(object? sender, GnssSnapshot s)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!IsMeasuring || averager is null)
                {
                    return;
                }

                var result = averager.Add(s);
                var total = averager.Options.Epochs;
                Progress = (double)averager.Accepted / total;

                var text = $"{averager.Accepted} / {total} {(total == 1 ? "епоха" : "епохи")}";
                if (averager.CurrentStdDev is { } sd)
                {
                    text += $" · σ X {Cm(sd.X)} Y {Cm(sd.Y)}" + (sd.H is { } h ? $" H {Cm(h)}" : "");
                }

                if (result != EpochResult.Accepted)
                {
                    text += "\n" + RejectReason(result, s);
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
                $"X {r.X.ToString("0.000", Num)}   Y {r.Y.ToString("0.000", Num)}\n" +
                $"H {(r.H is { } h ? h.ToString("0.000", Num) : "—")}   (антена {r.AntennaHeight.ToString("0.000", Num)})\n" +
                $"{r.Quality.ToDisplayText()} · {r.Epochs} {(r.Epochs == 1 ? "епоха" : "епохи")}" +
                (r.StdDevX is { } sx && r.StdDevY is { } sy ? $" · σ {Cm(Math.Sqrt(sx * sx + sy * sy))} / {(r.StdDevH is { } sh ? Cm(sh) : "—")}" : "");
            HasResult = true;
        }
    }
}
