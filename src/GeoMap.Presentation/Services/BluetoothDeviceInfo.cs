namespace GeoMap.Presentation.Services
{
    /// <summary>
    /// A paired Bluetooth device; <paramref name="HasSerialPort"/> when it offers the serial port profile (SPP).
    /// </summary>
    /// <param name="HasSerialPort">The device advertised the Serial Port Profile (from Android's cached service list).</param>
    /// <param name="Name">The device's name.</param>
    /// <param name="Address">The device's MAC address.</param>
    public sealed record BluetoothDeviceInfo(string Name, string Address, bool HasSerialPort = false)
    {
        /// <summary>The address and "SPP" when the device has a serial port, for the device list.</summary>
        public string Details => HasSerialPort ? $"{Address} · SPP" : Address;
    }
}
