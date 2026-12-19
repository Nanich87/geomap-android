using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GeoMap.Core.Gnss;

namespace GeoMap.App.Services
{
    /// <summary>Bluetooth Classic (SPP) access. The Android implementation is in Platforms/Android.</summary>
    public interface IBluetoothConnector
    {
        /// <summary>Whether the phone has Bluetooth.</summary>
        public bool IsAvailable { get; }

        /// <summary>Whether Bluetooth is switched on.</summary>
        public bool IsEnabled { get; }

        /// <summary>Asks for the Bluetooth permission if needed. Returns false if the user refused.</summary>
        public Task<bool> EnsurePermissionAsync();

        /// <summary>Devices paired in the system Bluetooth settings.</summary>
        public IReadOnlyList<BluetoothDeviceInfo> GetPairedDevices();

        /// <summary>Opens an SPP (RFCOMM) link to a paired device.</summary>
        public Task<IGnssConnection> ConnectAsync(BluetoothDeviceInfo device, CancellationToken ct);
    }

    /// <summary>
    /// A paired Bluetooth device; <paramref name="HasSerialPort"/> when it offers the serial port profile (SPP).
    /// </summary>
    /// <param name="HasSerialPort">The device advertised the Serial Port Profile (from Android's cached service list).</param>
    public sealed record BluetoothDeviceInfo(string Name, string Address, bool HasSerialPort = false)
    {
        /// <summary>The address and "SPP" when the device has a serial port, for the device list.</summary>
        public string Details => HasSerialPort ? $"{Address} · SPP" : Address;
    }
}
