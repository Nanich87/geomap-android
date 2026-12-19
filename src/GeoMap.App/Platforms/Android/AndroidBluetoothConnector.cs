using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android;
using Android.Bluetooth;
using Android.Content;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;
using Java.Util;
using Microsoft.Maui.ApplicationModel;

namespace GeoMap.App.Droid
{
    /// <summary>Bluetooth Classic serial port (SPP) connections to receivers on Android.</summary>
    public sealed class AndroidBluetoothConnector : IBluetoothConnector
    {
        // Standard Serial Port Profile UUID.
        private static readonly UUID SppUuid = UUID.FromString("00001101-0000-1000-8000-00805F9B34FB")!;

        /// <inheritdoc />
        public bool IsAvailable => Adapter is not null;

        /// <inheritdoc />
        public bool IsEnabled => Adapter?.IsEnabled == true;

        private static BluetoothAdapter? Adapter =>
            (Platform.AppContext.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;

        /// <inheritdoc />
        public async Task<bool> EnsurePermissionAsync()
        {
            var status = await Permissions.CheckStatusAsync<BluetoothConnectPermission>();
            if (status != PermissionStatus.Granted)
            {
                status = await Permissions.RequestAsync<BluetoothConnectPermission>();
            }

            // Optional: the foreground service notification. Without it the service still runs, just without a visible status.
            if (await Permissions.CheckStatusAsync<NotificationPermission>() == PermissionStatus.Denied)
            {
                await Permissions.RequestAsync<NotificationPermission>();
            }

            return status == PermissionStatus.Granted;
        }

        /// <inheritdoc />
        public IReadOnlyList<BluetoothDeviceInfo> GetPairedDevices()
        {
            var bonded = Adapter?.BondedDevices;
            if (bonded is null)
            {
                return [];
            }

            return bonded
                .Where(d => d.Address is not null)
                .Select(d => new BluetoothDeviceInfo(
                    string.IsNullOrWhiteSpace(d.Name) ? d.Address! : d.Name!,
                    d.Address!,
                    d.GetUuids()?.Any(u => string.Equals(u.Uuid?.ToString(), SppUuid.ToString(), StringComparison.OrdinalIgnoreCase)) == true))
                .ToList();
        }

        /// <inheritdoc />
        public async Task<IGnssConnection> ConnectAsync(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var adapter = Adapter ?? throw new InvalidOperationException("Устройството няма Bluetooth.");
            if (!adapter.IsEnabled)
            {
                throw new InvalidOperationException("Bluetooth е изключен.");
            }

            var remote = adapter.GetRemoteDevice(device.Address)
                ?? throw new InvalidOperationException($"Няма устройство с адрес {device.Address}.");

            // Discovery slows down RFCOMM connections a lot. On Android 12+ checking or cancelling it needs
            // BLUETOOTH_SCAN, which the app does not ask for (it never scans itself), so only do it when allowed.
            if (CanControlDiscovery() && adapter.IsDiscovering)
            {
                adapter.CancelDiscovery();
            }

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
                {
                    continue;
                }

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
            {
                throw new IOException($"Неуспешно свързване с {device.Name}.", firstError);
            }

            return new BluetoothGnssConnection(device.Name, socket);
        }

        /// <summary>
        /// Whether the app may stop discovery (it slows a connection); Android 12+ needs BLUETOOTH_SCAN for that.
        /// </summary>
        private static bool CanControlDiscovery()
        {
            return !OperatingSystem.IsAndroidVersionAtLeast(31) ||
            Platform.AppContext.CheckSelfPermission(Manifest.Permission.BluetoothScan) == global::Android.Content.PM.Permission.Granted;
        }

        /// <summary>An open RFCOMM socket as a receiver connection.</summary>
        private sealed class BluetoothGnssConnection(string name, BluetoothSocket socket) : IGnssConnection
        {
            /// <inheritdoc />
            public string Name { get; } = name;

            /// <inheritdoc />
            public Stream Input { get; } = socket.InputStream ?? throw new IOException("Няма входен поток.");

            /// <inheritdoc />
            public Stream Output { get; } = socket.OutputStream ?? throw new IOException("Няма изходен поток.");

            /// <summary>Closes the socket, which also ends a blocked read.</summary>
            public ValueTask DisposeAsync()
            {
                // Closing the socket ends a blocked read on Input.
                try
                {
                    socket.Close();
                }
                catch (Java.IO.IOException)
                {
                    // The socket is already closed; it is disposed next anyway.
                }

                socket.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>BLUETOOTH_CONNECT is a runtime permission from Android 12 (API 31).</summary>
    public sealed class BluetoothConnectPermission : Permissions.BasePlatformPermission
    {
        /// <summary>BLUETOOTH_CONNECT on Android 12+, the old BLUETOOTH and BLUETOOTH_ADMIN before.</summary>
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(31)
                ? [(Manifest.Permission.BluetoothConnect, true)]
                : [(Manifest.Permission.Bluetooth, false)];
    }
}
