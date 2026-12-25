namespace GeoMap.Presentation.Services
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Owns the connection to the GNSS receiver for the whole app (registered as a singleton).
    /// Events are raised on background threads; view models must switch to the main thread.
    /// </summary>
    public sealed class GnssService
    {
        private readonly IBluetoothConnector bluetooth;
        private readonly IBuiltInGnss builtIn;
        private readonly IBackgroundExecution background;
        private readonly GeoidService geoid;
        private readonly ILogger<GnssService> logger;
        private readonly SemaphoreSlim gate = new(1, 1);

        private IGnssConnection? connection;
        private GnssReceiver? receiver;
        private CancellationTokenSource? cts;

        /// <summary>Creates the service; it connects only when asked.</summary>
        /// <param name="bluetooth">The Bluetooth access.</param>
        /// <param name="builtIn">The phone's own GNSS chip.</param>
        /// <param name="background">Keeps the app running in the background while connected.</param>
        /// <param name="geoid">The geoid model that gives the heights, when one is in use.</param>
        /// <param name="logger">The log.</param>
        public GnssService(IBluetoothConnector bluetooth, IBuiltInGnss builtIn, IBackgroundExecution background, GeoidService geoid, ILogger<GnssService> logger)
        {
            this.geoid = geoid;
            this.bluetooth = bluetooth;
            this.builtIn = builtIn;
            this.background = background;
            this.logger = logger;
        }

        /// <summary>Raised when the link state changes, on a background thread.</summary>
        public event EventHandler? StateChanged;

        /// <summary>Raised once per epoch with the receiver's state, heights from the geoid model when one is in use, on a background thread.</summary>
        public event EventHandler<GnssSnapshot>? SnapshotUpdated;

        /// <summary>Raised for every valid NMEA line, on a background thread.</summary>
        public event EventHandler<string>? SentenceReceived;

        /// <summary>The link state.</summary>
        public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

        /// <summary>The name of the connected (or last) receiver.</summary>
        public string? DeviceName { get; private set; }

        /// <summary>Whether the position comes from the phone's own GNSS chip: no RTK, and nothing can be sent to it.</summary>
        public bool IsBuiltIn { get; private set; }

        /// <summary>Why the last connection failed or dropped, for the user.</summary>
        public string? LastError { get; private set; }

        /// <summary>The receiver's latest state; empty when not connected.</summary>
        public GnssSnapshot Snapshot => receiver is null ? GnssSnapshot.Empty : geoid.Apply(receiver.Current);

        /// <summary>The active receiver, for the NTRIP client to send corrections through.</summary>
        public GnssReceiver? Receiver => receiver;

        /// <summary>Connects to a paired receiver, closing any other link first, and starts reading.</summary>
        /// <param name="device">The receiver.</param>
        /// <returns>A task that completes when connected or failed.</returns>
        public Task ConnectAsync(BluetoothDeviceInfo device)
        {
            return ConnectCoreAsync(device.Name, false, ct => bluetooth.ConnectAsync(device, ct));
        }

        /// <summary>Connects to another kind of receiver (e.g. on USB or TCP), closing any other link first, and starts reading.</summary>
        /// <param name="name">The receiver's name, for the user.</param>
        /// <param name="open">Opens the connection.</param>
        /// <returns>A task that completes when connected or failed.</returns>
        public Task ConnectAsync(string name, Func<CancellationToken, Task<IGnssConnection>> open)
        {
            return ConnectCoreAsync(name, false, open);
        }

        /// <summary>Starts the phone's own GNSS chip as the receiver, closing any other link first.</summary>
        /// <returns>A task that completes when started or failed.</returns>
        public Task ConnectBuiltInAsync()
        {
            return ConnectCoreAsync(Strings.BuiltInGps, true, builtIn.OpenAsync);
        }

        /// <summary>Closes the link to the receiver.</summary>
        public async Task DisconnectAsync()
        {
            await gate.WaitAsync();
            try
            {
                await DisconnectCoreAsync();
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>Opens a link, closing any other first, and starts reading.</summary>
        /// <param name="name">The receiver's name, for the user.</param>
        /// <param name="isBuiltIn">Whether it is the phone's own chip.</param>
        /// <param name="open">Opens the connection.</param>
        /// <returns>A task that completes when connected or failed.</returns>
        private async Task ConnectCoreAsync(string name, bool isBuiltIn, Func<CancellationToken, Task<IGnssConnection>> open)
        {
            await gate.WaitAsync();
            try
            {
                await DisconnectCoreAsync();

                DeviceName = name;
                IsBuiltIn = isBuiltIn;
                LastError = null;
                SetState(ConnectionState.Connecting);

                cts = new CancellationTokenSource();
                var ct = cts.Token;

                try
                {
                    connection = await open(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Connect to {Device} failed", name);
                    LastError = ex.Message;
                    SetState(ConnectionState.Disconnected);
                    return;
                }

                var receiver = new GnssReceiver(connection);
                receiver.EpochCompleted += (_, s) => SnapshotUpdated?.Invoke(this, geoid.Apply(s));
                receiver.SentenceReceived += (_, line) => SentenceReceived?.Invoke(this, line);
                this.receiver = receiver;
                SetState(ConnectionState.Connected);
                StartBackground(isBuiltIn);

                _ = Task.Run(() => ReadLoopAsync(receiver, ct));
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>Reads from the receiver until the link ends, then reports the disconnect.</summary>
        /// <param name="receiver">The connected receiver.</param>
        /// <param name="ct">Stops the reading.</param>
        private async Task ReadLoopAsync(GnssReceiver receiver, CancellationToken ct)
        {
            try
            {
                await receiver.RunAsync(ct);
                if (!ct.IsCancellationRequested)
                {
                    // The other side closed the stream.
                    LastError = Strings.ReceiverConnectionLost;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Receiver stream failed");
                LastError = Strings.ReceiverConnectionLost;
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                // Disconnected on purpose.
            }

            // The link dropped by itself (receiver switched off, out of range): clean up.
            if (!ct.IsCancellationRequested && ReferenceEquals(receiver, this.receiver))
            {
                await DisconnectAsync();
            }
        }

        /// <summary>Stops reading and closes the connection; the caller holds the gate.</summary>
        private async Task DisconnectCoreAsync()
        {
            if (cts is null && connection is null)
            {
                return;
            }

            cts?.Cancel();
            cts?.Dispose();
            cts = null;

            if (connection is not null)
            {
                try
                {
                    await connection.DisposeAsync();
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Error closing connection");
                }
            }

            connection = null;
            receiver = null;
            StopBackground();
            SetState(ConnectionState.Disconnected);
        }

        /// <summary>Starts the foreground service that keeps the link alive with the screen off.</summary>
        /// <param name="usesLocation">Whether the position comes from the phone's own chip.</param>
        private void StartBackground(bool usesLocation)
        {
            try
            {
                background.Start(usesLocation);
            }
            catch (Exception ex)
            {
                // Without it the link still works while the app is on screen.
                logger.LogWarning(ex, "Could not start the foreground service");
            }
        }

        /// <summary>Stops the foreground service.</summary>
        private void StopBackground()
        {
            try
            {
                background.Stop();
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not stop the foreground service");
            }
        }

        /// <summary>Changes the state and raises <see cref="StateChanged"/>.</summary>
        /// <param name="state">The new state.</param>
        private void SetState(ConnectionState state)
        {
            State = state;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
