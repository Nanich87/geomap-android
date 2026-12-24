namespace GeoMap.Presentation.Services
{
    using System.Globalization;
    using GeoMap.Core.Usb;

    /// <summary>A USB serial device plugged into the phone (OTG): a receiver or a cable to one.</summary>
    /// <param name="Name">The product name, or the chip's name when the device gives none.</param>
    /// <param name="DeviceName">The system's name for the device, which finds it again.</param>
    /// <param name="VendorId">The USB vendor ID.</param>
    /// <param name="ProductId">The USB product ID.</param>
    /// <param name="Chip">The USB-to-serial chip.</param>
    public sealed record UsbDeviceInfo(string Name, string DeviceName, int VendorId, int ProductId, UsbSerialChip Chip)
    {
        /// <summary>Whether the serial line's speed must be chosen: native USB (CDC) receivers do not care.</summary>
        public bool NeedsBaudRate => Chip != UsbSerialChip.CdcAcm;

        /// <summary>The chip and the IDs, for the device list.</summary>
        public string Details => string.Create(CultureInfo.InvariantCulture, $"USB · {UsbSerialChips.DisplayName(Chip)} · {VendorId:X4}:{ProductId:X4}");
    }
}
