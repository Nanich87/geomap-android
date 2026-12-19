using GeoMap.Core.Ntrip;
using Microsoft.Extensions.Logging;

namespace GeoMap.App.Services;

public sealed record NtripStats(
    NtripState State,
    string? Error,
    long Bytes,
    double BytesPerSecond,
    double? SecondsSinceData,
    IReadOnlyList<(int Type, int Count)> Messages,
    RtcmStation? Station,
    double? BaselineKm,
    long CrcErrors,
    int Reconnects,
    DateTimeOffset? LastGgaSentAt);

/// <summary>
/// Runs the NTRIP client and forwards the corrections to the connected receiver. Starts by itself when the
/// receiver connects (if auto-connect is on) and stops when it disconnects: corrections without a receiver
/// would only use mobile data. Events are raised on background threads.
/// </summary>
public sealed class NtripService
{
    private const string Prefix = "ntrip.";
    private const string PasswordKey = "ntrip.password";

    private readonly GnssService _gnss;
    private readonly ILogger<NtripService> _logger;
    private readonly object _lock = new();
    private readonly Dictionary<int, int> _messages = [];

    private NtripClient? _client;
    private Rtcm3Parser? _parser;
    private CancellationTokenSource? _cts;
    private RtcmStation? _station;
    private long _rateBytes;
    private DateTimeOffset _rateStart;
    private double _rate;

    public NtripService(GnssService gnss, ILogger<NtripService> logger)
    {
        _gnss = gnss;
        _logger = logger;
        Settings = LoadSettings();
        _gnss.StateChanged += (_, _) => OnReceiverStateChanged();
    }

    public NtripSettings Settings { get; private set; }

    public bool AutoConnect
    {
        get => Preferences.Default.Get(Prefix + "auto", false);
        set => Preferences.Default.Set(Prefix + "auto", value);
    }

    public bool IsRunning => _cts is not null;

    public event EventHandler? Changed;

    public async Task SaveSettingsAsync(NtripSettings s)
    {
        Settings = s;
        var p = Preferences.Default;
        p.Set(Prefix + "host", s.Host);
        p.Set(Prefix + "port", s.Port);
        p.Set(Prefix + "mount", s.Mountpoint);
        p.Set(Prefix + "user", s.Username);
        p.Set(Prefix + "version", (int)s.Version);
        p.Set(Prefix + "gga", s.SendGga);
        p.Set(Prefix + "ggaInterval", (int)s.GgaInterval.TotalSeconds);
        try
        {
            if (string.IsNullOrEmpty(s.Password))
                SecureStorage.Default.Remove(PasswordKey);
            else
                await SecureStorage.Default.SetAsync(PasswordKey, s.Password);
        }
        catch (Exception ex)
        {
            // Keystore unavailable (rare): the password works for this session only.
            _logger.LogWarning(ex, "Could not store the NTRIP password");
        }
    }

    private static NtripSettings LoadSettings()
    {
        var p = Preferences.Default;
        return new NtripSettings
        {
            Host = p.Get(Prefix + "host", ""),
            Port = p.Get(Prefix + "port", 2101),
            Mountpoint = p.Get(Prefix + "mount", ""),
            Username = p.Get(Prefix + "user", ""),
            Version = (NtripVersion)p.Get(Prefix + "version", 0),
            SendGga = p.Get(Prefix + "gga", true),
            GgaInterval = TimeSpan.FromSeconds(Math.Clamp(p.Get(Prefix + "ggaInterval", 10), 1, 600)),
        };
    }

    private async Task<NtripSettings> WithPasswordAsync(NtripSettings s)
    {
        if (!string.IsNullOrEmpty(s.Password))
            return s;
        try
        {
            return s with { Password = await SecureStorage.Default.GetAsync(PasswordKey) ?? "" };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the NTRIP password");
            return s;
        }
    }

    /// <summary>The stored password, for the settings form.</summary>
    public async Task<string> GetPasswordAsync() => (await WithPasswordAsync(Settings with { Password = "" })).Password;

    public Task<IReadOnlyList<SourcetableEntry>> GetSourcetableAsync(NtripSettings s, CancellationToken ct) =>
        new NtripClient().GetSourcetableAsync(s, ct);

    public async Task StartAsync()
    {
        Stop();
        var settings = await WithPasswordAsync(Settings);

        var client = new NtripClient();
        var parser = new Rtcm3Parser();
        parser.FrameReceived += f =>
        {
            lock (_lock)
                _messages[f.MessageType] = _messages.GetValueOrDefault(f.MessageType) + 1;
        };
        parser.StationReceived += s =>
        {
            lock (_lock)
                _station = s;
        };
        client.StateChanged += () => Changed?.Invoke(this, EventArgs.Empty);

        lock (_lock)
        {
            _messages.Clear();
            _station = null;
            _rate = 0;
            _rateBytes = 0;
            _rateStart = DateTimeOffset.UtcNow;
        }

        var cts = new CancellationTokenSource();
        _client = client;
        _parser = parser;
        _cts = cts;
        Changed?.Invoke(this, EventArgs.Empty);

        _ = Task.Run(async () =>
        {
            try
            {
                await client.RunAsync(settings, (data, ct) => ForwardAsync(parser, data, ct), () => _gnss.Receiver?.LastGgaSentence, cts.Token);
            }
            catch (NtripException ex)
            {
                _logger.LogInformation("NTRIP stopped: {Message}", ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "NTRIP client failed");
            }
            finally
            {
                if (ReferenceEquals(_cts, cts))
                {
                    // Keep the client for its final state and error; only the token is done.
                    _cts = null;
                }
                cts.Dispose();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    public void Stop()
    {
        var cts = _cts;
        _cts = null;
        try { cts?.Cancel(); }
        catch (ObjectDisposedException) { }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async ValueTask ForwardAsync(Rtcm3Parser parser, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        parser.Push(data.Span);
        lock (_lock)
        {
            _rateBytes += data.Length;
            var elapsed = (DateTimeOffset.UtcNow - _rateStart).TotalSeconds;
            if (elapsed >= 5)
            {
                _rate = _rateBytes / elapsed;
                _rateBytes = 0;
                _rateStart = DateTimeOffset.UtcNow;
            }
        }
        if (_gnss.Receiver is { } receiver)
            await receiver.WriteAsync(data, ct);
    }

    public NtripStats GetStats()
    {
        var client = _client;
        lock (_lock)
        {
            double? baseline = null;
            if (_station is { } st && _gnss.Snapshot is { HasPosition: true } s)
            {
                var (bx, by, bz) = (st.X, st.Y, st.Z);
                var (rx, ry, rz) = Rtcm3.GeodeticToEcef(s.Latitude!.Value, s.Longitude!.Value, s.EllipsoidalHeight ?? 0);
                baseline = Math.Sqrt((bx - rx) * (bx - rx) + (by - ry) * (by - ry) + (bz - rz) * (bz - rz)) / 1000;
            }
            var bytes = client?.BytesReceived ?? 0;
            return new NtripStats(
                client is null ? NtripState.Stopped : client.State,
                client?.LastError,
                bytes,
                _rate > 0 ? _rate : 0,
                client?.LastDataAt is { } t ? (DateTimeOffset.UtcNow - t).TotalSeconds : null,
                _messages.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToList(),
                _station,
                baseline,
                _parser?.CrcErrors ?? 0,
                client?.Reconnects ?? 0,
                client?.LastGgaSentAt);
        }
    }

    private void OnReceiverStateChanged()
    {
        switch (_gnss.State)
        {
            case ConnectionState.Connected when AutoConnect && !IsRunning && !string.IsNullOrWhiteSpace(Settings.Mountpoint):
                _ = StartAsync();
                break;
            case ConnectionState.Disconnected when IsRunning:
                Stop();
                break;
        }
    }
}
