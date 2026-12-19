namespace GeoMap.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using GeoMap.Core.Gnss;
    using Xunit;

    public class ReceiverSetupTests
    {
        [Fact]
        public void Ubx_frame_checksum_matches_known_poll()
        {
            Assert.Equal("B5620A0400000E34", Hex(ReceiverSetup.Ubx(0x0A, 0x04, [])));
        }

        [Fact]
        public void ValSet_encodes_key_sizes()
        {
            // Reference computed independently: CFG-RATE-MEAS = 200 ms in RAM.
            Assert.Equal(
                "B562068A0A0000010000010021 30C800B581".Replace(" ", string.Empty),
                Hex(ReceiverSetup.ValSet(ReceiverSetup.LayerRam, [(ReceiverSetup.F9Keys.RateMeas, 200)])));
        }

        [Fact]
        public void F9_setup_sets_rate_gst_and_high_precision_on_every_port()
        {
            var step = ReceiverSetup.Build(ReceiverModel.UbloxF9, 5, save: true).Single();
            Assert.Equal(new SetupAck.Ubx(0x06, 0x8A), step.Ack);
            Assert.NotNull(step.Fallback);
            var d = step.Data;
            Assert.Equal(0x07, d[7]); // RAM | BBR | Flash
            Assert.Equal(0x03, step.Fallback!.Data[7]);

            // Payload after the 4-byte header: key/value pairs.
            var values = new Dictionary<uint, ulong>();
            var i = 6 + 4;
            while (i < d.Length - 2)
            {
                var key = BitConverter.ToUInt32(d, i);
                var size = ((key >> 28) & 7) switch { 1 or 2 => 1, 3 => 2, 4 => 4, _ => 8 };
                ulong v = 0;
                for (var k = 0; k < size; k++)
                {
                    v |= (ulong)d[i + 4 + k] << (8 * k);
                }

                values[key] = v;
                i += 4 + size;
            }

            Assert.Equal(200UL, values[ReceiverSetup.F9Keys.RateMeas]);
            Assert.Equal(1UL, values[ReceiverSetup.F9Keys.NmeaHighPrec]);
            Assert.Equal(1UL, values[ReceiverSetup.F9Keys.GstUart1]);
            Assert.Equal(1UL, values[ReceiverSetup.F9Keys.GstUart1 + 1]); // UART2
            Assert.Equal(1UL, values[0x209100d3]);                        // I2C
            Assert.Equal(1UL, values[0x209100d7]);                        // SPI
            Assert.Equal(0UL, values[0x209100cd]);                        // GLL SPI
            Assert.Equal(5UL, values[ReceiverSetup.F9Keys.GsvUart1]);     // once a second at 5 Hz
            Assert.Equal(0UL, values[ReceiverSetup.F9Keys.VtgUart1]);
            Assert.Equal(43, values.Count);

            // The checksum is right.
            byte a = 0, b = 0;
            for (var k = 2; k < d.Length - 2; k++)
            {
                a += d[k];
                b += a;
            }

            Assert.Equal((a, b), (d[^2], d[^1]));
        }

        [Fact]
        public void M8_setup_uses_current_port_cfg_msg_rate_and_save()
        {
            var steps = ReceiverSetup.Build(ReceiverModel.UbloxM8, 2, save: true);
            var gst = steps.Single(s => s.Description.StartsWith("GST"));
            Assert.Equal("B56206010300F00701", Hex(gst.Data)[..18]); // class 06 01, len 3, F0 07, rate 1
            var rate = steps.Single(s => s.Ack is SetupAck.Ubx { Id: 0x08 });
            Assert.Equal(500, BitConverter.ToUInt16(rate.Data, 6));
            Assert.Equal(new SetupAck.Ubx(0x06, 0x09), steps[^1].Ack);
            Assert.Equal(13, steps[^1].Data.Length - 8);
        }

        [Fact]
        public void Unicore_commands_and_optional_hdt()
        {
            var steps = ReceiverSetup.Build(ReceiverModel.Unicore, 5, save: true);
            Assert.Equal("GPGGA 0.2\r\n", Encoding.ASCII.GetString(steps[0].Data));
            Assert.Contains(steps, s => s.Ack == new SetupAck.UnicoreText("GPGST 0.2"));
            Assert.True(steps.Single(s => s.Description.StartsWith("HDT")).Optional);
            Assert.Equal(new SetupAck.UnicoreText("SAVECONFIG"), steps[^1].Ack);
        }

        [Theory]
        [InlineData("BT_C099-F9P_33FD", ReceiverModel.UbloxF9)]
        [InlineData("NEO-M8N BT", ReceiverModel.UbloxM8)]
        [InlineData("UM980_1234", ReceiverModel.Unicore)]
        [InlineData("HC-05", null)]
        public void Guess_model(string name, ReceiverModel? model)
        {
            Assert.Equal(model, ReceiverSetup.GuessModel(name));
        }

        [Fact]
        public void Ack_parser_finds_frames_split_between_chunks_and_mixed_with_nmea()
        {
            var p = new UbxAckParser();
            var nmea = Encoding.ASCII.GetBytes("$GNGGA,1*00\r\n");
            byte[] ack = [0xB5, 0x62, 0x05, 0x01, 0x02, 0x00, 0x06, 0x8A, 0x98, 0xC1];
            byte[] nak = ReceiverSetup.Ubx(0x05, 0x00, [0x06, 0x01]);
            Assert.Empty(p.Push([.. nmea, .. ack[..4]]));
            Assert.Equal([(0x06, 0x8A, true)], p.Push([.. ack[4..], .. nmea]).Select(x => ((int)x.Class, (int)x.Id, x.Ack)));
            Assert.Equal([(0x06, 0x01, false)], p.Push(nak).Select(x => ((int)x.Class, (int)x.Id, x.Ack)));

            // A frame with a wrong checksum is ignored.
            Assert.Empty(p.Push([0xB5, 0x62, 0x05, 0x01, 0x02, 0x00, 0x06, 0x8A, 0x00, 0x00]));
        }

        private static string Hex(byte[] b)
        {
            return Convert.ToHexString(b);
        }
    }
}
