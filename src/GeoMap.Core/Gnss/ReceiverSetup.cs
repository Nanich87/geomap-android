namespace GeoMap.Core.Gnss
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using GeoMap.Core.Resources;

    /// <summary>
    /// Commands that make a receiver output what GeoMap reads: GGA, RMC and GST every epoch (GST gives the accuracy),
    /// GSA and GSV once a second, nothing else; the chosen rate; high-precision NMEA (u-blox F9). With
    /// <c>save</c> the settings survive a power cycle. The serial baud rate is never touched: the Bluetooth module
    /// expects the one it has.
    /// </summary>
    public static class ReceiverSetup
    {
        public const byte LayerRam = 0x01, LayerBbr = 0x02, LayerFlash = 0x04;

        /// <summary>The line end Unicore commands need, whatever the platform.</summary>
        private const string CrLf = "\r\n";

        /// <summary>The position rates (Hz) a receiver family supports.</summary>
        /// <param name="model">The receiver family.</param>
        /// <returns>The rates, lowest first.</returns>
        public static IReadOnlyList<double> Rates(ReceiverModel model)
        {
            return model switch
            {
                ReceiverModel.UbloxM8 => [1, 2, 5],
                _ => [1, 2, 5, 10],
            };
        }

        /// <summary>
        /// The commands that set up a receiver for GeoMap at <paramref name="rateHz"/>; with <paramref name="save"/>
        /// they survive a power cycle.
        /// </summary>
        /// <param name="model">The receiver family.</param>
        /// <param name="rateHz">The position rate.</param>
        /// <param name="save">Whether to save the settings in the receiver's memory.</param>
        /// <returns>The steps to send in order.</returns>
        public static IReadOnlyList<SetupStep> Build(ReceiverModel model, double rateHz, bool save)
        {
            return model switch
            {
                ReceiverModel.UbloxF9 => [F9(rateHz, save)],
                ReceiverModel.UbloxM8 => M8(rateHz, save),
                _ => Unicore(rateHz, save),
            };
        }

        /// <summary>UBX-CFG-VALSET. The value size comes from bits 28–30 of the key.</summary>
        /// <param name="layers">Where to store the values: RAM, BBR and/or flash.</param>
        /// <param name="items">The keys and values.</param>
        /// <returns>The message payload.</returns>
        public static byte[] ValSet(byte layers, IReadOnlyList<(uint Key, ulong Value)> items)
        {
            var payload = new List<byte> { 0x00, layers, 0x00, 0x00 };
            Span<byte> buf = stackalloc byte[8];
            foreach (var (key, value) in items)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(buf, key);
                payload.AddRange(buf[..4].ToArray());
                var size = ((key >> 28) & 0x7) switch { 1 or 2 => 1, 3 => 2, 4 => 4, 5 => 8, _ => throw new ArgumentException($"key 0x{key:x8}") };
                BinaryPrimitives.WriteUInt64LittleEndian(buf, value);
                payload.AddRange(buf[..size].ToArray());
            }

            return Ubx(0x06, 0x8A, payload.ToArray());
        }

        /// <summary>A UBX frame: sync, class, id, length, payload, Fletcher-8 checksum.</summary>
        /// <param name="cls">The message class.</param>
        /// <param name="id">The message ID.</param>
        /// <param name="payload">The payload.</param>
        /// <returns>The frame.</returns>
        public static byte[] Ubx(byte cls, byte id, ReadOnlySpan<byte> payload)
        {
            var frame = new byte[payload.Length + 8];
            frame[0] = 0xB5;
            frame[1] = 0x62;
            frame[2] = cls;
            frame[3] = id;
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), (ushort)payload.Length);
            payload.CopyTo(frame.AsSpan(6));
            byte a = 0, b = 0;
            for (var i = 2; i < frame.Length - 2; i++)
            {
                a += frame[i];
                b += a;
            }

            frame[^2] = a;
            frame[^1] = b;
            return frame;
        }

        /// <summary>Guesses the model from the Bluetooth name ("BT_C099-F9P_33FD", "UM980…").</summary>
        /// <param name="deviceName">The Bluetooth name, if known.</param>
        /// <returns>The model, or null when the name does not tell.</returns>
        public static ReceiverModel? GuessModel(string? deviceName)
        {
            var n = deviceName?.ToUpperInvariant() ?? string.Empty;
            if (n.Contains("F9P") || n.Contains("C099") || n.Contains("F9R") || n.Contains("ZED"))
            {
                return ReceiverModel.UbloxF9;
            }

            if (n.Contains("M8"))
            {
                return ReceiverModel.UbloxM8;
            }

            if (n.Contains("UM98") || n.Contains("UNICORE") || n.Contains("UM96"))
            {
                return ReceiverModel.Unicore;
            }

            return null;
        }

        /// <summary>Navigation epochs per second, at least 1: GSA/GSV are sent once every that many epochs.</summary>
        /// <param name="rateHz">The position rate.</param>
        /// <returns>The number of epochs per second.</returns>
        private static byte PerSecond(double rateHz)
        {
            return (byte)Math.Max(1, Math.Round(rateHz));
        }

        /// <summary>
        /// u-blox F9: one CFG-VALSET with the rate, the NMEA messages and high precision NMEA. The messages are set on
        /// every port: which port the Bluetooth module sits on differs between boards (on a C099-F9P it is not UART1),
        /// and the factory default has NMEA on all of them.
        /// </summary>
        /// <param name="rateHz">The position rate.</param>
        /// <param name="save">Whether to store the values in flash too.</param>
        /// <returns>The step.</returns>
        private static SetupStep F9(double rateHz, bool save)
        {
            var n = PerSecond(rateHz);
            var keys = new List<(uint Key, ulong Value)>
            {
                (F9Keys.RateMeas, (ulong)Math.Round(1000 / rateHz)),
                (F9Keys.RateNav, 1),
                (F9Keys.NmeaHighPrec, 1),
            };
            foreach (var (key, value) in new (uint, ulong)[]
                     {
                         (F9Keys.GgaUart1, 1), (F9Keys.RmcUart1, 1), (F9Keys.GstUart1, 1),
                         (F9Keys.GsaUart1, n), (F9Keys.GsvUart1, n),
                         (F9Keys.VtgUart1, 0), (F9Keys.GllUart1, 0), (F9Keys.ZdaUart1, 0),
                     })
            {
                foreach (var offset in F9Keys.PortOffsets)
                {
                    keys.Add(((uint)(key + offset), value));
                }
            }

            var rate = $"{rateHz.ToString("0.#", CultureInfo.InvariantCulture)} Hz";
            var ram = new SetupStep(
                string.Format(CultureInfo.CurrentCulture, CoreStrings.UbloxSetupPermanent, rate),
                ValSet(LayerRam | LayerBbr, keys),
                new SetupAck.Ubx(0x06, 0x8A));
            if (!save)
            {
                return new SetupStep(
                    string.Format(CultureInfo.CurrentCulture, CoreStrings.UbloxSetupSession, rate),
                    ValSet(LayerRam, keys),
                    new SetupAck.Ubx(0x06, 0x8A));
            }

            // Not every board accepts the flash layer; then the settings at least survive in battery-backed RAM.
            return new SetupStep(
                string.Format(CultureInfo.CurrentCulture, CoreStrings.UbloxSetupFlash, rate),
                ValSet(LayerRam | LayerBbr | LayerFlash, keys),
                new SetupAck.Ubx(0x06, 0x8A),
                Fallback: ram);
        }

        /// <summary>
        /// u-blox M8: CFG-MSG per message (for the port the command arrives on), CFG-RATE and optionally CFG-CFG.
        /// </summary>
        /// <param name="rateHz">The position rate.</param>
        /// <param name="save">Whether to save the configuration.</param>
        /// <returns>The steps.</returns>
        private static List<SetupStep> M8(double rateHz, bool save)
        {
            var n = PerSecond(rateHz);
            var steps = new List<SetupStep>();
            foreach (var (name, id, rate) in new (string, byte, byte)[]
                     {
                         ("GGA", 0x00, 1), ("RMC", 0x04, 1), ("GST", 0x07, 1), ("GSA", 0x02, n), ("GSV", 0x03, n),
                         ("VTG", 0x05, 0), ("GLL", 0x01, 0), ("ZDA", 0x08, 0),
                     })
            {
                steps.Add(new SetupStep(
                    rate == 0 ? string.Format(CultureInfo.CurrentCulture, CoreStrings.MessageOff, name) : string.Format(CultureInfo.CurrentCulture, CoreStrings.MessageEvery, name, (rate == 1 ? CoreStrings.Epoch : string.Format(CultureInfo.CurrentCulture, CoreStrings.EpochCount, rate))),
                    Ubx(0x06, 0x01, [0xF0, id, rate]),
                    new SetupAck.Ubx(0x06, 0x01)));
            }

            var meas = (ushort)Math.Round(1000 / rateHz);
            var cfgRate = new byte[6];
            BinaryPrimitives.WriteUInt16LittleEndian(cfgRate, meas);
            BinaryPrimitives.WriteUInt16LittleEndian(cfgRate.AsSpan(2), 1); // navRate
            BinaryPrimitives.WriteUInt16LittleEndian(cfgRate.AsSpan(4), 1); // GPS time
            steps.Add(new SetupStep(string.Format(CultureInfo.CurrentCulture, CoreStrings.RateHz, rateHz.ToString("0.#", CultureInfo.InvariantCulture)), Ubx(0x06, 0x08, cfgRate), new SetupAck.Ubx(0x06, 0x08)));

            if (save)
            {
                var cfg = new byte[13];
                BinaryPrimitives.WriteUInt32LittleEndian(cfg.AsSpan(4), 0x00001F1F); // saveMask: all sections
                cfg[12] = 0x17;                                                       // BBR, Flash, EEPROM, SPI flash
                steps.Add(new SetupStep(CoreStrings.SaveToReceiverMemory, Ubx(0x06, 0x09, cfg), new SetupAck.Ubx(0x06, 0x09)));
            }

            return steps;
        }

        /// <summary>Unicore UM98x: one text command per log, and SAVECONFIG.</summary>
        /// <param name="rateHz">The position rate.</param>
        /// <param name="save">Whether to save the configuration.</param>
        /// <returns>The steps.</returns>
        private static List<SetupStep> Unicore(double rateHz, bool save)
        {
            var period = (1 / rateHz).ToString("0.###", CultureInfo.InvariantCulture);
            var steps = new List<SetupStep>();

            steps.Add(UnicoreCommand($"GPGGA {period}", string.Format(CultureInfo.CurrentCulture, CoreStrings.GgaEvery, period)));
            steps.Add(UnicoreCommand($"GPRMC {period}", string.Format(CultureInfo.CurrentCulture, CoreStrings.RmcEvery, period)));
            steps.Add(UnicoreCommand($"GPGST {period}", string.Format(CultureInfo.CurrentCulture, CoreStrings.GstEvery, period)));
            steps.Add(UnicoreCommand("GPGSA 1", CoreStrings.GsaEverySecond));
            steps.Add(UnicoreCommand("GPGSV 1", CoreStrings.GsvEverySecond));
            steps.Add(UnicoreCommand($"GPHDT {period}", CoreStrings.HdtStep, optional: true));
            if (save)
            {
                steps.Add(UnicoreCommand("SAVECONFIG", CoreStrings.SaveToReceiverMemory));
            }

            return steps;
        }

        /// <summary>One Unicore text command as a setup step, which waits for the receiver's response to that command.</summary>
        /// <param name="command">The command, e.g. "GPGGA 0.2".</param>
        /// <param name="description">What the step does, for the user.</param>
        /// <param name="optional">Whether a receiver may reject it without the setup failing (e.g. HDT on a single-antenna UM980).</param>
        /// <returns>The step with the command bytes and the answer to wait for.</returns>
        private static SetupStep UnicoreCommand(string command, string description, bool optional = false)
        {
            return new SetupStep(description, Encoding.ASCII.GetBytes(command + CrLf), new SetupAck.UnicoreText(command), optional);
        }

        /// <summary>
        /// The u-blox F9 configuration keys GeoMap sets (u-blox interface description, CFG-RATE, CFG-NMEA, CFG-MSGOUT).
        /// </summary>
        public static class F9Keys
        {
            public const uint RateMeas = 0x30210001;       // U2, ms
            public const uint RateNav = 0x30210002;        // U2, measurements per solution
            public const uint NmeaHighPrec = 0x10930006;   // L

            // CFG-MSGOUT-NMEA_ID_xxx_UART1; the other ports are next to it: I2C −1, UART2 +1, USB +2, SPI +3.
            public const uint GgaUart1 = 0x209100bb;
            public const uint GllUart1 = 0x209100ca;
            public const uint GsaUart1 = 0x209100c0;
            public const uint GsvUart1 = 0x209100c5;
            public const uint RmcUart1 = 0x209100ac;
            public const uint VtgUart1 = 0x209100b1;
            public const uint GstUart1 = 0x209100d4;
            public const uint ZdaUart1 = 0x209100d9;

            public static readonly int[] PortOffsets = [-1, 0, 1, 2, 3];
        }
    }
}
