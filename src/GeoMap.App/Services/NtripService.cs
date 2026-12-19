using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoMap.Core.Ntrip;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;

namespace GeoMap.App.Services
{
    /// <summary>
    /// What the NTRIP page shows: state, error, data rate, correction age, base station and baseline.
    /// </summary>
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

        private readonly GnssService gnss;
        private readonly ILogger<NtripService> logger;
        private readonly object sync = new();
        private readonly Dictionary<int, int> messages = [];

        private NtripClient? client;
        private Rtcm3Parser? parser;
        private CancellationTokenSource? cts;
        private RtcmStation? station;
        private long rateBytes;
        private DateTimeOffset rateStart;
        private double rate;

        /// <summary>
        /// Creates the service with the saved settings; it connects by itself when auto-connect is on.
        /// </summary>
        public NtripService(GnssService gnss, ILogger<NtripService> logger)
        {
            this.gnss = gnss;
            this.logger = logger;
            Settings = LoadSettings();
            this.gnss.StateChanged += (_, _) => OnReceiverStateChanged();
        }

        /// <summary>Raised when the state, settings or statistics change.</summary>
        public event EventHandler? Changed;

        /// <summary>The saved caster settings, without the password (that is in secure storage).</summary>
        public NtripSettings Settings { get; private set; }

        /// <summary>Whether to connect to the caster whenever the receiver connects.</summary>
        public bool AutoConnect
        {
            get => Preferences.Default.Get(Prefix + "auto", false);
            set => Preferences.Default.Set(Prefix + "auto", value);
        }

        /// <summary>Whether the client is running (connecting, connected or waiting to reconnect).</summary>
        public bool IsRunning => cts is not null;

        /// <summary>Saves the settings; the password goes to secure storage.</summary>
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
                {
                    SecureStorage.Default.Remove(PasswordKey);
                }
                else
                {
                    await SecureStorage.Default.SetAsync(PasswordKey, s.Password);
                }
            }
            catch (Exception ex)
            {
                // Keystore unavailable (rare): the password works for this session only.
                logger.LogWarning(ex, "Could not store the NTRIP password");
            }
        }

        /// <summary>The stored password, for the settings form.</summary>
        public async Task<string> GetPasswordAsync()
        {
            return (await WithPasswordAsync(Settings with { Password = "" })).Password;
        }

        /// <summary>Downloads the caster's sourcetable (list of mountpoints).</summary>
        public Task<IReadOnlyList<SourcetableEntry>> GetSourcetableAsync(NtripSettings s, CancellationToken ct)
        {
            return new NtripClient().GetSourcetableAsync(s, ct);
        }

        /// <summary>
        /// Starts receiving corrections and forwarding them to the receiver; it reconnects by itself.
        /// </summary>
        public async Task StartAsync()
        {
            Stop();
            var settings = await WithPasswordAsync(Settings);

            var client = new NtripClient();
            var parser = new Rtcm3Parser();
            parser.FrameReceived += f =>
            {
                lock (sync)
                {
                    messages[f.MessageType] = messages.GetValueOrDefault(f.MessageType) + 1;
                }
            };
            parser.StationReceived += s =>
            {
                lock (sync)
                {
                    station = s;
                }
            };
            client.StateChanged += () => Changed?.Invoke(this, EventArgs.Empty);

            lock (sync)
            {
                messages.Clear();
                station = null;
                rate = 0;
                rateBytes = 0;
                rateStart = DateTimeOffset.UtcNow;
            }

            var cts = new CancellationTokenSource();
            this.client = client;
            this.parser = parser;
            this.cts = cts;
            Changed?.Invoke(this, EventArgs.Empty);

            _ = Task.Run(async () =>
            {
                try
                {
                    await client.RunAsync(settings, (data, ct) => ForwardAsync(parser, data, ct), () => gnss.Receiver?.LastGgaSentence, cts.Token);
                }
                catch (NtripException ex)
                {
                    logger.LogInformation("NTRIP stopped: {Message}", ex.Message);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "NTRIP client failed");
                }
                finally
                {
                    if (ReferenceEquals(this.cts, cts))
                    {
                        // Keep the client for its final state and error; only the token is done.
                        this.cts = null;
                    }

                    cts.Dispose();
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            });
        }

        /// <summary>Stops receiving corrections.</summary>
        public void Stop()
        {
            var cts = this.cts;
            this.cts = null;
            try
            {
                cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The client finished and disposed the source meanwhile.
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The current statistics, with the baseline from the base station to the receiver.</summary>
        public NtripStats GetStats()
        {
            var client = this.client;
            lock (sync)
            {
                double? baseline = null;
                if (station is { } st && gnss.Snapshot is { HasPosition: true } s)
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
                    rate > 0 ? rate : 0,
                    client?.LastDataAt is { } t ? (DateTimeOffset.UtcNow - t).TotalSeconds : null,
                    messages.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToList(),
                    station,
                    baseline,
                    parser?.CrcErrors ?? 0,
                    client?.Reconnects ?? 0,
                    client?.LastGgaSentAt);
            }
        }

        /// <summary>Reads the settings from the preferences.</summary>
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

        /// <summary>The settings with the password from secure storage.</summary>
        private async Task<NtripSettings> WithPasswordAsync(NtripSettings s)
        {
            if (!string.IsNullOrEmpty(s.Password))
            {
                return s;
            }

            try
            {
                return s with { Password = await SecureStorage.Default.GetAsync(PasswordKey) ?? "" };
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not read the NTRIP password");
                return s;
            }
        }

        /// <summary>Counts and parses received corrections and writes them to the receiver.</summary>
        private async ValueTask ForwardAsync(Rtcm3Parser parser, ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            parser.Push(data.Span);
            lock (sync)
            {
                rateBytes += data.Length;
                var elapsed = (DateTimeOffset.UtcNow - rateStart).TotalSeconds;
                if (elapsed >= 5)
                {
                    rate = rateBytes / elapsed;
                    rateBytes = 0;
                    rateStart = DateTimeOffset.UtcNow;
                }
            }

            if (gnss.Receiver is { } receiver)
            {
                await receiver.WriteAsync(data, ct);
            }
        }

        /// <summary>Connects with the receiver when auto-connect is on and stops when the receiver goes.</summary>
        private void OnReceiverStateChanged()
        {
            switch (gnss.State)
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
}
