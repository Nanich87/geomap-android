using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Ntrip;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;

namespace GeoMap.App.ViewModels
{
    /// <summary>One mountpoint in the list, with its distance from the receiver when known.</summary>
    public sealed record MountpointItem(SourcetableEntry Entry, double? DistanceKm)
    {
        /// <summary>The mountpoint name.</summary>
        public string Name => Entry.Mountpoint;

        /// <summary>Format, constellations, place and distance as the row's second line.</summary>
        public string Details
        {
            get
            {
                var parts = new List<string>();
                if (DistanceKm is { } d)
                {
                    parts.Add(d < 10 ? $"{d.ToString("0.0", CultureInfo.InvariantCulture)} km" : $"{d:0} km");
                }

                if (Entry.IsNetwork || Entry.NeedsGga)
                {
                    parts.Add("мрежа");
                }

                if (Entry.Format.Length > 0)
                {
                    parts.Add(Entry.Format);
                }

                if (Entry.NavSystem.Length > 0)
                {
                    parts.Add(Entry.NavSystem);
                }

                if (Entry.Identifier.Length > 0)
                {
                    parts.Add(Entry.Identifier);
                }

                return string.Join(" · ", parts);
            }
        }
    }

    /// <summary>The NTRIP page: caster settings, mountpoint list, connection and statistics.</summary>
    public sealed partial class NtripViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly NtripService ntrip;
        private readonly GnssService gnss;
        private IDispatcherTimer? timer;

        [ObservableProperty] private string host;
        [ObservableProperty] private string port;
        [ObservableProperty] private string mountpoint;
        [ObservableProperty] private string username;
        [ObservableProperty] private string password = "";
        [ObservableProperty] private int versionIndex;
        [ObservableProperty] private bool sendGga;
        [ObservableProperty] private string ggaInterval;
        [ObservableProperty] private bool autoConnect;

        [ObservableProperty] private bool isRunning;
        [ObservableProperty] private bool isBusy;
        [ObservableProperty] private string stateText = "";
        [ObservableProperty] private Color stateColor = Colors.Gray;
        [ObservableProperty] private string errorText = "";
        [ObservableProperty] private string statsText = "";
        [ObservableProperty] private string messagesText = "";
        [ObservableProperty] private string stationText = "";
        [ObservableProperty] private string warningText = "";
        [ObservableProperty] private bool hasMountpoints;

        /// <summary>Creates the view model with the saved settings.</summary>
        public NtripViewModel(NtripService ntrip, GnssService gnss)
        {
            this.ntrip = ntrip;
            this.gnss = gnss;
            var s = ntrip.Settings;
            host = s.Host;
            port = s.Port.ToString(Num);
            mountpoint = s.Mountpoint;
            username = s.Username;
            versionIndex = (int)s.Version;
            sendGga = s.SendGga;
            ggaInterval = ((int)s.GgaInterval.TotalSeconds).ToString(Num);
            autoConnect = ntrip.AutoConnect;
            this.ntrip.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Update);
            this.gnss.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Update);
            Update();
        }

        /// <summary>The protocol versions for the picker, in the order of <see cref="NtripVersion"/>.</summary>
        public IReadOnlyList<string> Versions { get; } = ["NTRIP 1.0 (по-съвместим)", "NTRIP 2.0"];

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
        partial void OnAutoConnectChanged(bool value)
        {
            ntrip.AutoConnect = value;
        }

        /// <summary>A timer that refreshes the statistics every second.</summary>
        private IDispatcherTimer CreateTimer()
        {
            var t = Application.Current!.Dispatcher.CreateTimer();
            t.Interval = TimeSpan.FromSeconds(1);
            t.Tick += (_, _) => Update();
            return t;
        }

        /// <summary>Checks the typed settings; false with <see cref="ErrorText"/> set when one is wrong.</summary>
        private bool TryBuildSettings(out NtripSettings settings)
        {
            settings = ntrip.Settings;
            ErrorText = "";
            if (string.IsNullOrWhiteSpace(Host))
            {
                ErrorText = "Въведете адрес на кастера.";
                return false;
            }

            if (!int.TryParse(Port.Trim(), NumberStyles.None, Num, out var p) || p is < 1 or > 65535)
            {
                ErrorText = "Невалиден порт.";
                return false;
            }

            if (!int.TryParse(GgaInterval.Trim(), NumberStyles.None, Num, out var gi) || gi is < 1 or > 600)
            {
                ErrorText = "Интервалът за GGA трябва да е от 1 до 600 s.";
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
                    ErrorText = "Кастерът не върна точки за достъп.";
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
                ErrorText = "Изберете точка за достъп (mountpoint).";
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
                NtripState.Connecting => ("Свързване…", Color.FromArgb("#F9A825")),
                NtripState.Connected => ("Свързан, чака данни", Color.FromArgb("#F9A825")),
                NtripState.Receiving when st.SecondsSinceData > 5 => ($"Няма данни от {st.SecondsSinceData:0} s", Color.FromArgb("#F9A825")),
                NtripState.Receiving => ("Получава корекции", Color.FromArgb("#2E7D32")),
                NtripState.Retrying => ("Повторно свързване…", Color.FromArgb("#F9A825")),
                NtripState.Failed => ("Грешка", Color.FromArgb("#C62828")),
                _ => ("Изключен", Colors.Gray),
            };

            if (state is NtripState.Failed or NtripState.Retrying && st.Error is { } err)
            {
                ErrorText = err;
            }
            else if (state is NtripState.Receiving)
            {
                ErrorText = "";
            }

            if (!IsRunning && st.Bytes > 0)
            {
                var total = st.Bytes / 1024.0;
                StatsText = $"Получени {(total < 1024 ? $"{total.ToString("0.0", Num)} KB" : $"{(total / 1024).ToString("0.00", Num)} MB")}";
            }
            else if (IsRunning)
            {
                var kb = st.Bytes / 1024.0;
                StatsText = $"{(kb < 1024 ? $"{kb.ToString("0.0", Num)} KB" : $"{(kb / 1024).ToString("0.00", Num)} MB")}" +
                            $" · {(st.BytesPerSecond * 8 / 1000).ToString("0.0", Num)} kbit/s" +
                            (st.LastGgaSentAt is { } g ? $" · GGA преди {(DateTimeOffset.UtcNow - g).TotalSeconds:0} s" : "") +
                            (st.Reconnects > 0 ? $" · повторни: {st.Reconnects}" : "") +
                            (st.CrcErrors > 0 ? $" · CRC грешки: {st.CrcErrors}" : "");
            }
            else
            {
                StatsText = "";
            }

            MessagesText = st.Messages.Count == 0
                ? ""
                : string.Join("  ", st.Messages.Select(m =>
                {
                    var d = Rtcm3.Describe(m.Type);
                    return d.Length > 0 ? $"{m.Type} {d} ({m.Count})" : $"{m.Type} ({m.Count})";
                }));

            if (st.Station is { } station)
            {
                var (lat, lon, h) = station.Geodetic;
                StationText = $"База {station.StationId}: {lat.ToString("0.00000", Num)}, {lon.ToString("0.00000", Num)}, h {h.ToString("0.0", Num)} m" +
                              (st.BaselineKm is { } b ? $"\nБазова линия {(b < 10 ? b.ToString("0.00", Num) : b.ToString("0.0", Num))} km" : "");
                // Single-base RTK degrades past ~30-40 km.
                WarningText = st.BaselineKm > 35 ? "Базовата линия е дълга: очаквайте по-бавно и по-неточно фиксирано решение." : "";
            }
            else
            {
                StationText = "";
                WarningText = "";
            }

            if (IsRunning && gnss.State != ConnectionState.Connected)
            {
                WarningText = "Приемникът не е свързан: корекциите не стигат до него.";
            }
        }
    }
}
