namespace GeoMap.Core.Gnss
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Channels;
    using System.Threading.Tasks;

    /// <summary>
    /// A read-only stream fed with NMEA lines from code, for sources that hand over sentences instead of bytes (the
    /// phone's own GNSS chip). A read waits for the next line; <see cref="Complete"/> ends the stream.
    /// </summary>
    public sealed class NmeaFeedStream : Stream
    {
        private readonly Channel<byte[]> lines = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        private byte[] current = [];
        private int offset;

        /// <inheritdoc />
        public override bool CanRead => true;

        /// <inheritdoc />
        public override bool CanSeek => false;

        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc />
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <summary>Adds a line for the reader; CR LF is added when it is missing. Safe from any thread.</summary>
        /// <param name="line">The NMEA sentence.</param>
        public void AddLine(string line)
        {
            var text = line.EndsWith('\n') ? line : line + "\r\n";
            lines.Writer.TryWrite(Encoding.ASCII.GetBytes(text));
        }

        /// <summary>Ends the stream: the reader gets the lines still queued, then the end.</summary>
        public void Complete()
        {
            lines.Writer.TryComplete();
        }

        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (offset == current.Length)
            {
                if (!await lines.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false) || !lines.Reader.TryRead(out var next))
                {
                    return 0;
                }

                current = next;
                offset = 0;
            }

            var count = Math.Min(buffer.Length, current.Length - offset);
            current.AsSpan(offset, count).CopyTo(buffer.Span);
            offset += count;
            return count;
        }

        /// <inheritdoc />
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        /// <inheritdoc />
        public override void Flush()
        {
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
        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
