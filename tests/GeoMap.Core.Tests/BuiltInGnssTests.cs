namespace GeoMap.Core.Tests
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;
    using Xunit;

    public class BuiltInGnssTests
    {
        private static readonly DateTimeOffset Time = new(2026, 12, 20, 9, 30, 15, 250, TimeSpan.Zero);

        [Fact]
        public void Built_sentences_have_a_valid_checksum()
        {
            Assert.True(NmeaSentence.TryParse(NmeaWriter.Gga(Time, 42.6977, 23.3219, 550.5, 38.2, 9), out var gga));
            Assert.Equal("GGA", gga!.Type);
            Assert.True(NmeaSentence.TryParse(NmeaWriter.Gst(Time, 3.5, 6), out var gst));
            Assert.Equal("GST", gst!.Type);
        }

        [Fact]
        public async Task Feed_stream_gives_the_lines_and_then_the_end()
        {
            var stream = new NmeaFeedStream();
            stream.AddLine("$A");
            stream.AddLine("$B\r\n");
            stream.Complete();

            using var reader = new StreamReader(stream);
            Assert.Equal("$A\r\n$B\r\n", await reader.ReadToEndAsync());
        }

        [Fact]
        public async Task Feed_stream_read_waits_and_can_be_cancelled()
        {
            var stream = new NmeaFeedStream();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(new byte[16], cts.Token).AsTask());
        }

        [Fact]
        public async Task Receiver_reads_position_and_accuracy_from_built_sentences()
        {
            var feed = new NmeaFeedStream();
            var receiver = new GnssReceiver(new Connection(feed));

            // GST first: an epoch ends with the GGA, so the accuracy is in the same snapshot.
            feed.AddLine(NmeaWriter.Gst(Time, 4, 7.5));
            feed.AddLine(NmeaWriter.Gga(Time, -42.6977, -23.3219, 550.5, 38.25, 9));
            feed.Complete();
            await receiver.RunAsync(CancellationToken.None);

            var s = receiver.Current;
            Assert.Equal(FixQuality.Autonomous, s.Quality);
            Assert.Equal(-42.6977, s.Latitude!.Value, 1e-9);
            Assert.Equal(-23.3219, s.Longitude!.Value, 1e-9);
            Assert.Equal(588.75, s.EllipsoidalHeight!.Value, 1e-6);
            Assert.Equal(9, s.SatellitesUsed);
            Assert.Equal(4, s.HorizontalAccuracy!.Value, 1e-3);
            Assert.Equal(7.5, s.VerticalAccuracy!.Value, 1e-9);
        }

        [Fact]
        public void Gga_without_height_leaves_the_height_fields_empty()
        {
            var line = NmeaWriter.Gga(Time, 42.5, 23.25, null, 0, null);
            Assert.StartsWith("$GNGGA,093015.25,4230.0000000,N,02315.0000000,E,1,,,,,,,,*", line);
        }

        private sealed class Connection(Stream input) : IGnssConnection
        {
            public string Name => "phone";

            public Stream Input { get; } = input;

            public Stream Output { get; } = Stream.Null;

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }
}
