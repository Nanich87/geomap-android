namespace GeoMap.Core.Usb
{
    /// <summary>The USB-to-serial chip of a receiver or its cable; each needs its own setup of the serial line.</summary>
    public enum UsbSerialChip
    {
        /// <summary>The standard USB serial class (CDC-ACM): u-blox and Unicore native USB, WCH CH9102.</summary>
        CdcAcm,

        /// <summary>Prolific PL2303 and its newer G variants.</summary>
        Prolific,

        /// <summary>Silicon Labs CP210x.</summary>
        SiliconLabs,

        /// <summary>WCH CH340 and CH341.</summary>
        Ch34x,

        /// <summary>FTDI FT232 and its relatives.</summary>
        Ftdi,
    }
}
