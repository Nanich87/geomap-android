using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Ntrip;

namespace GeoMap.App.ViewModels;

public sealed record MountpointItem(SourcetableEntry Entry, double? DistanceKm)
{
    public string Name => Entry.Mountpoint;

    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (DistanceKm is { } d)
                parts.Add(d < 10 ? $"{d.ToString("0.0", CultureInfo.InvariantCulture)} km" : $"{d:0} km");
            if (Entry.IsNetwork || Entry.NeedsGga)
                parts.Add("мрежа");
            if (Entry.Format.Length > 0)
                parts.Add(Entry.Format);
            if (Entry.NavSystem.Length > 0)
                parts.Add(Entry.NavSystem);
            if (Entry.Identifier.Length > 0)
                parts.Add(Entry.Identifier);
            return string.Join(" · ", parts);
        }
    }
}

public sealed partial class NtripViewModel : ObservableObject
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    private readonly NtripService _ntrip;
    private readonly GnssService _gnss;
    private IDispatcherTimer? _timer;

    public NtripViewModel(NtripService ntrip, GnssService gnss)
    {
        _ntrip = ntrip;
        _gnss = gnss;
        var s = ntrip.Settings;
        host = s.Host;
        port = s.Port.ToString(Num);
        mountpoint = s.Mountpoint;
        username = s.Username;
        versionIndex = (int)s.Version;
        sendGga = s.SendGga;
        ggaInterval = ((int)s.GgaInterval.TotalSeconds).ToString(Num);
        autoConnect = ntrip.AutoConnect;
        _ntrip.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Update);
        _gnss.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Update);
        Update();
    }

    public IReadOnlyList<string> Versions { get; } = ["NTRIP 1.0 (по-съвместим)", "NTRIP 2.0"];
    public ObservableCollection<MountpointItem> Mountpoints { get; } = [];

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

    partial void OnAutoConnectChanged(bool value) => _ntrip.AutoConnect = value;

    public async Task OnAppearingAsync()
    {
        if (Password.Length == 0)
            Password = await _ntrip.GetPasswordAsync();
        _timer ??= CreateTimer();
        _timer.Start();
        Update();
    }

    public void OnDisappearing() => _timer?.Stop();

    private IDispatcherTimer CreateTimer()
    {
        var t = Application.Current!.Dispatcher.CreateTimer();
        t.Interval = TimeSpan.FromSeconds(1);
        t.Tick += (_, _) => Update();
        return t;
    }

    private bool TryBuildSettings(out NtripSettings settings)
    {
        settings = _ntrip.Settings;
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
            h = h[(h.IndexOf("://", StringComparison.Ordinal) + 3)..];
        h = h.TrimEnd('/');
        var slash = h.IndexOf('/');
        if (slash >= 0)
            h = h[..slash];
        var colon = h.LastIndexOf(':');
        if (colon > 0 && int.TryParse(h[(colon + 1)..], NumberStyles.None, Num, out var port))
        {
            Port = port.ToString(Num);
            h = h[..colon];
        }
        Host = h;
        return h;
    }

    [RelayCommand]
    private async Task LoadMountpointsAsync()
    {
        if (!TryBuildSettings(out var s))
            return;
        IsBusy = true;
        try
        {
            var list = await _ntrip.GetSourcetableAsync(s, CancellationToken.None);
            var snap = _gnss.Snapshot;
            var items = list
                .Select(e => new MountpointItem(e, snap.HasPosition ? e.DistanceKm(snap.Latitude!.Value, snap.Longitude!.Value) : null))
                .OrderBy(i => i.DistanceKm ?? double.MaxValue)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Mountpoints.Clear();
            foreach (var i in items)
                Mountpoints.Add(i);
            HasMountpoints = Mountpoints.Count > 0;
            if (!HasMountpoints)
                ErrorText = "Кастерът не върна точки за достъп.";
            await _ntrip.SaveSettingsAsync(s);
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

    [RelayCommand]
    private void SelectMountpoint(MountpointItem? item)
    {
        if (item is null)
            return;
        Mountpoint = item.Name;
        if (item.Entry.NeedsGga)
            SendGga = true;
        Mountpoints.Clear();
        HasMountpoints = false;
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (!TryBuildSettings(out var s))
            return;
        if (string.IsNullOrWhiteSpace(s.Mountpoint))
        {
            ErrorText = "Изберете точка за достъп (mountpoint).";
            return;
        }
        await _ntrip.SaveSettingsAsync(s);
        await _ntrip.StartAsync();
        Update();
    }

    [RelayCommand]
    private void Disconnect()
    {
        _ntrip.Stop();
        Update();
    }

    private void Update()
    {
        IsRunning = _ntrip.IsRunning;
        var st = _ntrip.GetStats();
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
            ErrorText = err;
        else if (state is NtripState.Receiving)
            ErrorText = "";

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

        if (IsRunning && _gnss.State != ConnectionState.Connected)
            WarningText = "Приемникът не е свързан: корекциите не стигат до него.";
    }
}
