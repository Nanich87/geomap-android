using Android;
using Android.Bluetooth;
using Android.Content;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using Java.Util;

namespace GeoMap.App.Droid;

public sealed class AndroidBluetoothConnector : IBluetoothConnector
{
    // Standard Serial Port Profile UUID.
    private static readonly UUID SppUuid = UUID.FromString("00001101-0000-1000-8000-00805F9B34FB")!;

    private static BluetoothAdapter? Adapter =>
        (Platform.AppContext.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;

    public bool IsAvailable => Adapter is not null;

    public bool IsEnabled => Adapter?.IsEnabled == true;

    public async Task<bool> EnsurePermissionAsync()
    {
        var status = await Permissions.CheckStatusAsync<BluetoothConnectPermission>();
        if (status != PermissionStatus.Granted)
            status = await Permissions.RequestAsync<BluetoothConnectPermission>();

        // Optional: the foreground service notification. Without it the service still runs, just without a visible status.
        if (await Permissions.CheckStatusAsync<NotificationPermission>() == PermissionStatus.Denied)
            await Permissions.RequestAsync<NotificationPermission>();

        return status == PermissionStatus.Granted;
    }

    public IReadOnlyList<BluetoothDeviceInfo> GetPairedDevices()
    {
        var bonded = Adapter?.BondedDevices;
        if (bonded is null)
            return [];

        return bonded
            .Where(d => d.Address is not null)
            .Select(d => new BluetoothDeviceInfo(
                string.IsNullOrWhiteSpace(d.Name) ? d.Address! : d.Name!,
                d.Address!,
                d.GetUuids()?.Any(u => string.Equals(u.Uuid?.ToString(), SppUuid.ToString(), StringComparison.OrdinalIgnoreCase)) == true))
            .ToList();
    }

    public async Task<IGnssConnection> ConnectAsync(BluetoothDeviceInfo device, CancellationToken ct)
    {
        var adapter = Adapter ?? throw new InvalidOperationException("Устройството няма Bluetooth.");
        if (!adapter.IsEnabled)
            throw new InvalidOperationException("Bluetooth е изключен.");

        var remote = adapter.GetRemoteDevice(device.Address)
            ?? throw new InvalidOperationException($"Няма устройство с адрес {device.Address}.");

        // Discovery slows down RFCOMM connections a lot. On Android 12+ checking or cancelling it needs
        // BLUETOOTH_SCAN, which the app does not ask for (it never scans itself), so only do it when allowed.
        if (CanControlDiscovery() && adapter.IsDiscovering)
            adapter.CancelDiscovery();

        // Try the secure socket first. Many cheap SPP modules (HC-05/HC-06, some ESP32 bridges)
        // only accept the insecure one, so fall back to it.
        BluetoothSocket? socket = null;
        Exception? firstError = null;
        foreach (var secure in new[] { true, false })
        {
            ct.ThrowIfCancellationRequested();
            socket = secure
                ? remote.CreateRfcommSocketToServiceRecord(SppUuid)
                : remote.CreateInsecureRfcommSocketToServiceRecord(SppUuid);
            if (socket is null)
                continue;

            try
            {
                using var reg = ct.Register(() => socket.Close());
                await Task.Run(socket.Connect, ct);
                break;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                firstError ??= ex;
                socket.Close();
                socket = null;
            }
        }

        ct.ThrowIfCancellationRequested();
        if (socket is null)
            throw new IOException($"Неуспешно свързване с {device.Name}.", firstError);

        return new BluetoothGnssConnection(device.Name, socket);
    }

    private static bool CanControlDiscovery() =>
        !OperatingSystem.IsAndroidVersionAtLeast(31) ||
        Platform.AppContext.CheckSelfPermission(Manifest.Permission.BluetoothScan) == global::Android.Content.PM.Permission.Granted;

    private sealed class BluetoothGnssConnection(string name, BluetoothSocket socket) : IGnssConnection
    {
        public string Name { get; } = name;
        public Stream Input { get; } = socket.InputStream ?? throw new IOException("Няма входен поток.");
        public Stream Output { get; } = socket.OutputStream ?? throw new IOException("Няма изходен поток.");

        public ValueTask DisposeAsync()
        {
            // Closing the socket ends a blocked read on Input.
            try { socket.Close(); } catch (Java.IO.IOException) { }
            socket.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>BLUETOOTH_CONNECT is a runtime permission from Android 12 (API 31).</summary>
public sealed class BluetoothConnectPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        OperatingSystem.IsAndroidVersionAtLeast(31)
            ? [(Manifest.Permission.BluetoothConnect, true)]
            : [(Manifest.Permission.Bluetooth, false)];
}
