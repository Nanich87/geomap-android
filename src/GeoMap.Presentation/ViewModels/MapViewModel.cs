namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Ntrip;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Graphics;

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
        private readonly IUiTimer staleTimer;
        private readonly INavigationService navigation;
        private readonly ISettings settings;
        private readonly IUiThread uiThread;

        /// <summary>
        /// Creates the view model; it follows the receiver, the project and NTRIP, and checks for a stale position.
        /// </summary>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="projects">The projects.</param>
        /// <param name="calibration">The calibration, for local coordinates.</param>
        /// <param name="ntrip">The NTRIP client, for its indicator.</param>
        /// <param name="navigation">Opens the other pages.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public MapViewModel(GnssService gnss, ProjectService projects, CalibrationService calibration, NtripService ntrip, INavigationService navigation, ISettings settings, IUiThread uiThread)
        {
            this.navigation = navigation;
            this.settings = settings;
            this.uiThread = uiThread;
            this.gnss = gnss;
            this.ntrip = ntrip;
            IsCompact = settings.Get("map.compactPanel", false);
            this.ntrip.Changed += (_, _) => uiThread.Post(UpdateNtrip);
            this.projects = projects;
            this.calibration = calibration;
            this.calibration.Changed += (_, _) =>
            {
                UpdateProject();
                Update(Snapshot);
            };
            this.projects.CurrentChanged += (_, _) => UpdateProject();
            this.projects.PointsChanged += (_, _) => UpdateProject();
            this.gnss.SnapshotUpdated += (_, s) => uiThread.Post(() => Update(s));
            this.gnss.StateChanged += (_, _) => uiThread.Post(UpdateConnection);

            staleTimer = uiThread.CreateTimer(TimeSpan.FromSeconds(1), () =>
            {
                CheckStale();
                UpdateNtrip();
            });
            staleTimer.Start();

            UpdateConnection();
            Update(GnssSnapshot.Empty);
            UpdateProject();
        }

        /// <summary>Raised on the main thread with each new position, for the map layer.</summary>
        public event EventHandler<GnssSnapshot>? PositionUpdated;

        /// <summary>The receiver's connection state.</summary>
        [ObservableProperty]
        public partial string ConnectionText { get; set; } = string.Empty;

        /// <summary>Whether a receiver is connected.</summary>
        [ObservableProperty]
        public partial bool IsConnected { get; set; }

        /// <summary>The current fix, e.g. "RTK Fixed".</summary>
        [ObservableProperty]
        public partial string FixText { get; set; } = string.Empty;

        /// <summary>The colour of the fix: green for RTK Fixed, amber for Float, blue for DGPS, red for autonomous.</summary>
        [ObservableProperty]
        public partial Color FixColor { get; set; } = Colors.Gray;

        /// <summary>The satellites used and in view.</summary>
        [ObservableProperty]
        public partial string SatellitesText { get; set; } = "—";

        /// <summary>The satellites in view, for the sky view; empty without a receiver.</summary>
        [ObservableProperty]
        public partial IReadOnlyList<SkySatellite> Satellites { get; set; } = [];

        /// <summary>Why the sky view is empty or incomplete; empty when it is complete.</summary>
        [ObservableProperty]
        public partial string SatellitesNote { get; set; } = string.Empty;

        /// <summary>The dilution of precision: HDOP, VDOP and PDOP.</summary>
        [ObservableProperty]
        public partial string DopText { get; set; } = "—";

        /// <summary>The horizontal and vertical accuracy from GST.</summary>
        [ObservableProperty]
        public partial string AccuracyText { get; set; } = "—";

        /// <summary>The current X (northing).</summary>
        [ObservableProperty]
        public partial string XText { get; set; } = "—";

        /// <summary>The current Y (easting).</summary>
        [ObservableProperty]
        public partial string YText { get; set; } = "—";

        /// <summary>The current height.</summary>
        [ObservableProperty]
        public partial string HeightText { get; set; } = "—";

        /// <summary>The age of the RTK corrections in seconds.</summary>
        [ObservableProperty]
        public partial string CorrectionAgeText { get; set; } = "—";

        /// <summary>The open project's name and point count.</summary>
        [ObservableProperty]
        public partial string ProjectText { get; set; } = string.Empty;

        /// <summary>The X caption, which names the local system when the project is calibrated.</summary>
        [ObservableProperty]
        public partial string XCaption { get; set; } = Strings.XNorth;

        /// <summary>The Y caption, which names the local system when the project is calibrated.</summary>
        [ObservableProperty]
        public partial string YCaption { get; set; } = Strings.YEast;

        /// <summary>The height caption, which names the local system when the project is calibrated.</summary>
        [ObservableProperty]
        public partial string HCaption { get; set; } = "H, m";

        /// <summary>Whether a project is open.</summary>
        [ObservableProperty]
        public partial bool HasProject { get; set; }

        /// <summary>Whether the panel shows one line instead of the full table; remembered between runs.</summary>
        [ObservableProperty]
        public partial bool IsCompact { get; set; }

        /// <summary>Whether the NTRIP client runs, so its indicator is shown.</summary>
        [ObservableProperty]
        public partial bool HasNtrip { get; set; }

        /// <summary>The NTRIP indicator: green when corrections arrive, red on an error, amber otherwise.</summary>
        [ObservableProperty]
        public partial Color NtripColor { get; set; } = Colors.Gray;

        /// <summary>The satellites used and in view with their unit, for the folded panel and the sky view.</summary>
        public string CompactSatellitesText => string.Format(CultureInfo.CurrentCulture, Strings.CompactSatellites, SatellitesText);

        /// <summary>The receiver's latest state.</summary>
        public GnssSnapshot Snapshot { get; private set; } = GnssSnapshot.Empty;

        /// <summary>The colour of a fix type: green fixed, orange float, red none.</summary>
        /// <param name="q">The fix quality.</param>
        /// <returns>The colour.</returns>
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
        /// <param name="horizontal">The horizontal accuracy, metres, if known.</param>
        /// <param name="vertical">The vertical accuracy, metres, if known.</param>
        /// <returns>The text; "—" when neither is known.</returns>
        public static string FormatAccuracy(double? horizontal, double? vertical)
        {
            if (horizontal is null && vertical is null)
            {
                return "—";
            }

            var centimetres = (horizontal ?? 0) < 1 && (vertical ?? 0) < 1;

            return $"{FormatAccuracyValue(horizontal, centimetres)} / {FormatAccuracyValue(vertical, centimetres)} {(centimetres ? "cm" : "m")}";
        }

        /// <summary>One accuracy value in centimetres or metres, or a dash when it is not known.</summary>
        /// <param name="metres">The accuracy in metres.</param>
        /// <param name="centimetres">Whether to show it in centimetres (one decimal) rather than metres (two decimals).</param>
        /// <returns>The value as text without the unit.</returns>
        private static string FormatAccuracyValue(double? metres, bool centimetres)
        {
            if (metres is not double m)
            {
                return "—";
            }

            return centimetres ? (m * 100).ToString("0.0", Num) : m.ToString("0.00", Num);
        }

        /// <summary>A value for the panel; "—" for null.</summary>
        /// <param name="value">The value, if any.</param>
        /// <param name="format">The number format, e.g. "0.000".</param>
        /// <returns>The value as text.</returns>
        private static string Format(double? value, string format)
        {
            return value?.ToString(format, Num) ?? "—";
        }

        /// <summary>Updates the text with the unit.</summary>
        /// <param name="value">The new text.</param>
        partial void OnSatellitesTextChanged(string value)
        {
            OnPropertyChanged(nameof(CompactSatellitesText));
        }

        /// <summary>Remembers whether the panel is compact.</summary>
        /// <param name="value">Whether the panel is compact.</param>
        partial void OnIsCompactChanged(bool value)
        {
            settings.Set("map.compactPanel", value);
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
            return navigation.GoToAsync("//receiver");
        }

        /// <summary>Opens the sky view.</summary>
        [RelayCommand]
        private Task OpenSatellitesAsync()
        {
            return navigation.GoToAsync("satellites");
        }

        /// <summary>Opens the NTRIP page.</summary>
        [RelayCommand]
        private Task OpenNtripAsync()
        {
            return navigation.GoToAsync("//receiver/ntrip");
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
        /// <param name="s">The latest epoch.</param>
        private void Update(GnssSnapshot s)
        {
            Snapshot = s;

            FixText = s.Quality.ToDisplayText();
            FixColor = ColorFor(s.Quality);
            SatellitesText = $"{s.SatellitesUsed?.ToString(Num) ?? "—"}/{s.SatellitesInView?.ToString(Num) ?? "—"}";
            UpdateSatellites(s);
            DopText = $"H {Format(s.Hdop, "0.0")}  V {Format(s.Vdop, "0.0")}  P {Format(s.Pdop, "0.0")}";
            AccuracyText = FormatAccuracy(s.HorizontalAccuracy, s.VerticalAccuracy);
            CorrectionAgeText = s.CorrectionAge is double age ? $"{age.ToString("0.0", Num)} s" : "—";
            HeightText = s.AltitudeMsl is double h ? h.ToString("0.000", Num) : "—";
            XCaption = Strings.XNorth;
            YCaption = Strings.YEast;
            HCaption = s.HeightModel is string model ? string.Format(CultureInfo.CurrentCulture, Strings.HeightWithModel, model) : "H, m";

            if (s.HasPosition)
            {
                var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);

                if (calibration.ToLocal(x, y) is { } local)
                {
                    XCaption = Strings.XLocal;
                    YCaption = Strings.YLocal;
                    (x, y) = local;
                }

                XText = x.ToString("0.000", Num);
                YText = y.ToString("0.000", Num);

                // Local height is for the ground mark: the antenna height from the point recording settings is removed.
                if (s.EllipsoidalHeight is double ell)
                {
                    var (gx, gy) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
                    var antenna = settings.Get("record.antennaHeight", 1.8);
                    if (calibration.ToLocalHeight(gx, gy, ell - antenna) is double localH)
                    {
                        HCaption = string.Format(CultureInfo.CurrentCulture, Strings.LocalHeightAntenna, antenna.ToString("0.00", Num));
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

        /// <summary>Updates the sky view's satellites and the note about missing data.</summary>
        /// <param name="s">The latest epoch.</param>
        private void UpdateSatellites(GnssSnapshot s)
        {
            Satellites = s.Satellites;
            if (gnss.State != ConnectionState.Connected)
            {
                SatellitesNote = Strings.NoReceiver;
            }
            else if (s.Satellites.Count == 0)
            {
                SatellitesNote = Strings.NoSatelliteList;
            }
            else
            {
                SatellitesNote = s.Satellites.All(x => x.IsUsed is null) ? Strings.NoUsedSatellites : string.Empty;
            }
        }

        /// <summary>Updates the connection line of the panel.</summary>
        private void UpdateConnection()
        {
            IsConnected = gnss.State == ConnectionState.Connected;
            ConnectionText = gnss.State switch
            {
                ConnectionState.Connected => gnss.DeviceName ?? Strings.Connected,
                ConnectionState.Connecting => string.Format(CultureInfo.CurrentCulture, Strings.ConnectingTo, gnss.DeviceName),
                _ => Strings.NoReceiver,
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
            ProjectText = projects.Current is Data.GeoPackageProject p
                ? string.Format(CultureInfo.CurrentCulture, Strings.ProjectStatus, p.Name, projects.Points.Count) + (calibration.IsApplied ? Strings.CalibratedSuffix : string.Empty)
                : Strings.NoOpenProjectShort;
        }

        /// <summary>Shows "no data" when the receiver has been silent for a few seconds.</summary>
        private void CheckStale()
        {
            if (gnss.State == ConnectionState.Connected &&
                Snapshot.ReceivedAt != default &&
                DateTimeOffset.UtcNow - Snapshot.ReceivedAt > StaleAfter)
            {
                FixText = Strings.NoData;
                FixColor = Colors.Gray;
            }
        }
    }
}
