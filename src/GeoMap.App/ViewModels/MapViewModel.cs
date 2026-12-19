using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Coordinates;
using GeoMap.Core.Gnss;
using GeoMap.Core.Ntrip;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace GeoMap.App.ViewModels
{
    /// <summary>Status panel over the map: fix, satellites, accuracy, CCS2005 coordinates.</summary>
    public sealed partial class MapViewModel : ObservableObject
    {
        // Survey convention: decimal point everywhere, whatever the phone's language.
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>No epoch for this long means the data is stale.</summary>
        private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);

        private readonly GnssService gnss;
        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly NtripService ntrip;
        private readonly IDispatcherTimer staleTimer;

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

        /// <summary>
        /// Creates the view model; it follows the receiver, the project and NTRIP, and checks for a stale position.
        /// </summary>
        public MapViewModel(GnssService gnss, ProjectService projects, CalibrationService calibration, NtripService ntrip, IDispatcher dispatcher)
        {
            this.gnss = gnss;
            this.ntrip = ntrip;
            isCompact = Preferences.Default.Get("map.compactPanel", false);
            this.ntrip.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateNtrip);
            this.projects = projects;
            this.calibration = calibration;
            this.calibration.Changed += (_, _) =>
            {
                UpdateProject();
                Update(Snapshot);
            };
            this.projects.CurrentChanged += (_, _) => UpdateProject();
            this.projects.PointsChanged += (_, _) => UpdateProject();
            this.gnss.SnapshotUpdated += (_, s) => MainThread.BeginInvokeOnMainThread(() => Update(s));
            this.gnss.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateConnection);

            staleTimer = dispatcher.CreateTimer();
            staleTimer.Interval = TimeSpan.FromSeconds(1);
            staleTimer.Tick += (_, _) =>
            {
                CheckStale();
                UpdateNtrip();
            };
            staleTimer.Start();

            UpdateConnection();
            Update(GnssSnapshot.Empty);
            UpdateProject();
        }

        /// <summary>Raised on the main thread with each new position, for the map layer.</summary>
        public event EventHandler<GnssSnapshot>? PositionUpdated;

        /// <summary>One-line summary for the folded panel.</summary>
        public string CompactText => $"{AccuracyText} · {SatellitesText} сат. · {CorrectionAgeText}";

        /// <summary>The receiver's latest state.</summary>
        public GnssSnapshot Snapshot { get; private set; } = GnssSnapshot.Empty;

        /// <summary>The colour of a fix type: green fixed, orange float, red none.</summary>
        public static Color ColorFor(FixQuality q)
        {
            return q switch
            {
                FixQuality.RtkFixed => Color.FromArgb("#2E7D32"),
                FixQuality.RtkFloat => Color.FromArgb("#F9A825"),
                FixQuality.Dgps => Color.FromArgb("#1565C0"),
                FixQuality.Autonomous or FixQuality.Pps => Color.FromArgb("#C62828"),
                _ => Colors.Gray,
            };
        }

        /// <summary>"0.8 / 1.5 cm" while both are under a metre, otherwise "1.25 / 2.40 m".</summary>
        internal static string FormatAccuracy(double? horizontal, double? vertical)
        {
            if (horizontal is null && vertical is null)
            {
                return "—";
            }

            var centimetres = (horizontal ?? 0) < 1 && (vertical ?? 0) < 1;
            string F(double? v)
            {
                return v is null ? "—" : centimetres ? (v.Value * 100).ToString("0.0", Num) : v.Value.ToString("0.00", Num);
            }

            return $"{F(horizontal)} / {F(vertical)} {(centimetres ? "cm" : "m")}";
        }

        /// <summary>A value for the panel; "—" for null.</summary>
        private static string Format(double? value, string format)
        {
            return value?.ToString(format, Num) ?? "—";
        }

        /// <summary>Updates the compact panel text.</summary>
        partial void OnAccuracyTextChanged(string value)
        {
            OnPropertyChanged(nameof(CompactText));
        }

        /// <summary>Updates the compact panel text.</summary>
        partial void OnSatellitesTextChanged(string value)
        {
            OnPropertyChanged(nameof(CompactText));
        }

        /// <summary>Updates the compact panel text.</summary>
        partial void OnCorrectionAgeTextChanged(string value)
        {
            OnPropertyChanged(nameof(CompactText));
        }

        /// <summary>Remembers whether the panel is compact.</summary>
        partial void OnIsCompactChanged(bool value)
        {
            Preferences.Default.Set("map.compactPanel", value);
        }

        /// <summary>Switches between the full and the compact panel.</summary>
        [RelayCommand]
        private void TogglePanel()
        {
            IsCompact = !IsCompact;
        }

        /// <summary>Opens the receiver page.</summary>
        [RelayCommand]
        private Task OpenReceiverAsync()
        {
            return Shell.Current.GoToAsync("//receiver");
        }

        /// <summary>Opens the NTRIP page.</summary>
        [RelayCommand]
        private Task OpenNtripAsync()
        {
            return Shell.Current.GoToAsync("//receiver/ntrip");
        }

        /// <summary>Updates the NTRIP icon and its colour.</summary>
        private void UpdateNtrip()
        {
            var st = ntrip.GetStats();
            HasNtrip = ntrip.IsRunning || st.State == NtripState.Failed;
            NtripColor = st.State switch
            {
                NtripState.Receiving when st.SecondsSinceData <= 5 => Color.FromArgb("#2E7D32"),
                NtripState.Failed => Color.FromArgb("#C62828"),
                _ => Color.FromArgb("#F9A825"),
            };
        }

        /// <summary>
        /// Fills the panel from an epoch: fix, coordinates (local when calibrated), heights, accuracy and satellites.
        /// </summary>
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

                if (calibration.ToLocal(x, y) is { } local)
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
                    if (calibration.ToLocalHeight(gx, gy, ell - antenna) is { } localH)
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

        /// <summary>Updates the connection line of the panel.</summary>
        private void UpdateConnection()
        {
            IsConnected = gnss.State == ConnectionState.Connected;
            ConnectionText = gnss.State switch
            {
                ConnectionState.Connected => gnss.DeviceName ?? "Свързан",
                ConnectionState.Connecting => $"Свързване с {gnss.DeviceName}…",
                _ => "Няма приемник",
            };

            if (gnss.State != ConnectionState.Connected)
            {
                Update(GnssSnapshot.Empty);
            }
        }

        /// <summary>Updates the project line of the panel.</summary>
        private void UpdateProject()
        {
            HasProject = projects.Current is not null;
            ProjectText = projects.Current is { } p
                ? $"{p.Name} · {projects.Points.Count} т." + (calibration.IsApplied ? " · калибр." : "")
                : "Няма отворен проект";
        }

        /// <summary>Shows "no data" when the receiver has been silent for a few seconds.</summary>
        private void CheckStale()
        {
            if (gnss.State == ConnectionState.Connected &&
                Snapshot.ReceivedAt != default &&
                DateTimeOffset.UtcNow - Snapshot.ReceivedAt > StaleAfter)
            {
                FixText = "Няма данни";
                FixColor = Colors.Gray;
            }
        }
    }
}
