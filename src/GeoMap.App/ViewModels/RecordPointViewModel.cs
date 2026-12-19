using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using GeoMap.Core.Survey;

namespace GeoMap.App.ViewModels;

/// <summary>Measuring one point: settings, live averaging progress, result, save.</summary>
public sealed partial class RecordPointViewModel : ObservableObject
{
    private const string AntennaKey = "record.antennaHeight";
    private const string EpochsKey = "record.epochs";
    private const string MinFixKey = "record.minFix";
    private const string CodeKey = "record.lastCode";

    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    private readonly GnssService _gnss;
    private readonly ProjectService _projects;
    private PointAverager? _averager;
    private SurveyPoint? _result;

    public RecordPointViewModel(GnssService gnss, ProjectService projects)
    {
        _gnss = gnss;
        _projects = projects;

        name = projects.NextPointName();
        code = Preferences.Default.Get(CodeKey, "");
        antennaHeight = Preferences.Default.Get(AntennaKey, 1.8).ToString("0.000", Num);
        epochs = Preferences.Default.Get(EpochsKey, 5).ToString(Num);
        minimumFixIndex = Preferences.Default.Get(MinFixKey, (int)MinimumFix.RtkFixed);
    }

    public string[] MinimumFixOptions { get; } = ["Всяко решение", "DGPS или по-добро", "RTK Float или Fixed", "Само RTK Fixed"];

    [ObservableProperty] private string name;
    [ObservableProperty] private string code;
    [ObservableProperty] private string description = "";
    [ObservableProperty] private string antennaHeight;
    [ObservableProperty] private string epochs;
    [ObservableProperty] private int minimumFixIndex;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIdle))] private bool isMeasuring;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIdle))] private bool hasResult;
    [ObservableProperty] private string progressText = "";
    [ObservableProperty] private double progress;
    [ObservableProperty] private string resultText = "";
    [ObservableProperty] private string errorText = "";

    public bool IsIdle => !IsMeasuring && !HasResult;

    /// <summary>Raised when the page should close (saved or cancelled).</summary>
    public event EventHandler? CloseRequested;

    [RelayCommand]
    private void Measure()
    {
        ErrorText = "";
        if (_projects.Current is null)
        {
            ErrorText = "Няма отворен проект.";
            return;
        }
        if (_gnss.State != ConnectionState.Connected)
        {
            ErrorText = "Няма свързан приемник.";
            return;
        }
        if (string.IsNullOrWhiteSpace(Name))
        {
            ErrorText = "Въведете номер на точката.";
            return;
        }
        if (_projects.Current.PointNameExists(Name.Trim()))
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

        _averager = new PointAverager(new RecordingOptions
        {
            Epochs = n,
            MinimumFix = (MinimumFix)Math.Clamp(MinimumFixIndex, 0, 3),
            AntennaHeight = antenna,
        });
        Progress = 0;
        ProgressText = "Изчакване на епоха…";
        IsMeasuring = true;
        _gnss.SnapshotUpdated += OnSnapshot;
    }

    [RelayCommand]
    private void Stop()
    {
        _gnss.SnapshotUpdated -= OnSnapshot;
        IsMeasuring = false;

        // Stopping early keeps what was measured, if anything.
        if (_averager is { Accepted: > 0 })
            Finish();
    }

    [RelayCommand]
    private void Repeat()
    {
        HasResult = false;
        _result = null;
        Measure();
    }

    [RelayCommand]
    private void Save()
    {
        if (_result is null)
            return;
        try
        {
            _projects.AddPoint(_result);
            Preferences.Default.Set(CodeKey, Code?.Trim() ?? "");
            try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
            catch (Exception) { /* no haptics on this phone */ }
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ErrorText = $"Грешка при запис: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _gnss.SnapshotUpdated -= OnSnapshot;
        IsMeasuring = false;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called by the page when it goes away, so the subscription does not outlive it.</summary>
    public void Detach() => _gnss.SnapshotUpdated -= OnSnapshot;

    private void OnSnapshot(object? sender, GnssSnapshot s) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!IsMeasuring || _averager is null)
                return;

            var result = _averager.Add(s);
            var total = _averager.Options.Epochs;
            Progress = (double)_averager.Accepted / total;

            var text = $"{_averager.Accepted} / {total} {(total == 1 ? "епоха" : "епохи")}";
            if (_averager.CurrentStdDev is { } sd)
                text += $" · σ X {Cm(sd.X)} Y {Cm(sd.Y)}" + (sd.H is { } h ? $" H {Cm(h)}" : "");
            if (result != EpochResult.Accepted)
                text += "\n" + RejectReason(result, s);
            ProgressText = text;

            if (_averager.IsComplete)
            {
                _gnss.SnapshotUpdated -= OnSnapshot;
                IsMeasuring = false;
                Finish();
            }
        });

    private void Finish()
    {
        _result = _averager!.Build(Name.Trim(), Code, Description, _gnss.DeviceName);
        var r = _result;
        ResultText =
            $"X {r.X.ToString("0.000", Num)}   Y {r.Y.ToString("0.000", Num)}\n" +
            $"H {(r.H is { } h ? h.ToString("0.000", Num) : "—")}   (антена {r.AntennaHeight.ToString("0.000", Num)})\n" +
            $"{r.Quality.ToDisplayText()} · {r.Epochs} {(r.Epochs == 1 ? "епоха" : "епохи")}" +
            (r.StdDevX is { } sx && r.StdDevY is { } sy ? $" · σ {Cm(Math.Sqrt(sx * sx + sy * sy))} / {(r.StdDevH is { } sh ? Cm(sh) : "—")}" : "");
        HasResult = true;
    }

    private static string RejectReason(EpochResult r, GnssSnapshot s) => r switch
    {
        EpochResult.RejectedNoPosition => "Пропусната: няма позиция",
        EpochResult.RejectedFix => $"Пропусната: {s.Quality.ToDisplayText()}",
        EpochResult.RejectedAccuracy => "Пропусната: ниска точност",
        _ => "",
    };

    private static string Cm(double metres) =>
        metres < 1 ? $"{(metres * 100).ToString("0.0", Num)} cm" : $"{metres.ToString("0.00", Num)} m";

    /// <summary>Accepts both "1.8" and "1,8".</summary>
    private static bool TryParse(string? text, out double value) =>
        double.TryParse(text?.Replace(',', '.'), NumberStyles.Float, Num, out value);
}
