namespace GeoMap.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Channels;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;
    using Xunit;

    public class ReceiverConfiguratorTests
    {
        [Fact]
        public async Task F9_flash_refused_falls_back_to_ram_and_bbr()
        {
            var steps = ReceiverSetup.Build(ReceiverModel.UbloxF9, 1, save: true);
            var (results, fake) = await Run(
                steps,
                data =>
                {
                    var flash = (data[7] & ReceiverSetup.LayerFlash) != 0;

                    // NMEA around the acknowledgement, as a real receiver sends it.
                    var ack = ReceiverSetup.Ubx(0x05, flash ? (byte)0x00 : (byte)0x01, [0x06, 0x8A]);
                    return [.. Encoding.ASCII.GetBytes(Nmea("GNGLL,,,,,,V,N")), .. ack, .. Encoding.ASCII.GetBytes(Nmea("GNGLL,,,,,,V,N"))];
                });
            var r = Assert.Single(results);
            Assert.Equal(SetupOutcome.Ok, r.Outcome);
            Assert.True(r.UsedFallback);
            Assert.Equal(2, fake.Written.Count);
        }

        [Fact]
        public async Task Unicore_responses_and_a_silent_receiver()
        {
            var steps = ReceiverSetup.Build(ReceiverModel.Unicore, 1, save: false);
            var (results, _) = await Run(
                steps,
                data =>
                {
                    var cmd = Encoding.ASCII.GetString(data).Trim();
                    var answer = cmd.StartsWith("GPHDT") ? "PARSING FAILD NO MATCHING FUNC GPHDT" : "OK";
                    return Encoding.ASCII.GetBytes(Nmea($"command,{cmd},response: {answer}"));
                });
            Assert.All(results.Where(r => !r.Step.Optional), r => Assert.Equal(SetupOutcome.Ok, r.Outcome));
            Assert.Equal(SetupOutcome.Refused, results.Single(r => r.Step.Optional).Outcome);

            var (silent, fake) = await Run(steps.Take(1).ToList(), _ => null);
            Assert.Equal(SetupOutcome.NoAnswer, silent.Single().Outcome);
            Assert.Equal(2, fake.Written.Count); // tried twice
        }

        [Theory]
        [InlineData("$command,GPGGA 0.2,response: OK*4F", "GPGGA 0.2", true, true)]
        [InlineData("$command,GPGGA 0.2,response: OK*4F", "GPRMC 0.2", false, false)]
        [InlineData("$command,SAVECONFIG,response: PARSING FAILD*00", "SAVECONFIG", true, false)]
        public void Unicore_response_matching(string line, string cmd, bool matches, bool ok)
        {
            Assert.Equal(matches, ReceiverConfigurator.IsUnicoreResponse(line, cmd, out var isOk));
            Assert.Equal(ok, isOk);
        }

        private static string Nmea(string body)
        {
            byte c = 0;
            foreach (var ch in body)
            {
                c ^= (byte)ch;
            }

            return $"${body}*{c:X2}\r\n";
        }

        private static async Task<(List<SetupResult>, FakeReceiver)> Run(IReadOnlyList<SetupStep> steps, Func<byte[], byte[]?> reply)
        {
            var fake = new FakeReceiver(reply);
            var receiver = new GnssReceiver(fake);
            using var cts = new CancellationTokenSource();
            var reading = receiver.RunAsync(cts.Token);
            var results = await new ReceiverConfigurator(receiver) { Timeout = TimeSpan.FromMilliseconds(300) }.RunAsync(steps);
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
            return (results, fake);
        }

        /// <summary>A receiver that answers each command it gets through <c>reply</c>.</summary>
        private sealed class FakeReceiver : IGnssConnection
        {
            private readonly Channel<byte[]> input = Channel.CreateUnbounded<byte[]>();

            public FakeReceiver(Func<byte[], byte[]?> reply)
            {
                Input = new ChannelStream(input.Reader);
                Output = new CallbackStream(data =>
                {
                    Written.Add(data);
                    if (reply(data) is byte[] answer)
                    {
                        input.Writer.TryWrite(answer);
                    }
                });
            }

            public List<byte[]> Written { get; } = [];
            public string Name => "fake";
            public Stream Input { get; }
            public Stream Output { get; }

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }

        private sealed class ChannelStream(ChannelReader<byte[]> reader) : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => 0;

            public override long Position
            {
                get => 0;
                set
                {
                }
            }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                var data = await reader.ReadAsync(ct);
                data.CopyTo(buffer);
                return data.Length;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override long Seek(long o, SeekOrigin s)
            {
                return 0;
            }

            public override void SetLength(long v)
            {
            }

            public override void Write(byte[] b, int o, int c)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class CallbackStream(Action<byte[]> onWrite) : Stream
        {
            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => 0;

            public override long Position
            {
                get => 0;
                set
                {
                }
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
            {
                onWrite(buffer.ToArray());
                return ValueTask.CompletedTask;
            }

            public override void Write(byte[] b, int o, int c)
            {
                onWrite(b[o..(o + c)]);
            }

            public override void Flush()
            {
            }

            public override long Seek(long o, SeekOrigin s)
            {
                return 0;
            }

            public override void SetLength(long v)
            {
            }

            public override int Read(byte[] b, int o, int c)
            {
                throw new NotSupportedException();
            }
        }
    }
}
