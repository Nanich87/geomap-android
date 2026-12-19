using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace GeoMap.Core.Ntrip;

public enum NtripVersion
{
    /// <summary>NTRIP 1.0: "ICY 200 OK", raw stream. The most compatible choice.</summary>
    V1,
    /// <summary>NTRIP 2.0: HTTP/1.1, chunked transfer.</summary>
    V2,
}

public sealed record NtripSettings
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 2101;
    public string Mountpoint { get; init; } = "";
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public NtripVersion Version { get; init; } = NtripVersion.V1;

    /// <summary>Send the receiver's GGA to the caster. Required by network (VRS/nearest) mountpoints.</summary>
    public bool SendGga { get; init; } = true;
    public TimeSpan GgaInterval { get; init; } = TimeSpan.FromSeconds(10);

    public string UserAgent { get; init; } = "NTRIP GeoMap/0.1";
}

public sealed record SourcetableEntry
{
    public required string Mountpoint { get; init; }
    public string Identifier { get; init; } = "";
    public string Format { get; init; } = "";
    public string FormatDetails { get; init; } = "";
    public string NavSystem { get; init; } = "";
    public string Network { get; init; } = "";
    public string Country { get; init; } = "";
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    /// <summary>The caster wants the rover's GGA (network solution).</summary>
    public bool NeedsGga { get; init; }
    public bool IsNetwork { get; init; }
    public string Authentication { get; init; } = "";
    public int? Bitrate { get; init; }

    /// <summary>Great-circle distance to a point, kilometres; null without a position.</summary>
    public double? DistanceKm(double lat, double lon)
    {
        if (Latitude is not { } la || Longitude is not { } lo || (la == 0 && lo == 0))
            return null;
        const double r = 6371.0;
        double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(la - lat);
        var dLon = Rad(lo - lon);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat)) * Math.Cos(Rad(la)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

/// <summary>An error the user has to fix (wrong password, unknown mountpoint): retrying will not help.</summary>
public sealed class NtripException(string message, bool fatal) : Exception(message)
{
    public bool IsFatal { get; } = fatal;
}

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

/// <summary>
/// NTRIP client (rev 1 and rev 2) over plain TCP. Not thread-safe: one <see cref="RunAsync"/> at a time.
/// </summary>
public sealed class NtripClient
{
    private readonly Func<string, int, CancellationToken, Task<Stream>> _connect;

    public NtripClient(Func<string, int, CancellationToken, Task<Stream>>? connect = null)
    {
        _connect = connect ?? ConnectTcpAsync;
    }

    public NtripState State { get; private set; } = NtripState.Stopped;
    public string? LastError { get; private set; }
    public long BytesReceived { get; private set; }
    public DateTimeOffset? LastDataAt { get; private set; }
    public DateTimeOffset? LastGgaSentAt { get; private set; }
    public int Reconnects { get; private set; }

    public event Action? StateChanged;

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
                    delay = TimeSpan.FromSeconds(2);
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

    /// <summary>One connection. Returns whether any correction data arrived.</summary>
    private async Task<bool> SessionAsync(
        NtripSettings s,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> onData,
        Func<string?> getGga,
        CancellationToken ct)
    {
        // Network mountpoints often say nothing until they have a position: wait briefly for one.
        var gga = s.SendGga ? await WaitForGgaAsync(getGga, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false) : null;

        await using var stream = await _connect(s.Host, s.Port, ct).ConfigureAwait(false);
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
                    return receivedAny;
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
                try { await ggaTask.ConfigureAwait(false); }
                catch (Exception) { /* the session is over anyway */ }
            }
        }
    }

    private async Task GgaLoopAsync(Stream stream, Func<string?> getGga, TimeSpan interval, bool sendNow, CancellationToken ct)
    {
        if (!sendNow)
            await Task.Delay(interval, ct).ConfigureAwait(false);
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

    private static async Task<string?> WaitForGgaAsync(Func<string?> getGga, TimeSpan timeout, CancellationToken ct)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            if (getGga() is { } g)
                return g.TrimEnd();
            if (DateTime.UtcNow >= until)
                return null;
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
    }

    // ---- sourcetable ----

    /// <summary>Downloads and parses the caster's sourcetable (mountpoint list). Works without credentials on most casters.</summary>
    public async Task<IReadOnlyList<SourcetableEntry>> GetSourcetableAsync(NtripSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.Host))
            throw new NtripException("Въведете адрес на кастера.", fatal: true);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await using var stream = await _connect(settings.Host, settings.Port, timeout.Token).ConfigureAwait(false);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(BuildRequest(settings, "", null)), timeout.Token).ConfigureAwait(false);

            var reader = new BufferedReader(stream);
            var response = await ReadResponseHeaderAsync(reader, timeout.Token).ConfigureAwait(false);
            if (response.Status == 401)
                throw new NtripException("Кастерът иска потребител и парола и за списъка.", fatal: true);
            if (!response.IsSourcetable && response.Status != 200)
                throw new NtripException($"Кастерът отговори: {response.StatusLine}", fatal: true);

            var body = response.Chunked ? new ChunkedReader(reader) : (IBodyReader)reader;
            using var ms = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var n = await body.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (n == 0)
                    break;
                ms.Write(buffer, 0, n);
                if (ms.Length > 4 * 1024 * 1024)
                    break;
                // Many casters keep the socket open after the table.
                if (EndsWithEndSourcetable(ms))
                    break;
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

    private static bool EndsWithEndSourcetable(MemoryStream ms)
    {
        var tail = Encoding.ASCII.GetString(ms.GetBuffer(), (int)Math.Max(0, ms.Length - 32), (int)Math.Min(32, ms.Length));
        return tail.Contains("ENDSOURCETABLE", StringComparison.Ordinal);
    }

    public static IReadOnlyList<SourcetableEntry> ParseSourcetable(string text)
    {
        var list = new List<SourcetableEntry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("STR;", StringComparison.Ordinal))
                continue;
            var f = line.Split(';');
            string F(int i) => i < f.Length ? f[i].Trim() : "";
            double? D(int i) => double.TryParse(F(i), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
            if (F(1).Length == 0)
                continue;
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

    // ---- protocol ----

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
            sb.Append("Ntrip-GGA: ").Append(gga.TrimEnd()).Append("\r\n");
        sb.Append("Accept: */*\r\n");
        sb.Append("Connection: close\r\n\r\n");
        return sb.ToString();
    }

    internal sealed record ResponseHeader(string StatusLine, int Status, bool IsSourcetable, bool Chunked);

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
                break;
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && value.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                chunked = true;
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && value.StartsWith("gnss/sourcetable", StringComparison.OrdinalIgnoreCase))
                sourcetable = true;
        }
        return new ResponseHeader(status, ParseStatus(status), sourcetable, chunked);
    }

    private static int ParseStatus(string line)
    {
        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[1], out var code) ? code : 0;
    }

    private static void CheckStatus(ResponseHeader r, string mountpoint)
    {
        if (r.IsSourcetable)
            throw new NtripException($"Кастерът няма точка за достъп „{mountpoint}“ (върна списъка).", fatal: true);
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

    private static void Validate(NtripSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.Host))
            throw new NtripException("Въведете адрес на кастера.", fatal: true);
        if (s.Port is <= 0 or > 65535)
            throw new NtripException("Невалиден порт.", fatal: true);
        if (string.IsNullOrWhiteSpace(s.Mountpoint))
            throw new NtripException("Изберете точка за достъп (mountpoint).", fatal: true);
    }

    private static string Describe(Exception ex) => ex switch
    {
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } => "Адресът на кастера не е намерен.",
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => "Кастерът отказа връзката (проверете порта).",
        SocketException { SocketErrorCode: SocketError.TimedOut } => "Кастерът не отговаря.",
        SocketException { SocketErrorCode: SocketError.NetworkUnreachable or SocketError.HostUnreachable } => "Няма интернет.",
        IOException or SocketException => "Връзката с кастера прекъсна.",
        _ => ex.Message,
    };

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

    private void SetState(NtripState state)
    {
        if (State == state)
            return;
        State = state;
        StateChanged?.Invoke();
    }

    // ---- stream helpers ----

    internal interface IBodyReader
    {
        ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
    }

    /// <summary>Reads header lines, then hands out the rest of the bytes unchanged.</summary>
    internal sealed class BufferedReader(Stream stream) : IBodyReader
    {
        private readonly byte[] _buf = new byte[8192];
        private int _pos, _len;

        /// <summary>After "ICY 200 OK" some casters send an empty line, some do not.</summary>
        public bool SkipLeadingCrLf { get; set; }

        private async ValueTask<bool> FillAsync(CancellationToken ct)
        {
            if (_pos < _len)
                return true;
            _pos = 0;
            _len = await stream.ReadAsync(_buf, ct).ConfigureAwait(false);
            return _len > 0;
        }

        public async ValueTask<string?> ReadLineAsync(CancellationToken ct)
        {
            var sb = new StringBuilder();
            while (true)
            {
                if (!await FillAsync(ct).ConfigureAwait(false))
                    return sb.Length > 0 ? sb.ToString() : null;
                var b = _buf[_pos++];
                if (b == '\n')
                    return sb.ToString().TrimEnd('\r');
                if (sb.Length > 8192)
                    throw new NtripException("Невалиден отговор от кастера.", fatal: false);
                sb.Append((char)b);
            }
        }

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            if (!await FillAsync(ct).ConfigureAwait(false))
                return 0;
            if (SkipLeadingCrLf)
            {
                SkipLeadingCrLf = false;
                // Skip a single CRLF (or LF) right after the ICY line; RTCM frames start with 0xD3, never with CR/LF.
                if (_buf[_pos] == '\r')
                {
                    _pos++;
                    if (!await FillAsync(ct).ConfigureAwait(false))
                        return 0;
                }
                if (_buf[_pos] == '\n')
                {
                    _pos++;
                    if (!await FillAsync(ct).ConfigureAwait(false))
                        return 0;
                }
            }
            var n = Math.Min(buffer.Length, _len - _pos);
            _buf.AsMemory(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }
    }

    /// <summary>HTTP/1.1 chunked transfer decoding.</summary>
    internal sealed class ChunkedReader(BufferedReader inner) : IBodyReader
    {
        private long _remaining;
        private bool _done;

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            if (_done)
                return 0;
            while (_remaining == 0)
            {
                var line = await inner.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    return 0;
                if (line.Length == 0)
                    continue; // CRLF after the previous chunk
                var size = line.Split(';')[0].Trim();
                if (!long.TryParse(size, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _remaining))
                    throw new NtripException("Невалиден отговор от кастера (chunk).", fatal: false);
                if (_remaining == 0)
                {
                    _done = true;
                    return 0;
                }
            }
            var n = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _remaining)], ct).ConfigureAwait(false);
            if (n == 0)
                return 0;
            _remaining -= n;
            return n;
        }
    }

    /// <summary>Cancels the session when nothing arrives for a while.</summary>
    private sealed class IdleTimer : IDisposable
    {
        private readonly Timer _timer;
        private readonly TimeSpan _timeout;

        public IdleTimer(TimeSpan timeout, CancellationTokenSource cts)
        {
            _timeout = timeout;
            _timer = new Timer(_ => { try { cts.Cancel(); } catch (ObjectDisposedException) { } }, null, timeout, Timeout.InfiniteTimeSpan);
        }

        public void Reset() => _timer.Change(_timeout, Timeout.InfiniteTimeSpan);
        public void Dispose() => _timer.Dispose();
    }

    /// <summary>A NetworkStream that also disposes its TcpClient.</summary>
    private sealed class OwningStream(TcpClient client) : Stream
    {
        private readonly NetworkStream _s = client.GetStream();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _s.Flush();
        public override Task FlushAsync(CancellationToken ct) => _s.FlushAsync(ct);
        public override int Read(byte[] buffer, int offset, int count) => _s.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => _s.ReadAsync(buffer, ct);
        public override void Write(byte[] buffer, int offset, int count) => _s.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => _s.WriteAsync(buffer, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _s.Dispose();
                client.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
