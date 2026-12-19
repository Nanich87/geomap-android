namespace GeoMap.Presentation.Services
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;

    /// <summary>Bluetooth Classic (SPP) access. The Android implementation is in Platforms/Android.</summary>
    public interface IBluetoothConnector
    {
        /// <summary>Whether the phone has Bluetooth.</summary>
        public bool IsAvailable { get; }

        /// <summary>Whether Bluetooth is switched on.</summary>
        public bool IsEnabled { get; }

        /// <summary>Asks for the Bluetooth permission if needed. Returns false if the user refused.</summary>
        /// <returns>True when the app may use Bluetooth.</returns>
        public Task<bool> EnsurePermissionAsync();

        /// <summary>Devices paired in the system Bluetooth settings.</summary>
        /// <returns>The paired devices.</returns>
        public IReadOnlyList<BluetoothDeviceInfo> GetPairedDevices();

        /// <summary>Opens an SPP (RFCOMM) link to a paired device.</summary>
        /// <param name="device">The device.</param>
        /// <param name="ct">Cancels the connection.</param>
        /// <returns>The open connection.</returns>
        public Task<IGnssConnection> ConnectAsync(BluetoothDeviceInfo device, CancellationToken ct);
    }
}
