namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Reads NMEA from a receiver connection and keeps its current state.
    /// Events are raised on the reading thread, not the UI thread.
    /// </summary>
    public sealed class GnssReceiver
    {
        private readonly IGnssConnection connection;
        private readonly NmeaLineSplitter splitter = new();
        private readonly GnssStateTracker tracker;
        private readonly SemaphoreSlim writeLock = new(1, 1);

        /// <summary>
        /// Creates a receiver reading from <paramref name="connection"/>; <paramref name="time"/> stamps the epochs (a
        /// fake one in tests).
        /// </summary>
        /// <param name="connection">The open connection to the receiver.</param>
        /// <param name="time">The clock; the system clock when null.</param>
        public GnssReceiver(IGnssConnection connection, TimeProvider? time = null)
        {
            this.connection = connection;
            tracker = new GnssStateTracker(time);
        }

        /// <summary>Raised after each GGA, i.e. once per epoch.</summary>
        public event EventHandler<GnssSnapshot>? EpochCompleted;

        /// <summary>Raised for every line that passed the checksum, for the NMEA log.</summary>
        public event EventHandler<string>? SentenceReceived;

        /// <summary>Every chunk read from the receiver, binary included (UBX acknowledgements). A copy, safe to keep.</summary>
        public event EventHandler<byte[]>? DataReceived;

        /// <summary>The receiver state after the last sentence.</summary>
        public GnssSnapshot Current => tracker.Current;

        /// <summary>The last valid GGA sentence, as received. The NTRIP client sends it to the caster.</summary>
        public string? LastGgaSentence { get; private set; }

        /// <summary>Reads until the stream ends, the connection fails or <paramref name="ct"/> is cancelled.</summary>
        /// <param name="ct">Stops the reading.</param>
        public async Task RunAsync(CancellationToken ct)
        {
            var buffer = new byte[4096];
            var lines = new List<string>();

            while (!ct.IsCancellationRequested)
            {
                var read = await connection.Input.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                if (DataReceived is EventHandler<byte[]> raw)
                {
                    raw(this, buffer.AsSpan(0, read).ToArray());
                }

                lines.Clear();
                splitter.Push(buffer.AsSpan(0, read), lines);
                foreach (var line in lines)
                {
                    ProcessLine(line);
                }
            }
        }

        /// <summary>Sends bytes to the receiver (RTCM corrections or configuration commands). Safe to call from any thread.</summary>
        /// <param name="data">The bytes to send.</param>
        /// <param name="ct">Cancels the write.</param>
        public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            await writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await connection.Output.WriteAsync(data, ct).ConfigureAwait(false);
                await connection.Output.FlushAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                writeLock.Release();
            }
        }

        /// <summary>
        /// Parses one checksum-verified line and updates the state; raises <see cref="EpochCompleted"/> after a GGA.
        /// </summary>
        /// <param name="line">The NMEA line.</param>
        internal void ProcessLine(string line)
        {
            if (!NmeaSentence.TryParse(line, out var sentence) || sentence is null)
            {
                return;
            }

            SentenceReceived?.Invoke(this, line);

            if (NmeaMessageParser.Parse(sentence) is not Messages.NmeaMessage message)
            {
                return;
            }

            if (sentence.Type == "GGA")
            {
                LastGgaSentence = line;
            }

            if (tracker.Apply(message))
            {
                EpochCompleted?.Invoke(this, tracker.Current);
            }
        }
    }
}
