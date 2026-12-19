namespace GeoMap.Core.Gnss;

/// <summary>
/// Reads NMEA from a receiver connection and keeps its current state.
/// Events are raised on the reading thread, not the UI thread.
/// </summary>
public sealed class GnssReceiver
{
    private readonly IGnssConnection _connection;
    private readonly NmeaLineSplitter _splitter = new();
    private readonly GnssStateTracker _tracker;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public GnssReceiver(IGnssConnection connection, TimeProvider? time = null)
    {
        _connection = connection;
        _tracker = new GnssStateTracker(time);
    }

    public GnssSnapshot Current => _tracker.Current;

    /// <summary>The last valid GGA sentence, as received. The NTRIP client sends it to the caster.</summary>
    public string? LastGgaSentence { get; private set; }

    /// <summary>Raised after each GGA, i.e. once per epoch.</summary>
    public event EventHandler<GnssSnapshot>? EpochCompleted;

    /// <summary>Raised for every line that passed the checksum, for the NMEA log.</summary>
    public event EventHandler<string>? SentenceReceived;

    /// <summary>Every chunk read from the receiver, binary included (UBX acknowledgements). A copy, safe to keep.</summary>
    public event EventHandler<byte[]>? DataReceived;

    /// <summary>Reads until the stream ends, the connection fails or <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var buffer = new byte[4096];
        var lines = new List<string>();

        while (!ct.IsCancellationRequested)
        {
            var read = await _connection.Input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
                return;

            if (DataReceived is { } raw)
                raw(this, buffer.AsSpan(0, read).ToArray());

            lines.Clear();
            _splitter.Push(buffer.AsSpan(0, read), lines);
            foreach (var line in lines)
                ProcessLine(line);
        }
    }

    internal void ProcessLine(string line)
    {
        if (!NmeaSentence.TryParse(line, out var sentence) || sentence is null)
            return;

        SentenceReceived?.Invoke(this, line);

        if (NmeaMessageParser.Parse(sentence) is not { } message)
            return;

        if (sentence.Type == "GGA")
            LastGgaSentence = line;

        if (_tracker.Apply(message))
            EpochCompleted?.Invoke(this, _tracker.Current);
    }

    /// <summary>Sends bytes to the receiver (RTCM corrections or configuration commands). Safe to call from any thread.</summary>
    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _connection.Output.WriteAsync(data, ct).ConfigureAwait(false);
            await _connection.Output.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
