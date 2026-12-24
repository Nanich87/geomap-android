namespace GeoMap.Core.Usb
{
    using System;

    /// <summary>Recognising the USB-to-serial chip of a device and the PL2303 generation.</summary>
    public static class UsbSerialChips
    {
        /// <summary>The USB vendor ID of Prolific.</summary>
        public const int ProlificVendor = 0x067B;

        /// <summary>The USB vendor ID of Silicon Labs.</summary>
        public const int SiliconLabsVendor = 0x10C4;

        /// <summary>The USB vendor ID of WCH (QinHeng).</summary>
        public const int WchVendor = 0x1A86;

        /// <summary>The USB vendor ID of FTDI.</summary>
        public const int FtdiVendor = 0x0403;

        /// <summary>The chip of a USB device; null when it is not a serial port the app can drive.</summary>
        /// <param name="vendorId">The USB vendor ID.</param>
        /// <param name="hasCdcInterface">Whether the device has a CDC communication or data interface.</param>
        /// <returns>The chip, or null.</returns>
        public static UsbSerialChip? Identify(int vendorId, bool hasCdcInterface)
        {
            // The standard class first: it covers native USB receivers and WCH's CH9102, whatever the vendor.
            if (hasCdcInterface)
            {
                return UsbSerialChip.CdcAcm;
            }

            return vendorId switch
            {
                ProlificVendor => UsbSerialChip.Prolific,
                SiliconLabsVendor => UsbSerialChip.SiliconLabs,
                WchVendor => UsbSerialChip.Ch34x,
                FtdiVendor => UsbSerialChip.Ftdi,
                _ => null,
            };
        }

        /// <summary>The chip's name for the device list.</summary>
        /// <param name="chip">The chip.</param>
        /// <returns>The name, e.g. "Prolific PL2303".</returns>
        public static string DisplayName(UsbSerialChip chip)
        {
            return chip switch
            {
                UsbSerialChip.CdcAcm => "USB CDC",
                UsbSerialChip.Prolific => "Prolific PL2303",
                UsbSerialChip.SiliconLabs => "Silicon Labs CP210x",
                UsbSerialChip.Ch34x => "WCH CH340/CH341",
                UsbSerialChip.Ftdi => "FTDI",
                _ => throw new ArgumentOutOfRangeException(nameof(chip), chip, null),
            };
        }

        /// <summary>
        /// The PL2303 generation from its device descriptor, as the Linux driver tells them apart. TA and TB share the
        /// versions of G chips and are told apart by whether they answer the old status request.
        /// </summary>
        /// <param name="deviceClass">bDeviceClass.</param>
        /// <param name="maxPacketSize0">bMaxPacketSize0.</param>
        /// <param name="bcdUsb">bcdUSB, e.g. 0x0200.</param>
        /// <param name="bcdDevice">bcdDevice, e.g. 0x0300.</param>
        /// <param name="answersHxStatus">Whether the chip answers the vendor read of 0x8080; asked only when it matters.</param>
        /// <returns>The generation.</returns>
        public static ProlificType DetectProlific(int deviceClass, int maxPacketSize0, int bcdUsb, int bcdDevice, Func<bool> answersHxStatus)
        {
            if (deviceClass == 0x02 || maxPacketSize0 != 0x40)
            {
                return ProlificType.Legacy;
            }

            if (bcdUsb != 0x200)
            {
                return ProlificType.Hx;
            }

            switch (bcdDevice)
            {
                case 0x300:
                case 0x500:
                {
                    return answersHxStatus() ? ProlificType.Hx : ProlificType.Hxn;
                }

                case 0x100:
                case 0x105:
                case 0x305:
                case 0x400:
                case 0x405:
                case 0x505:
                case 0x600:
                case 0x605:
                case 0x700:
                case 0x705:
                {
                    return ProlificType.Hxn;
                }

                default:
                {
                    return ProlificType.Hx;
                }
            }
        }
    }
}
