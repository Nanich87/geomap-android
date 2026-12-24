namespace GeoMap.Core.Tests
{
    using GeoMap.Core.Usb;
    using Xunit;

    public class UsbSerialTests
    {
        [Theory]
        [InlineData(0x067B, false, UsbSerialChip.Prolific)]
        [InlineData(0x10C4, false, UsbSerialChip.SiliconLabs)]
        [InlineData(0x1A86, false, UsbSerialChip.Ch34x)]
        [InlineData(0x0403, false, UsbSerialChip.Ftdi)]

        // u-blox native USB, and WCH's CH9102, which is a CDC device.
        [InlineData(0x1546, true, UsbSerialChip.CdcAcm)]
        [InlineData(0x1A86, true, UsbSerialChip.CdcAcm)]
        public void Chips_are_recognised(int vendor, bool cdc, UsbSerialChip expected)
        {
            Assert.Equal(expected, UsbSerialChips.Identify(vendor, cdc));
        }

        [Fact]
        public void Other_devices_are_not_serial_ports()
        {
            // A USB stick or a keyboard.
            Assert.Null(UsbSerialChips.Identify(0x0781, false));
        }

        [Theory]
        [InlineData(0x00, 0x40, 0x110, 0x300, true, ProlificType.Hx)]
        [InlineData(0x02, 0x40, 0x110, 0x300, true, ProlificType.Legacy)]
        [InlineData(0x00, 0x08, 0x110, 0x300, true, ProlificType.Legacy)]
        [InlineData(0x00, 0x40, 0x200, 0x300, true, ProlificType.Hx)]
        [InlineData(0x00, 0x40, 0x200, 0x300, false, ProlificType.Hxn)]
        [InlineData(0x00, 0x40, 0x200, 0x400, true, ProlificType.Hxn)]
        [InlineData(0x00, 0x40, 0x200, 0x605, true, ProlificType.Hxn)]
        [InlineData(0x00, 0x40, 0x200, 0x500, true, ProlificType.Hx)]
        public void Prolific_generations_follow_the_descriptor(int deviceClass, int maxPacket, int bcdUsb, int bcdDevice, bool answers, ProlificType expected)
        {
            Assert.Equal(expected, UsbSerialChips.DetectProlific(deviceClass, maxPacket, bcdUsb, bcdDevice, () => answers));
        }

        [Fact]
        public void Line_coding_is_the_rate_then_8N1()
        {
            Assert.Equal([0x00, 0xC2, 0x01, 0x00, 0, 0, 8], UsbSerialBaud.LineCoding(115200));
            Assert.Equal([0x00, 0x96, 0x00, 0x00], UsbSerialBaud.SiliconLabs(38400));
        }

        [Theory]

        // The values of FTDI's application note AN232B-05 for the 3 MHz base.
        [InlineData(9600, 0x4138, 0)]
        [InlineData(38400, 0xC04E, 0)]
        [InlineData(115200, 0x001A, 0)]
        [InlineData(230400, 0x000D, 0)]
        [InlineData(921600, 0x8003, 0)]
        public void Ftdi_divisors(int baud, int value, int index)
        {
            Assert.Equal((value, index), UsbSerialBaud.Ftdi(baud, hiSpeed: false));
        }

        [Fact]
        public void Ftdi_hi_speed_divisors_use_the_12_MHz_base()
        {
            // 12 MHz / 115200 = 104.17 → 104 + 1/8; bit 17 selects the fast clock.
            var (value, index) = UsbSerialBaud.Ftdi(115200, hiSpeed: true);
            Assert.Equal(104 | (3 << 14), value);
            Assert.Equal(2, index);
        }

        [Theory]
        [InlineData(115200, 0xCC83, 0x08)]
        [InlineData(9600, 0xB282, 0x0C)]
        [InlineData(921600, 0xF387, 0x00)]
        public void Ch34x_registers(int baud, int r1312, int r0f2c)
        {
            Assert.Equal((r1312, r0f2c), UsbSerialBaud.Ch34x(baud));
        }
    }
}
