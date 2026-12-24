namespace GeoMap.Core.Usb
{
    using System;

    /// <summary>How the chips are told the serial line's speed: 8 data bits, no parity, 1 stop bit.</summary>
    public static class UsbSerialBaud
    {
        /// <summary>The baud rates offered for receivers, the most common first in practice: 115200 and 38400.</summary>
        public static readonly int[] Common = [9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600];

        /// <summary>
        /// The 7-byte line coding of CDC-ACM and PL2303 (SET_LINE_CODING): the rate, then 1 stop bit, no parity, 8 bits.
        /// </summary>
        /// <param name="baud">The baud rate.</param>
        /// <returns>The bytes to send.</returns>
        public static byte[] LineCoding(int baud)
        {
            return [(byte)baud, (byte)(baud >> 8), (byte)(baud >> 16), (byte)(baud >> 24), 0, 0, 8];
        }

        /// <summary>The CP210x rate (SET_BAUDRATE): the rate itself, little-endian.</summary>
        /// <param name="baud">The baud rate.</param>
        /// <returns>The bytes to send.</returns>
        public static byte[] SiliconLabs(int baud)
        {
            return [(byte)baud, (byte)(baud >> 8), (byte)(baud >> 16), (byte)(baud >> 24)];
        }

        /// <summary>The CH340/CH341 prescaler and divisor registers for a rate.</summary>
        /// <param name="baud">The baud rate.</param>
        /// <returns>The values to write to registers 0x1312 and 0x0F2C.</returns>
        public static (int Register1312, int Register0F2C) Ch34x(int baud)
        {
            long factor;
            long divisor;
            if (baud == 921600)
            {
                divisor = 7;
                factor = 0xF300;
            }
            else
            {
                const long BaseFactor = 1532620800;
                factor = BaseFactor / baud;
                divisor = 3;
                while (factor > 0xFFF0 && divisor > 0)
                {
                    factor >>= 3;
                    divisor--;
                }

                if (factor > 0xFFF0)
                {
                    throw new ArgumentOutOfRangeException(nameof(baud), baud, null);
                }

                factor = 0x10000 - factor;
            }

            // Bit 7: send each byte at once instead of waiting for the buffer to fill.
            divisor |= 0x80;
            return ((int)((factor & 0xFF00) | divisor), (int)(factor & 0xFF));
        }

        /// <summary>
        /// The FTDI divisor (SIO_SET_BAUD_RATE) as the Linux driver computes it: a 3 MHz base on full-speed chips, 12 MHz
        /// on the hi-speed ones (FT2232H, FT4232H, FT232H).
        /// </summary>
        /// <param name="baud">The baud rate.</param>
        /// <param name="hiSpeed">Whether the chip is a hi-speed one.</param>
        /// <returns>The request's value and the upper bits that go into its index.</returns>
        public static (int Value, int Index) Ftdi(int baud, bool hiSpeed)
        {
            int[] fraction = [0, 3, 2, 4, 1, 5, 6, 7];
            long divisor;
            if (hiSpeed && baud >= 1200)
            {
                // 120 MHz / 10, in eighths.
                var d3 = ((8L * 120_000_000) + (5L * baud)) / (10L * baud);
                divisor = (d3 >> 3) | ((long)fraction[d3 & 7] << 14);
                if (divisor == 1)
                {
                    divisor = 0;
                }
                else if (divisor == 0x4001)
                {
                    divisor = 1;
                }

                divisor |= 0x20000;
            }
            else
            {
                // 48 MHz / 16, in eighths.
                var d3 = (48_000_000L + baud) / (2L * baud);
                divisor = (d3 >> 3) | ((long)fraction[d3 & 7] << 14);
                if (divisor == 1)
                {
                    divisor = 0;
                }
                else if (divisor == 0x4001)
                {
                    divisor = 1;
                }
            }

            return ((int)(divisor & 0xFFFF), (int)(divisor >> 16));
        }
    }
}
