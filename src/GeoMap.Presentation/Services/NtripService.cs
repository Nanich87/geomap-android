namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Ntrip;
    using Microsoft.Extensions.Logging;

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
        private readonly ISettings settings;
        private readonly ISecretStore secrets;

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
        /// <param name="gnss">The receiver connection, which gets the corrections.</param>
        /// <param name="logger">The log.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="secrets">Keeps the password encrypted.</param>
        public NtripService(GnssService gnss, ILogger<NtripService> logger, ISettings settings, ISecretStore secrets)
        {
            this.settings = settings;
            this.secrets = secrets;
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
            get => settings.Get(Prefix + "auto", false);
            set => settings.Set(Prefix + "auto", value);
        }

        /// <summary>Whether the client is running (connecting, connected or waiting to reconnect).</summary>
        public bool IsRunning => cts is not null;

        /// <summary>The mountpoint of the running (or last) connection; null before the first.</summary>
        public string? Mountpoint { get; private set; }

        /// <summary>Saves the settings; the password goes to secure storage.</summary>
        /// <param name="s">The settings.</param>
        public async Task SaveSettingsAsync(NtripSettings s)
        {
            Settings = s;
            var p = settings;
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
                    secrets.Remove(PasswordKey);
                }
                else
                {
                    await secrets.SetAsync(PasswordKey, s.Password);
                }
            }
            catch (Exception ex)
            {
                // Keystore unavailable (rare): the password works for this session only.
                logger.LogWarning(ex, "Could not store the NTRIP password");
            }
        }

        /// <summary>The stored password, for the settings form.</summary>
        /// <returns>The password, or empty.</returns>
        public async Task<string> GetPasswordAsync()
        {
            return (await WithPasswordAsync(Settings with { Password = string.Empty })).Password;
        }

        /// <summary>Downloads the caster's sourcetable (list of mountpoints).</summary>
        /// <param name="s">The settings with the caster.</param>
        /// <param name="ct">Cancels the download.</param>
        /// <returns>The mountpoints.</returns>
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

            Mountpoint = settings.Mountpoint;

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
        /// <returns>The statistics.</returns>
        public NtripStats GetStats()
        {
            var client = this.client;
            lock (sync)
            {
                double? baseline = null;
                if (station is RtcmStation st && gnss.Snapshot is { HasPosition: true } s)
                {
                    var (bx, by, bz) = (st.X, st.Y, st.Z);
                    var (rx, ry, rz) = Rtcm3.GeodeticToEcef(s.Latitude!.Value, s.Longitude!.Value, s.EllipsoidalHeight ?? 0);
                    baseline = Math.Sqrt(((bx - rx) * (bx - rx)) + ((by - ry) * (by - ry)) + ((bz - rz) * (bz - rz))) / 1000;
                }

                var bytes = client?.BytesReceived ?? 0;
                return new NtripStats(
                    client is null ? NtripState.Stopped : client.State,
                    client?.LastError,
                    bytes,
                    rate > 0 ? rate : 0,
                    client?.LastDataAt is DateTimeOffset t ? (DateTimeOffset.UtcNow - t).TotalSeconds : null,
                    messages.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToList(),
                    station,
                    baseline,
                    parser?.CrcErrors ?? 0,
                    client?.Reconnects ?? 0,
                    client?.LastGgaSentAt);
            }
        }

        /// <summary>Reads the settings from the preferences.</summary>
        /// <returns>The settings, without the password.</returns>
        private NtripSettings LoadSettings()
        {
            var p = settings;
            return new NtripSettings
            {
                Host = p.Get(Prefix + "host", string.Empty),
                Port = p.Get(Prefix + "port", 2101),
                Mountpoint = p.Get(Prefix + "mount", string.Empty),
                Username = p.Get(Prefix + "user", string.Empty),
                Version = (NtripVersion)p.Get(Prefix + "version", 0),
                SendGga = p.Get(Prefix + "gga", true),
                GgaInterval = TimeSpan.FromSeconds(Math.Clamp(p.Get(Prefix + "ggaInterval", 10), 1, 600)),
            };
        }

        /// <summary>The settings with the password from secure storage.</summary>
        /// <param name="s">The settings.</param>
        /// <returns>The settings with the password.</returns>
        private async Task<NtripSettings> WithPasswordAsync(NtripSettings s)
        {
            if (!string.IsNullOrEmpty(s.Password))
            {
                return s;
            }

            try
            {
                return s with { Password = await secrets.GetAsync(PasswordKey) ?? string.Empty };
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not read the NTRIP password");
                return s;
            }
        }

        /// <summary>Counts and parses received corrections and writes them to the receiver.</summary>
        /// <param name="parser">The RTCM parser for the statistics.</param>
        /// <param name="data">The bytes received.</param>
        /// <param name="ct">Cancels the write.</param>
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

            if (gnss.Receiver is Core.Gnss.GnssReceiver receiver)
            {
                await receiver.WriteAsync(data, ct);
            }
        }

        /// <summary>Connects with the receiver when auto-connect is on and stops when the receiver goes.</summary>
        private void OnReceiverStateChanged()
        {
            switch (gnss.State)
            {
                // The phone's own chip cannot take corrections.
                case ConnectionState.Connected when AutoConnect && !gnss.IsBuiltIn && !IsRunning && !string.IsNullOrWhiteSpace(Settings.Mountpoint):
                {
                    _ = StartAsync();
                    break;
                }

                case ConnectionState.Disconnected when IsRunning:
                {
                    Stop();
                    break;
                }
            }
        }
    }
}
