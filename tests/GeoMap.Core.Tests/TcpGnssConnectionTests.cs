namespace GeoMap.Core.Tests
{
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;
    using Xunit;

    public class TcpGnssConnectionTests
    {
        [Theory]
        [InlineData("192.168.1.10:9000", "192.168.1.10", 9000)]
        [InlineData("  rover.local:2101 ", "rover.local", 2101)]
        [InlineData("[fe80::1]:9000", "fe80::1", 9000)]
        public void Addresses_are_read_and_written_back(string text, string host, int port)
        {
            var endpoint = TcpEndpoint.Parse(text);
            Assert.Equal(new TcpEndpoint(host, port), endpoint);
            Assert.Equal(text.Trim(), endpoint!.ToString());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("192.168.1.10")]
        [InlineData("192.168.1.10:")]
        [InlineData(":9000")]
        [InlineData("192.168.1.10:0")]
        [InlineData("192.168.1.10:65536")]
        [InlineData("192.168.1.10:-1")]
        [InlineData("http://192.168.1.10:9000")]
        [InlineData("fe80::1")]
        [InlineData("my rover:9000")]
        public void Other_text_is_not_an_address(string? text)
        {
            Assert.Null(TcpEndpoint.Parse(text));
        }

        [Fact]
        public async Task Data_goes_both_ways_and_closing_ends_a_pending_read()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var endpoint = new TcpEndpoint("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
            var connection = await TcpGnssConnection.ConnectAsync(endpoint, CancellationToken.None);
            using var server = await listener.AcceptTcpClientAsync();
            var receiver = new GnssReceiver(connection);
            var epoch = new TaskCompletionSource<GnssSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            receiver.EpochCompleted += (_, s) => epoch.TrySetResult(s);
            var run = receiver.RunAsync(CancellationToken.None);

            var gga = NmeaWriter.Gga(DateTimeOffset.UtcNow, 42.7, 23.3, 550, 38, 8).TrimEnd() + "\r\n";
            await server.GetStream().WriteAsync(Encoding.ASCII.GetBytes(gga));
            var snapshot = await epoch.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(42.7, snapshot.Latitude!.Value, 1e-9);

            await receiver.WriteAsync(new byte[] { 0xD3, 0x00, 0x01 });
            var sent = new byte[3];
            await server.GetStream().ReadExactlyAsync(sent).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal([0xD3, 0x00, 0x01], sent);

            await connection.DisposeAsync();

            // The read ends with an error or with 0 bytes, whichever the closing socket reports first; the app handles both.
            await Record.ExceptionAsync(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(run.IsCompleted);
        }

        [Fact]
        public async Task A_refused_connection_is_explained_with_the_address()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var endpoint = new TcpEndpoint("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
            listener.Stop();

            var error = await Assert.ThrowsAsync<IOException>(() => TcpGnssConnection.ConnectAsync(endpoint, CancellationToken.None));
            Assert.Contains(endpoint.ToString(), error.Message);
            Assert.Equal(SocketError.ConnectionRefused, Assert.IsType<SocketException>(error.InnerException).SocketErrorCode);
        }
    }
}
