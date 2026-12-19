using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GeoMap.Core.Ntrip
{
    /// <summary>The NTRIP protocol version to talk to the caster.</summary>
    public enum NtripVersion
    {
        /// <summary>NTRIP 1.0: "ICY 200 OK", raw stream. The most compatible choice.</summary>
        V1,
        /// <summary>NTRIP 2.0: HTTP/1.1, chunked transfer.</summary>
        V2,
    }

    /// <summary>Where the client is in its connection cycle.</summary>
    public enum NtripState
    {
        Stopped,
        Connecting,
        /// <summary>Connected, waiting for the first data (some casters wait for GGA).</summary>
        Connected,
        Receiving,
        /// <summary>Waiting before reconnecting.</summary>
        Retrying,
        /// <summary>Stopped on an error retrying would not fix.</summary>
        Failed,
    }

    /// <summary>Where and how to connect: caster, mountpoint, credentials and GGA reporting.</summary>
    public sealed record NtripSettings
    {
        /// <summary>The caster's host name or IP address.</summary>
        public string Host { get; init; } = "";

        /// <summary>The caster's TCP port, usually 2101.</summary>
        public int Port { get; init; } = 2101;

        /// <summary>The mountpoint (stream) to receive corrections from.</summary>
        public string Mountpoint { get; init; } = "";

        /// <summary>The user name; empty for open casters.</summary>
        public string Username { get; init; } = "";

        /// <summary>The password, sent with HTTP Basic authentication.</summary>
        public string Password { get; init; } = "";

        /// <summary>The protocol version; 1.0 works with nearly every caster.</summary>
        public NtripVersion Version { get; init; } = NtripVersion.V1;

        /// <summary>Send the receiver's GGA to the caster. Required by network (VRS/nearest) mountpoints.</summary>
        public bool SendGga { get; init; } = true;

        /// <summary>How often the receiver's GGA is sent to the caster.</summary>
        public TimeSpan GgaInterval { get; init; } = TimeSpan.FromSeconds(10);

        /// <summary>The User-Agent sent to the caster; NTRIP 1.0 casters want it to start with "NTRIP".</summary>
        public string UserAgent { get; init; } = "NTRIP GeoMap/0.1";
    }

    /// <summary>One STR line of a caster's sourcetable: a mountpoint and what it sends.</summary>
    public sealed record SourcetableEntry
    {
        /// <summary>The mountpoint name to connect to.</summary>
        public required string Mountpoint { get; init; }

        /// <summary>The source's description, often the place.</summary>
        public string Identifier { get; init; } = "";

        /// <summary>The data format, e.g. "RTCM 3.2".</summary>
        public string Format { get; init; } = "";

        /// <summary>The messages and their rates, e.g. "1005(10),1077(1)".</summary>
        public string FormatDetails { get; init; } = "";

        /// <summary>The constellations, e.g. "GPS+GLO+GAL+BDS".</summary>
        public string NavSystem { get; init; } = "";

        /// <summary>The network the station belongs to.</summary>
        public string Network { get; init; } = "";

        /// <summary>The three-letter country code.</summary>
        public string Country { get; init; } = "";

        /// <summary>The station's approximate latitude, degrees.</summary>
        public double? Latitude { get; init; }

        /// <summary>The station's approximate longitude, degrees.</summary>
        public double? Longitude { get; init; }

        /// <summary>The caster wants the rover's GGA (network solution).</summary>
        public bool NeedsGga { get; init; }

        /// <summary>
        /// Whether the caster wants the rover's GGA (a network solution such as VRS or the nearest station).
        /// </summary>
        public bool IsNetwork { get; init; }

        /// <summary>Authentication: N none, B basic, D digest.</summary>
        public string Authentication { get; init; } = "";

        /// <summary>The stream's bit rate, bits per second, when given.</summary>
        public int? Bitrate { get; init; }

        /// <summary>Great-circle distance to a point, kilometres; null without a position.</summary>
        public double? DistanceKm(double lat, double lon)
        {
            if (Latitude is not { } la || Longitude is not { } lo || (la == 0 && lo == 0))
            {
                return null;
            }

            const double r = 6371.0;
            double Rad(double d)
            {
                return d * Math.PI / 180;
            }

            var dLat = Rad(la - lat);
            var dLon = Rad(lo - lon);
            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat)) * Math.Cos(Rad(la)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        }
    }

    /// <summary>An error the user has to fix (wrong password, unknown mountpoint): retrying will not help.</summary>
    public sealed class NtripException(string message, bool fatal) : Exception(message)
    {
        /// <summary>Whether retrying cannot help.</summary>
        public bool IsFatal { get; } = fatal;
    }

    /// <summary>
    /// NTRIP client (rev 1 and rev 2) over plain TCP. Not thread-safe: one <see cref="RunAsync"/> at a time.
    /// </summary>
    public sealed class NtripClient
    {
        private readonly Func<string, int, CancellationToken, Task<Stream>> connect;

        /// <summary>
        /// Creates a client; <paramref name="connect"/> opens the TCP stream (a fake caster in tests).
        /// </summary>
        public NtripClient(Func<string, int, CancellationToken, Task<Stream>>? connect = null)
        {
            this.connect = connect ?? ConnectTcpAsync;
        }

        /// <summary>Raised when <see cref="State"/> changes, on the connection's thread.</summary>
        public event Action? StateChanged;

        /// <summary>The body of a caster response: the plain stream or chunked transfer encoding (NTRIP 2.0).</summary>
        internal interface IBodyReader
        {
            /// <summary>Reads body bytes into <paramref name="buffer"/>; 0 at the end of the stream.</summary>
            public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
        }

        /// <summary>The current state.</summary>
        public NtripState State { get; private set; } = NtripState.Stopped;

        /// <summary>The last error, in Bulgarian for the user; null after a good connection.</summary>
        public string? LastError { get; private set; }

        /// <summary>Correction bytes received since <see cref="RunAsync"/> started.</summary>
        public long BytesReceived { get; private set; }

        /// <summary>When correction data last arrived.</summary>
        public DateTimeOffset? LastDataAt { get; private set; }

        /// <summary>When the receiver's GGA was last sent to the caster.</summary>
        public DateTimeOffset? LastGgaSentAt { get; private set; }

        /// <summary>How many times the connection was opened again after a failure.</summary>
        public int Reconnects { get; private set; }

        /// <summary>Reads the STR lines of a sourcetable; other lines are skipped.</summary>
        public static IReadOnlyList<SourcetableEntry> ParseSourcetable(string text)
        {
            var list = new List<SourcetableEntry>();
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (!line.StartsWith("STR;", StringComparison.Ordinal))
                {
                    continue;
                }

                var f = line.Split(';');
                string F(int i)
                {
                    return i < f.Length ? f[i].Trim() : "";
                }

                double? D(int i)
                {
                    return double.TryParse(F(i), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
                }

                if (F(1).Length == 0)
                {
                    continue;
                }

                list.Add(new SourcetableEntry
                {
                    Mountpoint = F(1),
                    Identifier = F(2),
                    Format = F(3),
                    FormatDetails = F(4),
                    NavSystem = F(6),
                    Network = F(7),
                    Country = F(8),
                    Latitude = D(9),
                    Longitude = D(10),
                    NeedsGga = F(11) == "1",
                    IsNetwork = F(12) == "1",
                    Authentication = F(15),
                    Bitrate = int.TryParse(F(17), out var b) ? b : null,
                });
            }

            return list;
        }

        /// <summary>
        /// Connects and streams until cancelled. Reconnects after network errors with a growing pause (2–30 s);
        /// returns on cancellation, throws <see cref="NtripException"/> on an error retrying would not fix.
        /// </summary>
        /// <param name="onData">Correction bytes, in order. Exceptions from it end the session (and it is retried).</param>
        /// <param name="getGga">Latest GGA sentence (with or without CRLF), or null if none yet.</param>
        public async Task RunAsync(
            NtripSettings settings,
            Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> onData,
            Func<string?> getGga,
            CancellationToken ct)
        {
            Validate(settings);
            BytesReceived = 0;
            Reconnects = 0;
            LastError = null;
            var delay = TimeSpan.FromSeconds(2);

            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var receivedAny = false;
                    try
                    {
                        SetState(NtripState.Connecting);
                        receivedAny = await SessionAsync(settings, onData, getGga, ct).ConfigureAwait(false);
                        LastError = "Кастерът затвори връзката.";
                    }
                    catch (NtripException ex) when (ex.IsFatal)
                    {
                        LastError = ex.Message;
                        SetState(NtripState.Failed);
                        throw;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        LastError = ex is NtripException ? ex.Message : Describe(ex);
                    }

                    if (receivedAny)
                    {
                        delay = TimeSpan.FromSeconds(2);
                    }

                    SetState(NtripState.Retrying);
                    Reconnects++;
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                    delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetState(NtripState.Stopped);
            }
        }

        /// <summary>Downloads and parses the caster's sourcetable (mountpoint list). Works without credentials on most casters.</summary>
        public async Task<IReadOnlyList<SourcetableEntry>> GetSourcetableAsync(NtripSettings settings, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(settings.Host))
            {
                throw new NtripException("Въведете адрес на кастера.", fatal: true);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await using var stream = await connect(settings.Host, settings.Port, timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(BuildRequest(settings, "", null)), timeout.Token).ConfigureAwait(false);

                var reader = new BufferedReader(stream);
                var response = await ReadResponseHeaderAsync(reader, timeout.Token).ConfigureAwait(false);
                if (response.Status == 401)
                {
                    throw new NtripException("Кастерът иска потребител и парола и за списъка.", fatal: true);
                }

                if (!response.IsSourcetable && response.Status != 200)
                {
                    throw new NtripException($"Кастерът отговори: {response.StatusLine}", fatal: true);
                }

                var body = response.Chunked ? new ChunkedReader(reader) : (IBodyReader)reader;
                using var ms = new MemoryStream();
                var buffer = new byte[8192];
                while (true)
                {
                    var n = await body.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (n == 0)
                    {
                        break;
                    }

                    ms.Write(buffer, 0, n);
                    if (ms.Length > 4 * 1024 * 1024)
                    {
                        break;
                    }
                    // Many casters keep the socket open after the table.
                    if (EndsWithEndSourcetable(ms))
                    {
                        break;
                    }
                }

                return ParseSourcetable(Encoding.UTF8.GetString(ms.ToArray()));
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new NtripException("Кастерът не отговори навреме.", fatal: true);
            }
            catch (Exception ex) when (ex is not NtripException and not OperationCanceledException)
            {
                throw new NtripException(Describe(ex), fatal: true);
            }
        }

        /// <summary>
        /// The HTTP request for a mountpoint (or the sourcetable for an empty one), with the GGA header in NTRIP 2.0.
        /// </summary>
        internal static string BuildRequest(NtripSettings s, string mountpoint, string? gga)
        {
            var sb = new StringBuilder();
            var path = "/" + Uri.EscapeDataString(mountpoint.Trim().TrimStart('/'));
            if (s.Version == NtripVersion.V2)
            {
                sb.Append("GET ").Append(path).Append(" HTTP/1.1\r\n");
                sb.Append("Host: ").Append(s.Host).Append(':').Append(s.Port.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                sb.Append("Ntrip-Version: Ntrip/2.0\r\n");
            }
            else
            {
                sb.Append("GET ").Append(path).Append(" HTTP/1.0\r\n");
            }

            sb.Append("User-Agent: ").Append(s.UserAgent).Append("\r\n");
            if (!string.IsNullOrEmpty(s.Username) || !string.IsNullOrEmpty(s.Password))
            {
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Username}:{s.Password}"));
                sb.Append("Authorization: Basic ").Append(token).Append("\r\n");
            }

            if (gga is not null)
            {
                sb.Append("Ntrip-GGA: ").Append(gga.TrimEnd()).Append("\r\n");
            }

            sb.Append("Accept: */*\r\n");
            sb.Append("Connection: close\r\n\r\n");
            return sb.ToString();
        }

        /// <summary>Reads the status line and headers of a caster response.</summary>
        internal static async Task<ResponseHeader> ReadResponseHeaderAsync(BufferedReader reader, CancellationToken ct)
        {
            var status = await reader.ReadLineAsync(ct).ConfigureAwait(false)
                         ?? throw new NtripException("Кастерът затвори връзката без отговор.", fatal: false);

            // "ICY 200 OK" (rev 1): no headers follow, data starts right after the line (an empty line is tolerated).
            if (status.StartsWith("ICY ", StringComparison.Ordinal))
            {
                reader.SkipLeadingCrLf = true;
                return new ResponseHeader(status, ParseStatus(status), false, false);
            }

            var sourcetable = status.StartsWith("SOURCETABLE", StringComparison.Ordinal);
            var chunked = false;
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null || line.Length == 0)
                {
                    break;
                }

                var colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                var name = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();
                if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && value.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                {
                    chunked = true;
                }

                if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && value.StartsWith("gnss/sourcetable", StringComparison.OrdinalIgnoreCase))
                {
                    sourcetable = true;
                }
            }

            return new ResponseHeader(status, ParseStatus(status), sourcetable, chunked);
        }

        /// <summary>
        /// Waits up to <paramref name="timeout"/> for the receiver's first GGA; null when none comes.
        /// </summary>
        private static async Task<string?> WaitForGgaAsync(Func<string?> getGga, TimeSpan timeout, CancellationToken ct)
        {
            var until = DateTime.UtcNow + timeout;
            while (true)
            {
                if (getGga() is { } g)
                {
                    return g.TrimEnd();
                }

                if (DateTime.UtcNow >= until)
                {
                    return null;
                }

                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }

        /// <summary>Whether the sourcetable received so far ends with ENDSOURCETABLE.</summary>
        private static bool EndsWithEndSourcetable(MemoryStream ms)
        {
            var tail = Encoding.ASCII.GetString(ms.GetBuffer(), (int)Math.Max(0, ms.Length - 32), (int)Math.Min(32, ms.Length));
            return tail.Contains("ENDSOURCETABLE", StringComparison.Ordinal);
        }

        /// <summary>
        /// The status code of "ICY 200 OK", "HTTP/1.1 401 Unauthorized" and the like; 0 when unreadable.
        /// </summary>
        private static int ParseStatus(string line)
        {
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && int.TryParse(parts[1], out var code) ? code : 0;
        }

        /// <summary>
        /// Throws <see cref="NtripException"/> with a user message for anything but a stream of corrections.
        /// </summary>
        private static void CheckStatus(ResponseHeader r, string mountpoint)
        {
            if (r.IsSourcetable)
            {
                throw new NtripException($"Кастерът няма точка за достъп „{mountpoint}“ (върна списъка).", fatal: true);
            }

            switch (r.Status)
            {
                case 200:
                    return;
                case 401:
                    throw new NtripException("Грешен потребител или парола.", fatal: true);
                case 403:
                    throw new NtripException("Достъпът е отказан (403). Проверете абонамента.", fatal: true);
                case 404:
                    throw new NtripException($"Няма точка за достъп „{mountpoint}“.", fatal: true);
                case 409:
                    throw new NtripException("Потребителят вече е свързан от друго устройство (409).", fatal: false);
                default:
                    throw new NtripException($"Кастерът отговори: {r.StatusLine}", fatal: r.Status is >= 400 and < 500);
            }
        }

        /// <summary>Throws <see cref="NtripException"/> for missing caster, port or mountpoint.</summary>
        private static void Validate(NtripSettings s)
        {
            if (string.IsNullOrWhiteSpace(s.Host))
            {
                throw new NtripException("Въведете адрес на кастера.", fatal: true);
            }

            if (s.Port is <= 0 or > 65535)
            {
                throw new NtripException("Невалиден порт.", fatal: true);
            }

            if (string.IsNullOrWhiteSpace(s.Mountpoint))
            {
                throw new NtripException("Изберете точка за достъп (mountpoint).", fatal: true);
            }
        }

        /// <summary>A user message in Bulgarian for a network error.</summary>
        private static string Describe(Exception ex)
        {
            return ex switch
            {
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } => "Адресът на кастера не е намерен.",
                SocketException { SocketErrorCode: SocketError.ConnectionRefused } => "Кастерът отказа връзката (проверете порта).",
                SocketException { SocketErrorCode: SocketError.TimedOut } => "Кастерът не отговаря.",
                SocketException { SocketErrorCode: SocketError.NetworkUnreachable or SocketError.HostUnreachable } => "Няма интернет.",
                IOException or SocketException => "Връзката с кастера прекъсна.",
                _ => ex.Message,
            };
        }

        /// <summary>Opens a TCP connection with a connect timeout.</summary>
        private static async Task<Stream> ConnectTcpAsync(string host, int port, CancellationToken ct)
        {
            var client = new TcpClient { NoDelay = true };
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new SocketException((int)SocketError.TimedOut);
                }

                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                return new OwningStream(client);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        /// <summary>One connection. Returns whether any correction data arrived.</summary>
        private async Task<bool> SessionAsync(
            NtripSettings s,
            Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> onData,
            Func<string?> getGga,
            CancellationToken ct)
        {
            // Network mountpoints often say nothing until they have a position: wait briefly for one.
            var gga = s.SendGga ? await WaitForGgaAsync(getGga, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false) : null;

            await using var stream = await connect(s.Host, s.Port, ct).ConfigureAwait(false);
            var request = BuildRequest(s, s.Mountpoint, s.Version == NtripVersion.V2 ? gga : null);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request), ct).ConfigureAwait(false);

            var reader = new BufferedReader(stream);
            var response = await ReadResponseHeaderAsync(reader, ct).ConfigureAwait(false);
            CheckStatus(response, s.Mountpoint);
            SetState(NtripState.Connected);

            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task? ggaTask = null;
            if (s.SendGga)
            {
                // Rev 1 gets its first GGA right after the reply; rev 2 had it in the Ntrip-GGA header.
                ggaTask = GgaLoopAsync(stream, getGga, s.GgaInterval, sendNow: s.Version == NtripVersion.V1 || gga is null, sessionCts.Token);
            }

            var receivedAny = false;
            try
            {
                var body = response.Chunked ? new ChunkedReader(reader) : (IBodyReader)reader;
                var buffer = new byte[4096];
                // A caster that goes quiet for 30 s is gone even if TCP has not noticed.
                using var idle = new IdleTimer(TimeSpan.FromSeconds(30), sessionCts);
                while (true)
                {
                    var n = await body.ReadAsync(buffer, sessionCts.Token).ConfigureAwait(false);
                    if (n == 0)
                    {
                        return receivedAny;
                    }

                    idle.Reset();
                    BytesReceived += n;
                    LastDataAt = DateTimeOffset.UtcNow;
                    if (!receivedAny)
                    {
                        receivedAny = true;
                        SetState(NtripState.Receiving);
                    }

                    await onData(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new NtripException("Няма данни от кастера 30 s.", fatal: false);
            }
            finally
            {
                sessionCts.Cancel();
                if (ggaTask is not null)
                {
                    try
                    {
                        await ggaTask.ConfigureAwait(false);
                    }
                    catch (Exception) { /* the session is over anyway */ }
                }
            }
        }

        /// <summary>Sends the latest GGA to the caster every <paramref name="interval"/> while connected.</summary>
        private async Task GgaLoopAsync(Stream stream, Func<string?> getGga, TimeSpan interval, bool sendNow, CancellationToken ct)
        {
            if (!sendNow)
            {
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }

            while (!ct.IsCancellationRequested)
            {
                if (getGga() is { } gga)
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(gga.TrimEnd() + "\r\n"), ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                    LastGgaSentAt = DateTimeOffset.UtcNow;
                }

                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
        }

        /// <summary>Changes the state and raises <see cref="StateChanged"/>.</summary>
        private void SetState(NtripState state)
        {
            if (State == state)
            {
                return;
            }

            State = state;
            StateChanged?.Invoke();
        }

        /// <summary>A caster response's status line, status code, and whether it is a sourcetable or chunked.</summary>
        internal sealed record ResponseHeader(string StatusLine, int Status, bool IsSourcetable, bool Chunked);

        /// <summary>Reads header lines, then hands out the rest of the bytes unchanged.</summary>
        internal sealed class BufferedReader(Stream stream) : IBodyReader
        {
            private readonly byte[] buf = new byte[8192];
            private int pos, len;

            /// <summary>After "ICY 200 OK" some casters send an empty line, some do not.</summary>
            public bool SkipLeadingCrLf { get; set; }

            /// <summary>One header line without CR/LF; null at the end of the stream.</summary>
            public async ValueTask<string?> ReadLineAsync(CancellationToken ct)
            {
                var sb = new StringBuilder();
                while (true)
                {
                    if (!await FillAsync(ct).ConfigureAwait(false))
                    {
                        return sb.Length > 0 ? sb.ToString() : null;
                    }

                    var b = buf[pos++];
                    if (b == '\n')
                    {
                        return sb.ToString().TrimEnd('\r');
                    }

                    if (sb.Length > 8192)
                    {
                        throw new NtripException("Невалиден отговор от кастера.", fatal: false);
                    }

                    sb.Append((char)b);
                }
            }

            /// <summary>Body bytes, first those already buffered with the headers.</summary>
            public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
            {
                if (!await FillAsync(ct).ConfigureAwait(false))
                {
                    return 0;
                }

                if (SkipLeadingCrLf)
                {
                    SkipLeadingCrLf = false;
                    // Skip a single CRLF (or LF) right after the ICY line; RTCM frames start with 0xD3, never with CR/LF.
                    if (buf[pos] == '\r')
                    {
                        pos++;
                        if (!await FillAsync(ct).ConfigureAwait(false))
                        {
                            return 0;
                        }
                    }

                    if (buf[pos] == '\n')
                    {
                        pos++;
                        if (!await FillAsync(ct).ConfigureAwait(false))
                        {
                            return 0;
                        }
                    }
                }

                var n = Math.Min(buffer.Length, len - pos);
                buf.AsMemory(pos, n).CopyTo(buffer);
                pos += n;
                return n;
            }

            /// <summary>Reads more from the stream when the buffer is empty; false at the end of the stream.</summary>
            private async ValueTask<bool> FillAsync(CancellationToken ct)
            {
                if (pos < len)
                {
                    return true;
                }

                pos = 0;
                len = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
                return len > 0;
            }
        }

        /// <summary>HTTP/1.1 chunked transfer decoding.</summary>
        internal sealed class ChunkedReader(BufferedReader inner) : IBodyReader
        {
            private long remaining;
            private bool done;

            /// <summary>The data of the next chunks; 0 after the last (zero-length) chunk.</summary>
            public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
            {
                if (done)
                {
                    return 0;
                }

                while (remaining == 0)
                {
                    var line = await inner.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null)
                    {
                        return 0;
                    }

                    if (line.Length == 0)
                    {
                        continue; // CRLF after the previous chunk
                    }

                    var size = line.Split(';')[0].Trim();
                    if (!long.TryParse(size, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out remaining))
                    {
                        throw new NtripException("Невалиден отговор от кастера (chunk).", fatal: false);
                    }

                    if (remaining == 0)
                    {
                        done = true;
                        return 0;
                    }
                }

                var n = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, remaining)], ct).ConfigureAwait(false);
                if (n == 0)
                {
                    return 0;
                }

                remaining -= n;
                return n;
            }
        }

        /// <summary>Cancels the session when nothing arrives for a while.</summary>
        private sealed class IdleTimer : IDisposable
        {
            private readonly Timer timer;
            private readonly TimeSpan timeout;

            /// <summary>
            /// Starts a timer that cancels <paramref name="cts"/> after <paramref name="timeout"/> without <see
            /// cref="Reset"/>.
            /// </summary>
            public IdleTimer(TimeSpan timeout, CancellationTokenSource cts)
            {
                this.timeout = timeout;
                timer = new Timer(_ =>
                {
                    try
                    {
                        cts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                        // The connection ended and disposed the source before the timer fired.
                    }
                }, null, timeout, Timeout.InfiniteTimeSpan);
            }

            /// <summary>Starts the timeout again: data has arrived.</summary>
            public void Reset()
            {
                timer.Change(timeout, Timeout.InfiniteTimeSpan);
            }

            /// <summary>Stops the timer.</summary>
            public void Dispose()
            {
                timer.Dispose();
            }
        }

        /// <summary>A NetworkStream that also disposes its TcpClient.</summary>
        private sealed class OwningStream(TcpClient client) : Stream
        {
            private readonly NetworkStream s = client.GetStream();

            /// <inheritdoc />
            public override bool CanRead => true;

            /// <inheritdoc />
            public override bool CanSeek => false;

            /// <inheritdoc />
            public override bool CanWrite => true;

            /// <inheritdoc />
            public override long Length => throw new NotSupportedException();

            /// <inheritdoc />
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            /// <inheritdoc />
            public override void Flush()
            {
                s.Flush();
            }

            /// <inheritdoc />
            public override Task FlushAsync(CancellationToken ct)
            {
                return s.FlushAsync(ct);
            }

            /// <inheritdoc />
            public override int Read(byte[] buffer, int offset, int count)
            {
                return s.Read(buffer, offset, count);
            }

            /// <inheritdoc />
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                return s.ReadAsync(buffer, ct);
            }

            /// <inheritdoc />
            public override void Write(byte[] buffer, int offset, int count)
            {
                s.Write(buffer, offset, count);
            }

            /// <inheritdoc />
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
            {
                return s.WriteAsync(buffer, ct);
            }

            /// <inheritdoc />
            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            /// <inheritdoc />
            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            /// <inheritdoc />
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    s.Dispose();
                    client.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
