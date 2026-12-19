namespace GeoMap.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Ntrip;
    using Xunit;

    public class NtripTests
    {
        // ---- sourcetable and requests ----

        private const string Table =
            "SOURCETABLE 200 OK\r\nServer: test\r\nContent-Type: text/plain\r\n\r\n" +
            "CAS;caster.example;2101;Example;Org;0;BGR;42.70;23.32;0.0.0.0;0;http://example\r\n" +
            "NET;EX;Org;B;N;http://example;none;none;none\r\n" +
            "STR;SOFIA3;Sofia;RTCM 3.3;1006(10),1077(1),1087(1);2;GPS+GLO+GAL+BDS;EX;BGR;42.65;23.38;0;0;sNTRIP;none;B;N;5000;\r\n" +
            "STR;VRS_MSM4;Network;RTCM 3.2;1004(1);2;GPS+GLO;EX;BGR;0.00;0.00;1;1;GNSMART;none;B;Y;3000;\r\n" +
            "ENDSOURCETABLE\r\n";

        private const string Gga = "$GNGGA,083000.00,4241.86199,N,02319.31399,E,1,31,0.6,560.0,M,38.5,M,,*7C";

        private static readonly byte[] Corrections =
            [.. Station1006(1, 4311609.1652, 1858826.2678, 4303287.6869, 0), .. Msm(1077, 100), .. Msm(1087, 80)];

        [Fact]
        public void Crc24q_known_value()
        {
            // CRC-24Q of "123456789" is 0xCDE703.
            Assert.Equal(0xCDE703, Rtcm3Parser.Crc24Q("123456789"u8));
        }

        [Fact]
        public void Ecef_matches_proj()
        {
            var (x, y, z) = Rtcm3.GeodeticToEcef(42.6977, 23.3219, 600);
            Assert.Equal(4311609.1652, x, 1e-3);
            Assert.Equal(1858826.2678, y, 1e-3);
            Assert.Equal(4303287.6869, z, 1e-3);

            var (lat, lon, h) = Rtcm3.EcefToGeodetic(x, y, z);
            Assert.Equal(42.6977, lat, 1e-10);
            Assert.Equal(23.3219, lon, 1e-10);
            Assert.Equal(600, h, 1e-4);
        }

        [Fact]
        public void Parser_finds_frames_across_garbage_and_split_reads()
        {
            var parser = new Rtcm3Parser();
            var types = new List<int>();
            RtcmStation? station = null;
            parser.FrameReceived += f => types.Add(f.MessageType);
            parser.StationReceived += s => station = s;

            var bad = Msm(1077, 40);
            bad[10] ^= 0xFF; // corrupt one frame
            var stream = new byte[] { 0x00, 0xD3, 0xFF, 0x42 }
                .Concat(Station1006(2401, 4311609.1652, 1858826.2678, 4303287.6869, 1.234))
                .Concat(bad)
                .Concat(Msm(1087, 120))
                .Concat(Msm(1097, 7))
                .ToArray();

            // Byte by byte, the worst case for the buffering.
            foreach (var b in stream)
            {
                parser.Push([b]);
            }

            Assert.Equal([1006, 1087, 1097], types);
            Assert.Equal(1, parser.CrcErrors);
            Assert.NotNull(station);
            Assert.Equal(2401, station.StationId);
            Assert.Equal(4311609.1652, station.X, 1e-4);
            Assert.Equal(1858826.2678, station.Y, 1e-4);
            Assert.Equal(4303287.6869, station.Z, 1e-4);
            Assert.Equal(1.234, station.AntennaHeight!.Value, 1e-4);
            Assert.Equal(42.6977, station.Geodetic.Latitude, 1e-8);
        }

        [Fact]
        public void Sourcetable_is_parsed()
        {
            var list = NtripClient.ParseSourcetable(Table);
            Assert.Equal(2, list.Count);
            var sofia = list[0];
            Assert.Equal("SOFIA3", sofia.Mountpoint);
            Assert.Equal("RTCM 3.3", sofia.Format);
            Assert.Equal("GPS+GLO+GAL+BDS", sofia.NavSystem);
            Assert.False(sofia.NeedsGga);
            Assert.Equal(5000, sofia.Bitrate);
            Assert.Equal(7.12, sofia.DistanceKm(42.6977, 23.3219)!.Value, 0.02); // PROJ geodesic: 7.125 km

            var vrs = list[1];
            Assert.True(vrs.NeedsGga);
            Assert.True(vrs.IsNetwork);
            Assert.Null(vrs.DistanceKm(42.7, 23.3)); // 0,0 means unknown
        }

        [Fact]
        public void Requests_v1_and_v2()
        {
            var s = new NtripSettings { Host = "caster.example", Port = 2101, Mountpoint = "SOFIA3", Username = "user", Password = "päss" };

            var v1 = NtripClient.BuildRequest(s, s.Mountpoint, null);
            Assert.StartsWith("GET /SOFIA3 HTTP/1.0\r\nUser-Agent: NTRIP GeoMap/0.1\r\n", v1);
            Assert.Contains("Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("user:päss")) + "\r\n", v1);
            Assert.EndsWith("\r\n\r\n", v1);
            Assert.DoesNotContain("Ntrip-Version", v1);

            var v2 = NtripClient.BuildRequest(s with { Version = NtripVersion.V2 }, s.Mountpoint, "$GPGGA,1*00");
            Assert.StartsWith("GET /SOFIA3 HTTP/1.1\r\nHost: caster.example:2101\r\nNtrip-Version: Ntrip/2.0\r\n", v2);
            Assert.Contains("Ntrip-GGA: $GPGGA,1*00\r\n", v2);
        }

        [Fact]
        public async Task V1_icy_stream_with_gga()
        {
            var ggaSeen = new TaskCompletionSource<string>();
            await using var caster = new FakeCaster(async (req, s, ct) =>
            {
                await s.WriteAsync("ICY 200 OK\r\n\r\n"u8.ToArray(), ct);
                ggaSeen.TrySetResult(await FakeCaster.ReadLine(s, ct)); // rev 1: GGA right after the reply
                await s.WriteAsync(Corrections, ct);
                await Task.Delay(Timeout.Infinite, ct);
            });

            var (data, client, run, cts) = await StartClient(caster.Port, NtripVersion.V1, n => n >= Corrections.Length);

            Assert.Equal(Gga, await ggaSeen.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(Corrections, data.ToArray()); // the blank line after ICY is not passed on
            Assert.Equal(NtripState.Receiving, client.State);
            Assert.StartsWith("GET /SOFIA3 HTTP/1.0\r\n", caster.Requests[0]);

            cts.Cancel();
            await run;
            Assert.Equal(NtripState.Stopped, client.State);
        }

        [Fact]
        public async Task V2_chunked_stream()
        {
            await using var caster = new FakeCaster(async (req, s, ct) =>
            {
                await s.WriteAsync(
                    Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nNtrip-Version: Ntrip/2.0\r\nContent-Type: gnss/data\r\nTransfer-Encoding: chunked\r\n\r\n"),
                    ct);

                // Split the corrections into odd-sized chunks.
                for (var i = 0; i < Corrections.Length; i += 37)
                {
                    var part = Corrections.AsSpan(i, Math.Min(37, Corrections.Length - i)).ToArray();
                    await s.WriteAsync(Encoding.ASCII.GetBytes($"{part.Length:X}\r\n"), ct);
                    await s.WriteAsync(part, ct);
                    await s.WriteAsync("\r\n"u8.ToArray(), ct);
                }

                await Task.Delay(Timeout.Infinite, ct);
            });

            var (data, client, run, cts) = await StartClient(caster.Port, NtripVersion.V2, n => n >= Corrections.Length);

            Assert.Equal(Corrections, data.ToArray());
            Assert.Contains("Ntrip-GGA: " + Gga + "\r\n", caster.Requests[0]);
            cts.Cancel();
            await run;
        }

        [Fact]
        public async Task Wrong_password_fails_without_retrying()
        {
            await using var caster = new FakeCaster(async (req, s, ct) =>
                await s.WriteAsync("HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"x\"\r\n\r\n"u8.ToArray(), ct));

            var client = new NtripClient();
            var settings = new NtripSettings { Host = "127.0.0.1", Port = caster.Port, Mountpoint = "SOFIA3", SendGga = false };
            var ex = await Assert.ThrowsAsync<NtripException>(() =>
                client.RunAsync(settings, (_, _) => ValueTask.CompletedTask, () => null, CancellationToken.None));

            Assert.True(ex.IsFatal);
            Assert.Contains("парола", ex.Message);
            Assert.Equal(NtripState.Failed, client.State);
            Assert.Single(caster.Requests);
        }

        [Fact]
        public async Task Unknown_mountpoint_gets_sourcetable_and_fails()
        {
            await using var caster = new FakeCaster(async (req, s, ct) => await s.WriteAsync(Encoding.ASCII.GetBytes(Table), ct));

            var client = new NtripClient();
            var settings = new NtripSettings { Host = "127.0.0.1", Port = caster.Port, Mountpoint = "NOPE", SendGga = false };
            var ex = await Assert.ThrowsAsync<NtripException>(() =>
                client.RunAsync(settings, (_, _) => ValueTask.CompletedTask, () => null, CancellationToken.None));
            Assert.Contains("NOPE", ex.Message);

            // The same caster lists its mountpoints.
            var list = await client.GetSourcetableAsync(settings, CancellationToken.None);
            Assert.Equal(["SOFIA3", "VRS_MSM4"], list.Select(e => e.Mountpoint));
        }

        [Fact]
        public async Task Reconnects_after_the_caster_drops()
        {
            var connections = 0;
            await using var caster = new FakeCaster(async (req, s, ct) =>
            {
                var n = Interlocked.Increment(ref connections);
                await s.WriteAsync("ICY 200 OK\r\n"u8.ToArray(), ct);
                await s.WriteAsync(n == 1 ? Corrections.AsSpan(0, 30).ToArray() : Corrections.AsSpan(30).ToArray(), ct);
                if (n > 1)
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }

                // first connection: close right away
            });

            var (data, client, run, cts) = await StartClient(caster.Port, NtripVersion.V1, n => n >= Corrections.Length);

            Assert.Equal(Corrections, data.ToArray());
            Assert.Equal(1, client.Reconnects);
            cts.Cancel();
            await run;
        }

        internal static byte[] Frame(byte[] payload)
        {
            var head = new byte[] { 0xD3, (byte)(payload.Length >> 8), (byte)payload.Length };
            var body = head.Concat(payload).ToArray();
            var crc = Rtcm3Parser.Crc24Q(body);
            return [.. body, (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc];
        }

        internal static byte[] Station1006(int id, double x, double y, double z, double antenna)
        {
            var b = new Bits()
                .Add(1006, 12).Add(id, 12).Add(0, 6).Add(1, 1).Add(1, 1).Add(1, 1).Add(0, 1)
                .Add((long)Math.Round(x / 0.0001), 38).Add(0, 1).Add(0, 1)
                .Add((long)Math.Round(y / 0.0001), 38).Add(0, 2)
                .Add((long)Math.Round(z / 0.0001), 38)
                .Add((long)Math.Round(antenna / 0.0001), 16);
            return Frame(b.ToBytes());
        }

        private static byte[] Msm(int type, int length)
        {
            return Frame(new Bits().Add(type, 12).Add(0, 4).ToBytes().Concat(new byte[length - 2]).ToArray());
        }

        private static async Task<(List<byte> Data, NtripClient Client, Task Run, CancellationTokenSource Cts)> StartClient(
            int port, NtripVersion version, Func<int, bool> done)
        {
            var data = new List<byte>();
            var client = new NtripClient();
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var finished = new TaskCompletionSource();
            var settings = new NtripSettings
            {
                Host = "127.0.0.1",
                Port = port,
                Mountpoint = "SOFIA3",
                Username = "u",
                Password = "p",
                Version = version,
                GgaInterval = TimeSpan.FromMilliseconds(200),
            };
            var run = client.RunAsync(
                settings,
                (m, _) =>
                {
                    lock (data)
                    {
                        data.AddRange(m.ToArray());
                    }

                    if (done(data.Count))
                    {
                        finished.TrySetResult();
                    }

                    return ValueTask.CompletedTask;
                },
                () => Gga,
                cts.Token);
            await Task.WhenAny(finished.Task, Task.Delay(8000));
            return (data, client, run, cts);
        }

        // ---- RTCM ----

        /// <summary>Writes MSB-first bit fields, as RTCM does.</summary>
        private sealed class Bits
        {
            private readonly List<bool> bits = [];

            public Bits Add(long value, int count)
            {
                for (var i = count - 1; i >= 0; i--)
                {
                    bits.Add(((value >> i) & 1) != 0);
                }

                return this;
            }

            public byte[] ToBytes()
            {
                var bytes = new byte[(bits.Count + 7) / 8];
                for (var i = 0; i < bits.Count; i++)
                {
                    if (bits[i])
                    {
                        bytes[i / 8] |= (byte)(0x80 >> (i % 8));
                    }
                }

                return bytes;
            }
        }

        // ---- end to end against a fake caster ----

        /// <summary>A one-connection-at-a-time caster on loopback. Records requests and lines the client sends.</summary>
        private sealed class FakeCaster : IAsyncDisposable
        {
            private readonly TcpListener listener = new(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource cts = new();
            private readonly Task loop;

            public FakeCaster(Func<string, NetworkStream, CancellationToken, Task> respond)
            {
                listener.Start();
                loop = Task.Run(async () =>
                {
                    while (!cts.IsCancellationRequested)
                    {
                        TcpClient c;
                        try
                        {
                            c = await listener.AcceptTcpClientAsync(cts.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }

                        _ = Task.Run(async () =>
                        {
                            using (c)
                            {
                                var s = c.GetStream();
                                var request = await ReadHeader(s);
                                lock (Requests)
                                {
                                    Requests.Add(request);
                                }

                                try
                                {
                                    await respond(request, s, cts.Token);
                                }
                                catch (Exception)
                                {
                                    // The client closed the connection: that ends this fake caster session.
                                }
                            }
                        });
                    }
                });
            }

            public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
            public List<string> Requests { get; } = [];

            public static async Task<string> ReadLine(NetworkStream s, CancellationToken ct)
            {
                var sb = new StringBuilder();
                var one = new byte[1];
                while (await s.ReadAsync(one, ct) == 1 && one[0] != '\n')
                {
                    sb.Append((char)one[0]);
                }

                return sb.ToString().TrimEnd('\r');
            }

            public async ValueTask DisposeAsync()
            {
                cts.Cancel();
                listener.Stop();
                try
                {
                    await loop;
                }
                catch (Exception)
                {
                    // The accept loop ends with an exception when the listener stops.
                }
            }

            private static async Task<string> ReadHeader(NetworkStream s)
            {
                var sb = new StringBuilder();
                var one = new byte[1];
                while (!sb.ToString().EndsWith("\r\n\r\n"))
                {
                    if (await s.ReadAsync(one) == 0)
                    {
                        break;
                    }

                    sb.Append((char)one[0]);
                }

                return sb.ToString();
            }
        }
    }
}
