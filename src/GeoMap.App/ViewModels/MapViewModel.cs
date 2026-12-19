using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Coordinates;
using GeoMap.Core.Gnss;
using GeoMap.Core.Ntrip;

namespace GeoMap.App.ViewModels;

/// <summary>Status panel over the map: fix, satellites, accuracy, CCS2005 coordinates.</summary>
public sealed partial class MapViewModel : ObservableObject
{
    // Survey convention: decimal point everywhere, whatever the phone's language.
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    /// <summary>No epoch for this long means the data is stale.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);

    private readonly GnssService _gnss;
    private readonly ProjectService _projects;
    private readonly CalibrationService _calibration;
    private readonly NtripService _ntrip;
    private readonly IDispatcherTimer _staleTimer;

    public MapViewModel(GnssService gnss, ProjectService projects, CalibrationService calibration, NtripService ntrip, IDispatcher dispatcher)
    {
        _gnss = gnss;
        _ntrip = ntrip;
        isCompact = Preferences.Default.Get("map.compactPanel", false);
        _ntrip.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateNtrip);
        _projects = projects;
        _calibration = calibration;
        _calibration.Changed += (_, _) =>
        {
            UpdateProject();
            Update(Snapshot);
        };
        _projects.CurrentChanged += (_, _) => UpdateProject();
        _projects.PointsChanged += (_, _) => UpdateProject();
        _gnss.SnapshotUpdated += (_, s) => MainThread.BeginInvokeOnMainThread(() => Update(s));
        _gnss.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateConnection);

        _staleTimer = dispatcher.CreateTimer();
        _staleTimer.Interval = TimeSpan.FromSeconds(1);
        _staleTimer.Tick += (_, _) =>
        {
            CheckStale();
            UpdateNtrip();
        };
        _staleTimer.Start();

        UpdateConnection();
        Update(GnssSnapshot.Empty);
        UpdateProject();
    }

    /// <summary>Raised on the main thread with each new position, for the map layer.</summary>
    public event EventHandler<GnssSnapshot>? PositionUpdated;

    [ObservableProperty] private string connectionText = "";
    [ObservableProperty] private bool isConnected;
    [ObservableProperty] private string fixText = "";
    [ObservableProperty] private Color fixColor = Colors.Gray;
    [ObservableProperty] private string satellitesText = "—";
    [ObservableProperty] private string dopText = "—";
    [ObservableProperty] private string accuracyText = "—";
    [ObservableProperty] private string xText = "—";
    [ObservableProperty] private string yText = "—";
    [ObservableProperty] private string heightText = "—";
    [ObservableProperty] private string correctionAgeText = "—";
    [ObservableProperty] private string projectText = "";
    [ObservableProperty] private string xCaption = "X (север), m";
    [ObservableProperty] private string yCaption = "Y (изток), m";
    [ObservableProperty] private string hCaption = "H, m";
    [ObservableProperty] private bool hasProject;
    [ObservableProperty] private bool isCompact;
    [ObservableProperty] private bool hasNtrip;
    [ObservableProperty] private Color ntripColor = Colors.Gray;

    /// <summary>One-line summary for the folded panel.</summary>
    public string CompactText => $"{AccuracyText} · {SatellitesText} сат. · {CorrectionAgeText}";

    partial void OnAccuracyTextChanged(string value) => OnPropertyChanged(nameof(CompactText));
    partial void OnSatellitesTextChanged(string value) => OnPropertyChanged(nameof(CompactText));
    partial void OnCorrectionAgeTextChanged(string value) => OnPropertyChanged(nameof(CompactText));
    partial void OnIsCompactChanged(bool value) => Preferences.Default.Set("map.compactPanel", value);

    [RelayCommand]
    private void TogglePanel() => IsCompact = !IsCompact;

    [RelayCommand]
    private Task OpenReceiverAsync() => Shell.Current.GoToAsync("//receiver");

    [RelayCommand]
    private Task OpenNtripAsync() => Shell.Current.GoToAsync("//receiver/ntrip");

    private void UpdateNtrip()
    {
        var st = _ntrip.GetStats();
        HasNtrip = _ntrip.IsRunning || st.State == NtripState.Failed;
        NtripColor = st.State switch
        {
            NtripState.Receiving when st.SecondsSinceData <= 5 => Color.FromArgb("#2E7D32"),
            NtripState.Failed => Color.FromArgb("#C62828"),
            _ => Color.FromArgb("#F9A825"),
        };
    }

    public GnssSnapshot Snapshot { get; private set; } = GnssSnapshot.Empty;

    private void Update(GnssSnapshot s)
    {
        Snapshot = s;

        FixText = s.Quality.ToDisplayText();
        FixColor = ColorFor(s.Quality);
        SatellitesText = $"{s.SatellitesUsed?.ToString(Num) ?? "—"}/{s.SatellitesInView?.ToString(Num) ?? "—"}";
        DopText = $"H {Format(s.Hdop, "0.0")}  V {Format(s.Vdop, "0.0")}  P {Format(s.Pdop, "0.0")}";
        AccuracyText = FormatAccuracy(s.HorizontalAccuracy, s.VerticalAccuracy);
        CorrectionAgeText = s.CorrectionAge is { } age ? $"{age.ToString("0.0", Num)} s" : "—";
        HeightText = s.AltitudeMsl is { } h ? h.ToString("0.000", Num) : "—";
        XCaption = "X (север), m";
        YCaption = "Y (изток), m";
        HCaption = "H, m";

        if (s.HasPosition)
        {
            var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);

            if (_calibration.ToLocal(x, y) is { } local)
            {
                XCaption = "X лок., m";
                YCaption = "Y лок., m";
                (x, y) = local;
            }
            XText = x.ToString("0.000", Num);
            YText = y.ToString("0.000", Num);

            // Local height is for the ground mark: the antenna height from the point recording settings is removed.
            if (s.EllipsoidalHeight is { } ell)
            {
                var (gx, gy) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
                var antenna = Preferences.Default.Get("record.antennaHeight", 1.8);
                if (_calibration.ToLocalHeight(gx, gy, ell - antenna) is { } localH)
                {
                    HCaption = $"H лок. −{antenna.ToString("0.00", Num)}";
                    HeightText = localH.ToString("0.000", Num);
                }
            }

            PositionUpdated?.Invoke(this, s);
        }
        else
        {
            XText = YText = "—";
        }
    }

    private void UpdateConnection()
    {
        IsConnected = _gnss.State == ConnectionState.Connected;
        ConnectionText = _gnss.State switch
        {
            ConnectionState.Connected => _gnss.DeviceName ?? "Свързан",
            ConnectionState.Connecting => $"Свързване с {_gnss.DeviceName}…",
            _ => "Няма приемник",
        };

        if (_gnss.State != ConnectionState.Connected)
            Update(GnssSnapshot.Empty);
    }

    private void UpdateProject()
    {
        HasProject = _projects.Current is not null;
        ProjectText = _projects.Current is { } p
            ? $"{p.Name} · {_projects.Points.Count} т." + (_calibration.IsApplied ? " · калибр." : "")
            : "Няма отворен проект";
    }

    private void CheckStale()
    {
        if (_gnss.State == ConnectionState.Connected &&
            Snapshot.ReceivedAt != default &&
            DateTimeOffset.UtcNow - Snapshot.ReceivedAt > StaleAfter)
        {
            FixText = "Няма данни";
            FixColor = Colors.Gray;
        }
    }

    public static Color ColorFor(FixQuality q) => q switch
    {
        FixQuality.RtkFixed => Color.FromArgb("#2E7D32"),
        FixQuality.RtkFloat => Color.FromArgb("#F9A825"),
        FixQuality.Dgps => Color.FromArgb("#1565C0"),
        FixQuality.Autonomous or FixQuality.Pps => Color.FromArgb("#C62828"),
        _ => Colors.Gray,
    };

    private static string Format(double? value, string format) =>
        value?.ToString(format, Num) ?? "—";

    /// <summary>"0.8 / 1.5 cm" while both are under a metre, otherwise "1.25 / 2.40 m".</summary>
    internal static string FormatAccuracy(double? horizontal, double? vertical)
    {
        if (horizontal is null && vertical is null)
            return "—";

        var centimetres = (horizontal ?? 0) < 1 && (vertical ?? 0) < 1;
        string F(double? v) => v is null ? "—" : centimetres ? (v.Value * 100).ToString("0.0", Num) : v.Value.ToString("0.00", Num);
        return $"{F(horizontal)} / {F(vertical)} {(centimetres ? "cm" : "m")}";
    }
}
