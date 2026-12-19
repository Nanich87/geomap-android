using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace GeoMap.Core.Gnss;

public enum ReceiverModel
{
    /// <summary>u-blox generation 9 (ZED-F9P, C099-F9P): UBX-CFG-VALSET.</summary>
    UbloxF9,
    /// <summary>u-blox M8 (NEO-M8N): UBX-CFG-MSG, CFG-RATE, CFG-CFG.</summary>
    UbloxM8,
    /// <summary>Unicore UM980/UM982 (NebulasIV): text commands.</summary>
    Unicore,
}

/// <summary>What a step waits for: a UBX ACK/NAK for a message, or a Unicore "response: OK" for a command.</summary>
public abstract record SetupAck
{
    public sealed record Ubx(byte Class, byte Id) : SetupAck;
    public sealed record UnicoreText(string Command) : SetupAck;
}

/// <param name="Optional">A failure does not fail the setup (e.g. HDT on a single-antenna Unicore).</param>
/// <param name="Fallback">Sent instead after a NAK (F9: save to RAM and BBR when the flash layer is refused).</param>
public sealed record SetupStep(string Description, byte[] Data, SetupAck Ack, bool Optional = false, SetupStep? Fallback = null);

/// <summary>
/// Commands that make a receiver output what GeoMap reads: GGA, RMC and GST every epoch (GST gives the accuracy),
/// GSA and GSV once a second, nothing else; the chosen rate; high-precision NMEA (u-blox F9). With
/// <c>save</c> the settings survive a power cycle. The serial baud rate is never touched: the Bluetooth module
/// expects the one it has.
/// </summary>
public static class ReceiverSetup
{
    public static IReadOnlyList<double> Rates(ReceiverModel model) => model switch
    {
        ReceiverModel.UbloxM8 => [1, 2, 5],
        _ => [1, 2, 5, 10],
    };

    public static IReadOnlyList<SetupStep> Build(ReceiverModel model, double rateHz, bool save) => model switch
    {
        ReceiverModel.UbloxF9 => [F9(rateHz, save)],
        ReceiverModel.UbloxM8 => M8(rateHz, save),
        _ => Unicore(rateHz, save),
    };

    /// <summary>Navigation epochs per second, at least 1: GSA/GSV are sent once every that many epochs.</summary>
    private static byte PerSecond(double rateHz) => (byte)Math.Max(1, Math.Round(rateHz));

    // ---- u-blox F9: one CFG-VALSET with every key, for every port. Which port the Bluetooth module sits on
    // differs between boards (on a C099-F9P it is not UART1), and the factory default has NMEA on all of them. ----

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

    public const byte LayerRam = 0x01, LayerBbr = 0x02, LayerFlash = 0x04;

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
                keys.Add(((uint)(key + offset), value));
        }
        var rate = $"{rateHz.ToString("0.#", CultureInfo.InvariantCulture)} Hz";
        var ram = new SetupStep($"Настройка {rate}, GGA/RMC/GST, NMEA с висока точност (RAM+BBR)",
            ValSet(LayerRam | LayerBbr, keys), new SetupAck.Ubx(0x06, 0x8A));
        if (!save)
            return new SetupStep($"Настройка {rate}, GGA/RMC/GST, NMEA с висока точност (до изключване)",
                ValSet(LayerRam, keys), new SetupAck.Ubx(0x06, 0x8A));
        // Not every board accepts the flash layer; then the settings at least survive in battery-backed RAM.
        return new SetupStep($"Настройка {rate}, GGA/RMC/GST, NMEA с висока точност (запис във Flash)",
            ValSet(LayerRam | LayerBbr | LayerFlash, keys), new SetupAck.Ubx(0x06, 0x8A), Fallback: ram);
    }

    /// <summary>UBX-CFG-VALSET. The value size comes from bits 28–30 of the key.</summary>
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

    // ---- u-blox M8: CFG-MSG with 3 bytes sets the rate on the port the command came in on ----

    private static List<SetupStep> M8(double rateHz, bool save)
    {
        var n = PerSecond(rateHz);
        var steps = new List<SetupStep>();
        foreach (var (name, id, rate) in new (string, byte, byte)[]
                 {
                     ("GGA", 0x00, 1), ("RMC", 0x04, 1), ("GST", 0x07, 1), ("GSA", 0x02, n), ("GSV", 0x03, n),
                     ("VTG", 0x05, 0), ("GLL", 0x01, 0), ("ZDA", 0x08, 0),
                 })
            steps.Add(new SetupStep(rate == 0 ? $"{name}: изключено" : $"{name}: всеки {(rate == 1 ? "епоха" : $"{rate} епохи")}",
                Ubx(0x06, 0x01, [0xF0, id, rate]), new SetupAck.Ubx(0x06, 0x01)));

        var meas = (ushort)Math.Round(1000 / rateHz);
        var cfgRate = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(cfgRate, meas);
        BinaryPrimitives.WriteUInt16LittleEndian(cfgRate.AsSpan(2), 1); // navRate
        BinaryPrimitives.WriteUInt16LittleEndian(cfgRate.AsSpan(4), 1); // GPS time
        steps.Add(new SetupStep($"Честота {rateHz.ToString("0.#", CultureInfo.InvariantCulture)} Hz", Ubx(0x06, 0x08, cfgRate), new SetupAck.Ubx(0x06, 0x08)));

        if (save)
        {
            var cfg = new byte[13];
            BinaryPrimitives.WriteUInt32LittleEndian(cfg.AsSpan(4), 0x00001F1F); // saveMask: all sections
            cfg[12] = 0x17;                                                       // BBR, Flash, EEPROM, SPI flash
            steps.Add(new SetupStep("Запис в паметта на приемника", Ubx(0x06, 0x09, cfg), new SetupAck.Ubx(0x06, 0x09)));
        }
        return steps;
    }

    // ---- Unicore UM98x: "<LOG> <period s>" on the current port; SAVECONFIG ----

    private static List<SetupStep> Unicore(double rateHz, bool save)
    {
        var period = (1 / rateHz).ToString("0.###", CultureInfo.InvariantCulture);
        var steps = new List<SetupStep>();
        void Cmd(string command, string description, bool optional = false) =>
            steps.Add(new SetupStep(description, Encoding.ASCII.GetBytes(command + "\r\n"), new SetupAck.UnicoreText(command), optional));

        Cmd($"GPGGA {period}", $"GGA на {period} s");
        Cmd($"GPRMC {period}", $"RMC на {period} s");
        Cmd($"GPGST {period}", $"GST на {period} s");
        Cmd("GPGSA 1", "GSA на 1 s");
        Cmd("GPGSV 1", "GSV на 1 s");
        Cmd($"GPHDT {period}", "HDT (посока, само UM982 с две антени)", optional: true);
        if (save)
            Cmd("SAVECONFIG", "Запис в паметта на приемника");
        return steps;
    }

    /// <summary>A UBX frame: sync, class, id, length, payload, Fletcher-8 checksum.</summary>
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
    public static ReceiverModel? GuessModel(string? deviceName)
    {
        var n = deviceName?.ToUpperInvariant() ?? "";
        if (n.Contains("F9P") || n.Contains("C099") || n.Contains("F9R") || n.Contains("ZED"))
            return ReceiverModel.UbloxF9;
        if (n.Contains("M8"))
            return ReceiverModel.UbloxM8;
        if (n.Contains("UM98") || n.Contains("UNICORE") || n.Contains("UM96"))
            return ReceiverModel.Unicore;
        return null;
    }
}

/// <summary>Finds UBX-ACK-ACK / ACK-NAK frames in the raw receiver stream (between NMEA and RTCM bytes).</summary>
public sealed class UbxAckParser
{
    private readonly List<byte> _buf = [];

    /// <summary>Acknowledged (class, id, true) or refused (class, id, false) messages in this chunk.</summary>
    public List<(byte Class, byte Id, bool Ack)> Push(ReadOnlySpan<byte> data)
    {
        _buf.AddRange(data.ToArray());
        var found = new List<(byte, byte, bool)>();
        var i = 0;
        while (i + 10 <= _buf.Count)
        {
            if (_buf[i] == 0xB5 && _buf[i + 1] == 0x62 && _buf[i + 2] == 0x05 && _buf[i + 3] <= 0x01 &&
                _buf[i + 4] == 0x02 && _buf[i + 5] == 0x00)
            {
                byte a = 0, b = 0;
                for (var k = i + 2; k < i + 8; k++)
                {
                    a += _buf[k];
                    b += a;
                }
                if (_buf[i + 8] == a && _buf[i + 9] == b)
                {
                    found.Add((_buf[i + 6], _buf[i + 7], _buf[i + 3] == 0x01));
                    i += 10;
                    continue;
                }
            }
            i++;
        }
        // Keep a possible partial frame at the end.
        _buf.RemoveRange(0, Math.Min(i, _buf.Count));
        if (_buf.Count > 64)
            _buf.RemoveRange(0, _buf.Count - 9);
        return found;
    }
}
