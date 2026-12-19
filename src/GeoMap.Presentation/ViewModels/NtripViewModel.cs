namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Ntrip;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Graphics;

    /// <summary>The NTRIP page: caster settings, mountpoint list, connection and statistics.</summary>
    public sealed partial class NtripViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly NtripService ntrip;
        private readonly GnssService gnss;
        private readonly ISettings settings;
        private readonly IUiThread uiThread;
        private IUiTimer? timer;

        /// <summary>Creates the view model with the saved settings.</summary>
        /// <param name="ntrip">The NTRIP client.</param>
        /// <param name="gnss">The receiver connection, for the distances to the mountpoints.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public NtripViewModel(NtripService ntrip, GnssService gnss, ISettings settings, IUiThread uiThread)
        {
            this.settings = settings;
            this.uiThread = uiThread;
            this.ntrip = ntrip;
            this.gnss = gnss;
            var s = ntrip.Settings;
            Host = s.Host;
            Port = s.Port.ToString(Num);
            Mountpoint = s.Mountpoint;
            Username = s.Username;
            VersionIndex = (int)s.Version;
            SendGga = s.SendGga;
            GgaInterval = ((int)s.GgaInterval.TotalSeconds).ToString(Num);
            AutoConnect = ntrip.AutoConnect;
            this.ntrip.Changed += (_, _) => uiThread.Post(Update);
            this.gnss.StateChanged += (_, _) => uiThread.Post(Update);
            Update();
        }

        /// <summary>The caster's host name.</summary>
        [ObservableProperty]
        public partial string Host { get; set; }

        /// <summary>The caster's port, as typed.</summary>
        [ObservableProperty]
        public partial string Port { get; set; }

        /// <summary>The mountpoint to stream from.</summary>
        [ObservableProperty]
        public partial string Mountpoint { get; set; }

        /// <summary>The user name.</summary>
        [ObservableProperty]
        public partial string Username { get; set; }

        /// <summary>The password; kept in secure storage.</summary>
        [ObservableProperty]
        public partial string Password { get; set; } = string.Empty;

        /// <summary>The protocol version, as the picker index of <see cref="NtripVersion"/>.</summary>
        [ObservableProperty]
        public partial int VersionIndex { get; set; }

        /// <summary>Whether the position is sent to the caster as GGA (needed by network RTK).</summary>
        [ObservableProperty]
        public partial bool SendGga { get; set; }

        /// <summary>How often GGA is sent, in seconds, as typed.</summary>
        [ObservableProperty]
        public partial string GgaInterval { get; set; }

        /// <summary>Whether the client starts when a receiver connects.</summary>
        [ObservableProperty]
        public partial bool AutoConnect { get; set; }

        /// <summary>Whether the client runs.</summary>
        [ObservableProperty]
        public partial bool IsRunning { get; set; }

        /// <summary>Whether the sourcetable is being read.</summary>
        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        /// <summary>The client's state, e.g. "Connected".</summary>
        [ObservableProperty]
        public partial string StateText { get; set; } = string.Empty;

        /// <summary>The colour of the state: green when corrections arrive, amber while waiting for them, red on an error, gray when stopped.</summary>
        [ObservableProperty]
        public partial Color StateColor { get; set; } = Colors.Gray;

        /// <summary>The last error; empty when there is none.</summary>
        [ObservableProperty]
        public partial string ErrorText { get; set; } = string.Empty;

        /// <summary>The amount of data received and the data rate.</summary>
        [ObservableProperty]
        public partial string StatsText { get; set; } = string.Empty;

        /// <summary>The RTCM message types received and how often.</summary>
        [ObservableProperty]
        public partial string MessagesText { get; set; } = string.Empty;

        /// <summary>The reference station's ID and position from the corrections, and the baseline to it.</summary>
        [ObservableProperty]
        public partial string StationText { get; set; } = string.Empty;

        /// <summary>A warning about the stream, e.g. no corrections for a while; empty when there is none.</summary>
        [ObservableProperty]
        public partial string WarningText { get; set; } = string.Empty;

        /// <summary>Whether the sourcetable was read, so the mountpoint list is shown.</summary>
        [ObservableProperty]
        public partial bool HasMountpoints { get; set; }

        /// <summary>The protocol versions for the picker, in the order of <see cref="NtripVersion"/>.</summary>
        public IReadOnlyList<string> Versions { get; } = [Strings.Ntrip1Compatible, "NTRIP 2.0"];

        /// <summary>The caster's mountpoints, nearest first.</summary>
        public ObservableCollection<MountpointItem> Mountpoints { get; } = [];

        /// <summary>Loads the saved password and starts refreshing the statistics.</summary>
        public async Task OnAppearingAsync()
        {
            if (Password.Length == 0)
            {
                Password = await ntrip.GetPasswordAsync();
            }

            timer ??= CreateTimer();
            timer.Start();
            Update();
        }

        /// <summary>Stops refreshing the statistics.</summary>
        public void OnDisappearing()
        {
            timer?.Stop();
        }

        /// <summary>Saves the auto-connect switch.</summary>
        /// <param name="value">Whether to connect by itself.</param>
        partial void OnAutoConnectChanged(bool value)
        {
            ntrip.AutoConnect = value;
        }

        /// <summary>A timer that refreshes the statistics every second.</summary>
        /// <returns>The timer, not started.</returns>
        private IUiTimer CreateTimer()
        {
            return uiThread.CreateTimer(TimeSpan.FromSeconds(1), Update);
        }

        /// <summary>Checks the typed settings; false with <see cref="ErrorText"/> set when one is wrong.</summary>
        /// <param name="settings">The settings from the form.</param>
        /// <returns>True when every field is valid.</returns>
        private bool TryBuildSettings(out NtripSettings settings)
        {
            settings = ntrip.Settings;
            ErrorText = string.Empty;
            if (string.IsNullOrWhiteSpace(Host))
            {
                ErrorText = Strings.EnterCasterAddress;
                return false;
            }

            if (!int.TryParse(Port.Trim(), NumberStyles.None, Num, out var p) || p is < 1 or > 65535)
            {
                ErrorText = Strings.InvalidPort;
                return false;
            }

            if (!int.TryParse(GgaInterval.Trim(), NumberStyles.None, Num, out var gi) || gi is < 1 or > 600)
            {
                ErrorText = Strings.GgaIntervalRange;
                return false;
            }

            settings = settings with
            {
                Host = CleanHost(Host),
                Port = p,
                Mountpoint = Mountpoint.Trim(),
                Username = Username.Trim(),
                Password = Password,
                Version = (NtripVersion)Math.Clamp(VersionIndex, 0, 1),
                SendGga = SendGga,
                GgaInterval = TimeSpan.FromSeconds(gi),
            };
            return true;
        }

        /// <summary>Accepts "http://host:port/" pasted from a provider's page.</summary>
        /// <param name="text">The typed host.</param>
        /// <returns>The host name alone.</returns>
        private string CleanHost(string text)
        {
            var h = text.Trim();
            if (h.Contains("://", StringComparison.Ordinal))
            {
                h = h[(h.IndexOf("://", StringComparison.Ordinal) + 3)..];
            }

            h = h.TrimEnd('/');
            var slash = h.IndexOf('/');
            if (slash >= 0)
            {
                h = h[..slash];
            }

            var colon = h.LastIndexOf(':');
            if (colon > 0 && int.TryParse(h[(colon + 1)..], NumberStyles.None, Num, out var port))
            {
                Port = port.ToString(Num);
                h = h[..colon];
            }

            Host = h;
            return h;
        }

        /// <summary>Downloads the caster's sourcetable and lists its mountpoints.</summary>
        [RelayCommand]
        private async Task LoadMountpointsAsync()
        {
            if (!TryBuildSettings(out var s))
            {
                return;
            }

            IsBusy = true;
            try
            {
                var list = await ntrip.GetSourcetableAsync(s, CancellationToken.None);
                var snap = gnss.Snapshot;
                var items = list
                    .Select(e => new MountpointItem(e, snap.HasPosition ? e.DistanceKm(snap.Latitude!.Value, snap.Longitude!.Value) : null))
                    .OrderBy(i => i.DistanceKm ?? double.MaxValue)
                    .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                Mountpoints.Clear();
                foreach (var i in items)
                {
                    Mountpoints.Add(i);
                }

                HasMountpoints = Mountpoints.Count > 0;
                if (!HasMountpoints)
                {
                    ErrorText = Strings.CasterReturnedNoMountpoints;
                }

                await ntrip.SaveSettingsAsync(s);
            }
            catch (NtripException ex)
            {
                ErrorText = ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Takes a mountpoint from the list and suggests GGA for network ones.</summary>
        /// <param name="item">The list row.</param>
        [RelayCommand]
        private void SelectMountpoint(MountpointItem? item)
        {
            if (item is null)
            {
                return;
            }

            Mountpoint = item.Name;
            if (item.Entry.NeedsGga)
            {
                SendGga = true;
            }

            Mountpoints.Clear();
            HasMountpoints = false;
        }

        /// <summary>Saves the settings and connects.</summary>
        [RelayCommand]
        private async Task ConnectAsync()
        {
            if (!TryBuildSettings(out var s))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(s.Mountpoint))
            {
                ErrorText = Strings.ChooseMountpoint;
                return;
            }

            await ntrip.SaveSettingsAsync(s);
            await ntrip.StartAsync();
            Update();
        }

        /// <summary>Disconnects from the caster.</summary>
        [RelayCommand]
        private void Disconnect()
        {
            ntrip.Stop();
            Update();
        }

        /// <summary>Shows the state, data rate, correction age, base station and baseline.</summary>
        private void Update()
        {
            IsRunning = ntrip.IsRunning;
            var st = ntrip.GetStats();
            var state = IsRunning ? st.State : st.State == NtripState.Failed ? NtripState.Failed : NtripState.Stopped;

            (StateText, StateColor) = state switch
            {
                NtripState.Connecting => (Strings.Connecting, Color.FromArgb("#F9A825")),
                NtripState.Connected => (Strings.ConnectedWaitingForData, Color.FromArgb("#F9A825")),
                NtripState.Receiving when st.SecondsSinceData > 5 => (string.Format(CultureInfo.CurrentCulture, Strings.NoDataForSeconds, st.SecondsSinceData), Color.FromArgb("#F9A825")),
                NtripState.Receiving => (Strings.ReceivingCorrections, Color.FromArgb("#2E7D32")),
                NtripState.Retrying => (Strings.Reconnecting, Color.FromArgb("#F9A825")),
                NtripState.Failed => (Strings.Error, Color.FromArgb("#C62828")),
                _ => (Strings.Disconnected, Colors.Gray),
            };

            if (state is NtripState.Failed or NtripState.Retrying && st.Error is string err)
            {
                ErrorText = err;
            }
            else if (state is NtripState.Receiving)
            {
                ErrorText = string.Empty;
            }

            if (!IsRunning && st.Bytes > 0)
            {
                var total = st.Bytes / 1024.0;
                StatsText = string.Format(CultureInfo.CurrentCulture, Strings.Received, (total < 1024 ? $"{total.ToString("0.0", Num)} KB" : $"{(total / 1024).ToString("0.00", Num)} MB"));
            }
            else if (IsRunning)
            {
                var kb = st.Bytes / 1024.0;
                StatsText = $"{(kb < 1024 ? $"{kb.ToString("0.0", Num)} KB" : $"{(kb / 1024).ToString("0.00", Num)} MB")}" +
                            $" · {(st.BytesPerSecond * 8 / 1000).ToString("0.0", Num)} kbit/s" +
                            (st.LastGgaSentAt is DateTimeOffset g ? string.Format(CultureInfo.CurrentCulture, Strings.GgaAgo, (DateTimeOffset.UtcNow - g).TotalSeconds) : string.Empty) +
                            (st.Reconnects > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.ReconnectsCount, st.Reconnects) : string.Empty) +
                            (st.CrcErrors > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.CrcErrorsCount, st.CrcErrors) : string.Empty);
            }
            else
            {
                StatsText = string.Empty;
            }

            MessagesText = st.Messages.Count == 0
                ? string.Empty
                : string.Join(
                    "  ",
                    st.Messages.Select(m =>
                    {
                        var d = Rtcm3.Describe(m.Type);
                        return d.Length > 0 ? $"{m.Type} {d} ({m.Count})" : $"{m.Type} ({m.Count})";
                    }));

            if (st.Station is RtcmStation station)
            {
                var (lat, lon, h) = station.Geodetic;
                StationText = string.Format(CultureInfo.CurrentCulture, Strings.BaseStation, station.StationId, lat.ToString("0.00000", Num), lon.ToString("0.00000", Num), h.ToString("0.0", Num)) +
                              (st.BaselineKm is double b ? string.Format(CultureInfo.CurrentCulture, Strings.BaselineKm, Environment.NewLine, (b < 10 ? b.ToString("0.00", Num) : b.ToString("0.0", Num))) : string.Empty);

                // Single-base RTK degrades past ~30-40 km.
                WarningText = st.BaselineKm > 35 ? Strings.LongBaseline : string.Empty;
            }
            else
            {
                StationText = string.Empty;
                WarningText = string.Empty;
            }

            if (IsRunning && gnss.State != ConnectionState.Connected)
            {
                WarningText = Strings.ReceiverNotConnectedCorrections;
            }
        }
    }
}
