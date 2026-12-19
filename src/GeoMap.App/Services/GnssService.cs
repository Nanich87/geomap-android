using GeoMap.Core.Gnss;
using Microsoft.Extensions.Logging;

namespace GeoMap.App.Services;

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
}

/// <summary>
/// Owns the connection to the GNSS receiver for the whole app (registered as a singleton).
/// Events are raised on background threads; view models must switch to the main thread.
/// </summary>
public sealed class GnssService
{
    private readonly IBluetoothConnector _bluetooth;
    private readonly IBackgroundExecution _background;
    private readonly ILogger<GnssService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IGnssConnection? _connection;
    private GnssReceiver? _receiver;
    private CancellationTokenSource? _cts;

    public GnssService(IBluetoothConnector bluetooth, IBackgroundExecution background, ILogger<GnssService> logger)
    {
        _bluetooth = bluetooth;
        _background = background;
        _logger = logger;
    }

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public string? DeviceName { get; private set; }
    public string? LastError { get; private set; }
    public GnssSnapshot Snapshot => _receiver?.Current ?? GnssSnapshot.Empty;

    /// <summary>The active receiver, for the NTRIP client to send corrections through.</summary>
    public GnssReceiver? Receiver => _receiver;

    public event EventHandler? StateChanged;
    public event EventHandler<GnssSnapshot>? SnapshotUpdated;
    public event EventHandler<string>? SentenceReceived;

    public async Task ConnectAsync(BluetoothDeviceInfo device)
    {
        await _gate.WaitAsync();
        try
        {
            await DisconnectCoreAsync();

            DeviceName = device.Name;
            LastError = null;
            SetState(ConnectionState.Connecting);

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            try
            {
                _connection = await _bluetooth.ConnectAsync(device, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Bluetooth connect to {Device} failed", device.Name);
                LastError = ex.Message;
                SetState(ConnectionState.Disconnected);
                return;
            }

            var receiver = new GnssReceiver(_connection);
            receiver.EpochCompleted += (_, s) => SnapshotUpdated?.Invoke(this, s);
            receiver.SentenceReceived += (_, line) => SentenceReceived?.Invoke(this, line);
            _receiver = receiver;
            SetState(ConnectionState.Connected);
            StartBackground();

            _ = Task.Run(() => ReadLoopAsync(receiver, ct));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await DisconnectCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReadLoopAsync(GnssReceiver receiver, CancellationToken ct)
    {
        try
        {
            await receiver.RunAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Receiver stream failed");
            LastError = "Връзката с приемника прекъсна.";
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Disconnected on purpose.
        }

        // The link dropped by itself (receiver switched off, out of range): clean up.
        if (!ct.IsCancellationRequested && ReferenceEquals(receiver, _receiver))
            await DisconnectAsync();
    }

    private async Task DisconnectCoreAsync()
    {
        if (_cts is null && _connection is null)
            return;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Error closing connection");
            }
        }

        _connection = null;
        _receiver = null;
        StopBackground();
        SetState(ConnectionState.Disconnected);
    }

    private void StartBackground()
    {
        try
        {
            _background.Start();
        }
        catch (Exception ex)
        {
            // Without it the link still works while the app is on screen.
            _logger.LogWarning(ex, "Could not start the foreground service");
        }
    }

    private void StopBackground()
    {
        try
        {
            _background.Stop();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not stop the foreground service");
        }
    }

    private void SetState(ConnectionState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
