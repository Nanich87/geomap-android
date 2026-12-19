namespace GeoMap.Core.Ntrip
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Resources;

    /// <summary>
    /// NTRIP client (rev 1 and rev 2) over plain TCP. Not thread-safe: one <see cref="RunAsync"/> at a time.
    /// </summary>
    public sealed class NtripClient
    {
        /// <summary>The line end that HTTP headers and NMEA sentences require, whatever the platform.</summary>
        private const string CrLf = "\r\n";

        private readonly Func<string, int, CancellationToken, Task<Stream>> connect;

        /// <summary>
        /// Creates a client; <paramref name="connect"/> opens the TCP stream (a fake caster in tests).
        /// </summary>
        /// <param name="connect">Opens a stream to a host and port; a TCP connection when null.</param>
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
            /// <param name="buffer">Where to put the bytes.</param>
            /// <param name="ct">Cancels the read.</param>
            /// <returns>The number of bytes read.</returns>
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
        /// <param name="text">The sourcetable.</param>
        /// <returns>The mountpoints.</returns>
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
                if (Field(f, 1).Length == 0)
                {
                    continue;
                }

                list.Add(new SourcetableEntry
                {
                    Mountpoint = Field(f, 1),
                    Identifier = Field(f, 2),
                    Format = Field(f, 3),
                    FormatDetails = Field(f, 4),
                    NavSystem = Field(f, 6),
                    Network = Field(f, 7),
                    Country = Field(f, 8),
                    Latitude = NumberField(f, 9),
                    Longitude = NumberField(f, 10),
                    NeedsGga = Field(f, 11) == "1",
                    IsNetwork = Field(f, 12) == "1",
                    Authentication = Field(f, 15),
                    Bitrate = int.TryParse(Field(f, 17), out var b) ? b : null,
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
        /// <param name="settings">The caster, mountpoint and credentials.</param>
        /// <param name="ct">Stops the client.</param>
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
                        LastError = CoreStrings.CasterClosed;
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
        /// <param name="settings">The caster and credentials.</param>
        /// <param name="ct">Cancels the download.</param>
        /// <returns>The mountpoints.</returns>
        public async Task<IReadOnlyList<SourcetableEntry>> GetSourcetableAsync(NtripSettings settings, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(settings.Host))
            {
                throw new NtripException(CoreStrings.EnterCasterAddress, fatal: true);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await using var stream = await connect(settings.Host, settings.Port, timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(BuildRequest(settings, string.Empty, null)), timeout.Token).ConfigureAwait(false);

                var reader = new BufferedReader(stream);
                var response = await ReadResponseHeaderAsync(reader, timeout.Token).ConfigureAwait(false);
                if (response.Status == 401)
                {
                    throw new NtripException(CoreStrings.CasterNeedsLoginForList, fatal: true);
                }

                if (!response.IsSourcetable && response.Status != 200)
                {
                    throw new NtripException(string.Format(CultureInfo.CurrentCulture, CoreStrings.CasterAnswered, response.StatusLine), fatal: true);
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
                throw new NtripException(CoreStrings.CasterTimeout, fatal: true);
            }
            catch (Exception ex) when (ex is not NtripException and not OperationCanceledException)
            {
                throw new NtripException(Describe(ex), fatal: true);
            }
        }

        /// <summary>
        /// The HTTP request for a mountpoint (or the sourcetable for an empty one), with the GGA header in NTRIP 2.0.
        /// </summary>
        /// <param name="s">The settings.</param>
        /// <param name="mountpoint">The mountpoint; empty for the sourcetable.</param>
        /// <param name="gga">The position to send, if any.</param>
        /// <returns>The request text.</returns>
        internal static string BuildRequest(NtripSettings s, string mountpoint, string? gga)
        {
            var sb = new StringBuilder();
            var path = "/" + Uri.EscapeDataString(mountpoint.Trim().TrimStart('/'));
            if (s.Version == NtripVersion.V2)
            {
                sb.Append("GET ").Append(path).Append(" HTTP/1.1").Append(CrLf);
                sb.Append("Host: ").Append(s.Host).Append(':').Append(s.Port.ToString(CultureInfo.InvariantCulture)).Append(CrLf);
                sb.Append("Ntrip-Version: Ntrip/2.0").Append(CrLf);
            }
            else
            {
                sb.Append("GET ").Append(path).Append(" HTTP/1.0").Append(CrLf);
            }

            sb.Append("User-Agent: ").Append(s.UserAgent).Append(CrLf);
            if (!string.IsNullOrEmpty(s.Username) || !string.IsNullOrEmpty(s.Password))
            {
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Username}:{s.Password}"));
                sb.Append("Authorization: Basic ").Append(token).Append(CrLf);
            }

            if (gga is not null)
            {
                sb.Append("Ntrip-GGA: ").Append(gga.TrimEnd()).Append(CrLf);
            }

            sb.Append("Accept: */*").Append(CrLf);
            sb.Append("Connection: close").Append(CrLf);

            // An empty line ends the headers.
            sb.Append(CrLf);
            return sb.ToString();
        }

        /// <summary>Reads the status line and headers of a caster response.</summary>
        /// <param name="reader">The connection's reader.</param>
        /// <param name="ct">Cancels the read.</param>
        /// <returns>The status and the headers that matter.</returns>
        internal static async Task<ResponseHeader> ReadResponseHeaderAsync(BufferedReader reader, CancellationToken ct)
        {
            var status = await reader.ReadLineAsync(ct).ConfigureAwait(false)
                         ?? throw new NtripException(CoreStrings.CasterClosedWithoutAnswer, fatal: false);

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

        /// <summary>One field of a sourcetable line, trimmed; empty when the line is shorter.</summary>
        /// <param name="fields">The line split at ';'.</param>
        /// <param name="index">The field's position.</param>
        /// <returns>The field's text.</returns>
        private static string Field(string[] fields, int index)
        {
            return index < fields.Length ? fields[index].Trim() : string.Empty;
        }

        /// <summary>One numeric field of a sourcetable line; null when it is missing or not a number.</summary>
        /// <param name="fields">The line split at ';'.</param>
        /// <param name="index">The field's position.</param>
        /// <returns>The number, or null.</returns>
        private static double? NumberField(string[] fields, int index)
        {
            return double.TryParse(Field(fields, index), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }

        /// <summary>
        /// Waits up to <paramref name="timeout"/> for the receiver's first GGA; null when none comes.
        /// </summary>
        /// <param name="getGga">Gives the latest GGA, or null.</param>
        /// <param name="timeout">How long to wait.</param>
        /// <param name="ct">Cancels the wait.</param>
        /// <returns>The GGA sentence, or null.</returns>
        private static async Task<string?> WaitForGgaAsync(Func<string?> getGga, TimeSpan timeout, CancellationToken ct)
        {
            var until = DateTime.UtcNow + timeout;
            while (true)
            {
                if (getGga() is string g)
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
        /// <param name="ms">The bytes received.</param>
        /// <returns>True when the sourcetable is complete.</returns>
        private static bool EndsWithEndSourcetable(MemoryStream ms)
        {
            var tail = Encoding.ASCII.GetString(ms.GetBuffer(), (int)Math.Max(0, ms.Length - 32), (int)Math.Min(32, ms.Length));
            return tail.Contains("ENDSOURCETABLE", StringComparison.Ordinal);
        }

        /// <summary>
        /// The status code of "ICY 200 OK", "HTTP/1.1 401 Unauthorized" and the like; 0 when unreadable.
        /// </summary>
        /// <param name="line">The status line.</param>
        /// <returns>The status code.</returns>
        private static int ParseStatus(string line)
        {
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && int.TryParse(parts[1], out var code) ? code : 0;
        }

        /// <summary>
        /// Throws <see cref="NtripException"/> with a user message for anything but a stream of corrections.
        /// </summary>
        /// <param name="r">The response header.</param>
        /// <param name="mountpoint">The mountpoint asked for, for the message.</param>
        private static void CheckStatus(ResponseHeader r, string mountpoint)
        {
            if (r.IsSourcetable)
            {
                throw new NtripException(string.Format(CultureInfo.CurrentCulture, CoreStrings.CasterHasNoMountpointList, mountpoint), fatal: true);
            }

            switch (r.Status)
            {
                case 200:
                {
                    return;
                }

                case 401:
                {
                    throw new NtripException(CoreStrings.WrongUserOrPassword, fatal: true);
                }

                case 403:
                {
                    throw new NtripException(CoreStrings.AccessDenied, fatal: true);
                }

                case 404:
                {
                    throw new NtripException(string.Format(CultureInfo.CurrentCulture, CoreStrings.NoMountpoint, mountpoint), fatal: true);
                }

                case 409:
                {
                    throw new NtripException(CoreStrings.UserAlreadyConnected, fatal: false);
                }

                default:
                {
                    throw new NtripException(string.Format(CultureInfo.CurrentCulture, CoreStrings.CasterAnswered, r.StatusLine), fatal: r.Status is >= 400 and < 500);
                }
            }
        }

        /// <summary>Throws <see cref="NtripException"/> for missing caster, port or mountpoint.</summary>
        /// <param name="s">The settings.</param>
        private static void Validate(NtripSettings s)
        {
            if (string.IsNullOrWhiteSpace(s.Host))
            {
                throw new NtripException(CoreStrings.EnterCasterAddress, fatal: true);
            }

            if (s.Port is <= 0 or > 65535)
            {
                throw new NtripException(CoreStrings.InvalidPort, fatal: true);
            }

            if (string.IsNullOrWhiteSpace(s.Mountpoint))
            {
                throw new NtripException(CoreStrings.ChooseMountpoint, fatal: true);
            }
        }

        /// <summary>A user message in Bulgarian for a network error.</summary>
        /// <param name="ex">The error.</param>
        /// <returns>The message.</returns>
        private static string Describe(Exception ex)
        {
            return ex switch
            {
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } => CoreStrings.CasterNotFound,
                SocketException { SocketErrorCode: SocketError.ConnectionRefused } => CoreStrings.CasterRefused,
                SocketException { SocketErrorCode: SocketError.TimedOut } => CoreStrings.CasterNotResponding,
                SocketException { SocketErrorCode: SocketError.NetworkUnreachable or SocketError.HostUnreachable } => CoreStrings.NoInternet,
                IOException or SocketException => CoreStrings.CasterConnectionLost,
                _ => ex.Message,
            };
        }

        /// <summary>Opens a TCP connection with a connect timeout.</summary>
        /// <param name="host">The caster's host.</param>
        /// <param name="port">The caster's port.</param>
        /// <param name="ct">Cancels the connection.</param>
        /// <returns>The network stream.</returns>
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
        /// <param name="s">The settings.</param>
        /// <param name="onData">Gets the correction bytes.</param>
        /// <param name="getGga">Gives the latest GGA, or null.</param>
        /// <param name="ct">Ends the session.</param>
        /// <returns>True when corrections arrived.</returns>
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
                throw new NtripException(CoreStrings.NoCasterData30s, fatal: false);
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
                    catch (Exception)
                    {
                        // The session is over anyway.
                    }
                }
            }
        }

        /// <summary>Sends the latest GGA to the caster every <paramref name="interval"/> while connected.</summary>
        /// <param name="stream">The connection to the caster.</param>
        /// <param name="getGga">Gives the latest GGA, or null.</param>
        /// <param name="interval">The pause between sentences.</param>
        /// <param name="sendNow">Whether to send one right away.</param>
        /// <param name="ct">Stops the loop.</param>
        private async Task GgaLoopAsync(Stream stream, Func<string?> getGga, TimeSpan interval, bool sendNow, CancellationToken ct)
        {
            if (!sendNow)
            {
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }

            while (!ct.IsCancellationRequested)
            {
                if (getGga() is string gga)
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(gga.TrimEnd() + CrLf), ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                    LastGgaSentAt = DateTimeOffset.UtcNow;
                }

                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
        }

        /// <summary>Changes the state and raises <see cref="StateChanged"/>.</summary>
        /// <param name="state">The new state.</param>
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
        /// <param name="StatusLine">The first line of the response.</param>
        /// <param name="Status">The status code, e.g. 200.</param>
        /// <param name="IsSourcetable">Whether the caster sent its sourcetable instead of a stream.</param>
        /// <param name="Chunked">Whether the body uses chunked transfer encoding.</param>
        internal sealed record ResponseHeader(string StatusLine, int Status, bool IsSourcetable, bool Chunked);

        /// <summary>Reads header lines, then hands out the rest of the bytes unchanged.</summary>
        /// <param name="stream">The connection to the caster.</param>
        internal sealed class BufferedReader(Stream stream) : IBodyReader
        {
            private readonly byte[] buf = new byte[8192];
            private int pos, len;

            /// <summary>After "ICY 200 OK" some casters send an empty line, some do not.</summary>
            public bool SkipLeadingCrLf { get; set; }

            /// <summary>One header line without CR/LF; null at the end of the stream.</summary>
            /// <param name="ct">Cancels the read.</param>
            /// <returns>The line, or null.</returns>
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
                        throw new NtripException(CoreStrings.InvalidCasterResponse, fatal: false);
                    }

                    sb.Append((char)b);
                }
            }

            /// <summary>Body bytes, first those already buffered with the headers.</summary>
            /// <param name="buffer">Where to put the bytes.</param>
            /// <param name="ct">Cancels the read.</param>
            /// <returns>The number of bytes read; 0 at the end of the stream.</returns>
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
            /// <param name="ct">Cancels the read.</param>
            /// <returns>True when there are bytes to read.</returns>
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
        /// <param name="inner">The reader of the raw body.</param>
        internal sealed class ChunkedReader(BufferedReader inner) : IBodyReader
        {
            private long remaining;
            private bool done;

            /// <summary>The data of the next chunks; 0 after the last (zero-length) chunk.</summary>
            /// <param name="buffer">Where to put the bytes.</param>
            /// <param name="ct">Cancels the read.</param>
            /// <returns>The number of bytes read.</returns>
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
                        throw new NtripException(CoreStrings.InvalidCasterChunk, fatal: false);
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
            /// <param name="timeout">How long the data may stop.</param>
            /// <param name="cts">The source to cancel.</param>
            public IdleTimer(TimeSpan timeout, CancellationTokenSource cts)
            {
                this.timeout = timeout;
                timer = new Timer(
                    _ =>
                {
                    try
                    {
                        cts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                        // The connection ended and disposed the source before the timer fired.
                    }
                },
                    null,
                    timeout,
                    Timeout.InfiniteTimeSpan);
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
        /// <param name="client">The connected client.</param>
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
