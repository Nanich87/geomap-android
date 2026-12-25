namespace GeoMap.Core.Gnss
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Resources;

    /// <summary>A receiver on the network (Wi-Fi) that serves its data on a TCP port; the app is the client.</summary>
    public sealed class TcpGnssConnection : IGnssConnection
    {
        private const int ConnectTimeoutSeconds = 10;

        // Without these a receiver that is switched off or out of range looks silent for ever, and its last position current.
        private const int KeepAliveIdleSeconds = 5;
        private const int KeepAliveIntervalSeconds = 5;
        private const int KeepAliveRetries = 3;
        private const int LostAfterMilliseconds = 20_000;

        // Linux's IPPROTO_TCP and TCP_USER_TIMEOUT; .NET has no name for the latter.
        private const int TcpProtocol = 6;
        private const int TcpUserTimeout = 18;

        private readonly TcpClient client;

        /// <summary>Wraps a connected client.</summary>
        /// <param name="name">The receiver's name.</param>
        /// <param name="client">The connected client; the connection owns it.</param>
        private TcpGnssConnection(string name, TcpClient client)
        {
            this.client = client;
            Name = name;
            Input = client.GetStream();
        }

        /// <inheritdoc />
        public string Name { get; }

        /// <inheritdoc />
        public Stream Input { get; }

        /// <inheritdoc />
        public Stream Output => Input;

        /// <summary>Connects to a receiver, waiting at most 10 seconds.</summary>
        /// <param name="endpoint">The receiver's address.</param>
        /// <param name="ct">Cancels the connection.</param>
        /// <returns>The open connection.</returns>
        /// <exception cref="IOException">The connection failed; the message is for the user.</exception>
        public static async Task<IGnssConnection> ConnectAsync(TcpEndpoint endpoint, CancellationToken ct)
        {
            var client = new TcpClient { NoDelay = true };
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(ConnectTimeoutSeconds));
                await client.ConnectAsync(endpoint.Host, endpoint.Port, timeout.Token).ConfigureAwait(false);
                DetectLostLink(client.Client);
                return new TcpGnssConnection(endpoint.ToString(), client);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                client.Dispose();
                throw new IOException(Describe(SocketError.TimedOut, endpoint), ex);
            }
            catch (SocketException ex)
            {
                client.Dispose();
                throw new IOException(Describe(ex.SocketErrorCode, endpoint), ex);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        /// <summary>Closes the socket, which also ends a pending read.</summary>
        /// <returns>A completed task.</returns>
        public ValueTask DisposeAsync()
        {
            client.Dispose();
            return ValueTask.CompletedTask;
        }

        /// <summary>Makes reads fail about 20 seconds after the other side disappears. A receiver that is only silent stays connected.</summary>
        /// <param name="socket">The connected socket.</param>
        private static void DetectLostLink(Socket socket)
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, KeepAliveIdleSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, KeepAliveIntervalSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, KeepAliveRetries);

            // Keep-alive waits while sent data (RTCM) is not acknowledged; this limits that wait, minutes long by default.
            if (OperatingSystem.IsAndroid() || OperatingSystem.IsLinux())
            {
                socket.SetRawSocketOption(TcpProtocol, TcpUserTimeout, BitConverter.GetBytes(LostAfterMilliseconds));
            }
        }

        /// <summary>Explains a failed connection to the user.</summary>
        /// <param name="error">The socket error.</param>
        /// <param name="endpoint">The receiver's address.</param>
        /// <returns>The message.</returns>
        private static string Describe(SocketError error, TcpEndpoint endpoint)
        {
            var format = error switch
            {
                SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => CoreStrings.TcpHostNotFound,
                SocketError.ConnectionRefused => CoreStrings.TcpRefused,
                SocketError.TimedOut => CoreStrings.TcpNotResponding,
                SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.NetworkDown => CoreStrings.TcpUnreachable,
                _ => CoreStrings.TcpFailed,
            };
            return string.Format(CultureInfo.CurrentCulture, format, endpoint);
        }
    }
}
