namespace GeoMap.Presentation.Services
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;

    /// <summary>Receivers on a USB cable (USB host / OTG). The Android implementation is in Platforms/Android.</summary>
    public interface IUsbSerial
    {
        /// <summary>Whether the phone can be a USB host.</summary>
        public bool IsAvailable { get; }

        /// <summary>The plugged-in USB serial devices the app can drive.</summary>
        /// <returns>The devices.</returns>
        public IReadOnlyList<UsbDeviceInfo> GetDevices();

        /// <summary>Asks the user to let the app use the device, if it may not yet. Returns false if refused.</summary>
        /// <param name="device">The device.</param>
        /// <returns>True when the app may open the device.</returns>
        public Task<bool> EnsurePermissionAsync(UsbDeviceInfo device);

        /// <summary>Opens the device and sets up its serial line: the baud rate, 8 data bits, no parity, 1 stop bit.</summary>
        /// <param name="device">The device.</param>
        /// <param name="baudRate">The baud rate; native USB (CDC) receivers ignore it.</param>
        /// <param name="ct">Cancels the opening.</param>
        /// <returns>The open connection.</returns>
        public Task<IGnssConnection> ConnectAsync(UsbDeviceInfo device, int baudRate, CancellationToken ct);
    }
}
