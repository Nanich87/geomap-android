namespace GeoMap.Core.Ntrip;

/// <summary>One RTCM 3 frame: preamble 0xD3, 10-bit length, payload, CRC-24Q.</summary>
public readonly record struct Rtcm3Frame(int MessageType, int Length);

/// <summary>Reference station position from message 1005 or 1006 (antenna reference point, ECEF).</summary>
public sealed record RtcmStation(int StationId, double X, double Y, double Z, double? AntennaHeight)
{
    public (double Latitude, double Longitude, double Height) Geodetic => Rtcm3.EcefToGeodetic(X, Y, Z);
}

/// <summary>
/// Splits an RTCM 3 byte stream into frames and checks them, for statistics only: the bytes go to the receiver
/// unchanged whatever this finds. Resynchronises on the next 0xD3 after a bad CRC.
/// </summary>
public sealed class Rtcm3Parser
{
    private const int MaxFrame = 3 + 1023 + 3;
    private readonly byte[] _buffer = new byte[MaxFrame * 2];
    private int _count;

    public long ValidFrames { get; private set; }
    public long CrcErrors { get; private set; }

    public event Action<Rtcm3Frame>? FrameReceived;
    public event Action<RtcmStation>? StationReceived;

    public void Push(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            var n = Math.Min(data.Length, _buffer.Length - _count);
            data[..n].CopyTo(_buffer.AsSpan(_count));
            _count += n;
            data = data[n..];
            Drain();
        }
    }

    private void Drain()
    {
        var pos = 0;
        while (true)
        {
            // Find the preamble.
            while (pos < _count && _buffer[pos] != 0xD3)
                pos++;
            if (_count - pos < 3)
                break;

            // Six reserved bits must be zero.
            if ((_buffer[pos + 1] & 0xFC) != 0)
            {
                pos++;
                continue;
            }

            var length = ((_buffer[pos + 1] & 0x03) << 8) | _buffer[pos + 2];
            var total = 3 + length + 3;
            if (_count - pos < total)
                break;

            var frame = _buffer.AsSpan(pos, total);
            var crc = (frame[^3] << 16) | (frame[^2] << 8) | frame[^1];
            if (Crc24Q(frame[..^3]) != crc)
            {
                CrcErrors++;
                pos++;
                continue;
            }

            ValidFrames++;
            var payload = frame.Slice(3, length);
            var type = length >= 2 ? (int)GetBits(payload, 0, 12) : 0;
            FrameReceived?.Invoke(new Rtcm3Frame(type, length));
            if ((type == 1005 && length >= 19) || (type == 1006 && length >= 21))
                StationReceived?.Invoke(DecodeStation(payload, type));
            pos += total;
        }

        // Keep the unprocessed tail.
        if (pos > 0)
        {
            Buffer.BlockCopy(_buffer, pos, _buffer, 0, _count - pos);
            _count -= pos;
        }
        if (_count == _buffer.Length)
            _count = 0; // cannot happen with valid frames; never wedge
    }

    internal static RtcmStation DecodeStation(ReadOnlySpan<byte> p, int type)
    {
        // DF002 type 12, DF003 station 12, DF021 ITRF year 6, DF022-DF025 4 bits, DF025 X 38 signed,
        // DF142 1, DF001 1, DF026 Y 38 signed, DF364 2, DF027 Z 38 signed, [1006: DF028 antenna height 16].
        var station = (int)GetBits(p, 12, 12);
        var x = GetSigned(p, 34, 38) * 0.0001;
        var y = GetSigned(p, 74, 38) * 0.0001;
        var z = GetSigned(p, 114, 38) * 0.0001;
        double? h = type == 1006 ? GetBits(p, 152, 16) * 0.0001 : null;
        return new RtcmStation(station, x, y, z, h);
    }

    internal static ulong GetBits(ReadOnlySpan<byte> data, int start, int count)
    {
        ulong v = 0;
        for (var i = start; i < start + count; i++)
            v = (v << 1) | (uint)((data[i >> 3] >> (7 - (i & 7))) & 1);
        return v;
    }

    internal static long GetSigned(ReadOnlySpan<byte> data, int start, int count)
    {
        var v = (long)GetBits(data, start, count);
        return (v & (1L << (count - 1))) != 0 ? v - (1L << count) : v;
    }

    public static int Crc24Q(ReadOnlySpan<byte> data)
    {
        var crc = 0;
        foreach (var b in data)
        {
            crc ^= b << 16;
            for (var i = 0; i < 8; i++)
            {
                crc <<= 1;
                if ((crc & 0x1000000) != 0)
                    crc ^= 0x1864CFB;
            }
        }
        return crc & 0xFFFFFF;
    }
}

public static class Rtcm3
{
    private const double A = 6378137.0;
    private const double F = 1 / 298.257222101; // GRS80
    private const double E2 = F * (2 - F);

    /// <summary>ECEF (m) → latitude, longitude (degrees) and ellipsoidal height (m), GRS80. Bowring, iterated.</summary>
    public static (double Latitude, double Longitude, double Height) EcefToGeodetic(double x, double y, double z)
    {
        var lon = Math.Atan2(y, x);
        var p = Math.Sqrt(x * x + y * y);
        var lat = Math.Atan2(z, p * (1 - E2));
        double h = 0;
        for (var i = 0; i < 8; i++)
        {
            var s = Math.Sin(lat);
            var n = A / Math.Sqrt(1 - E2 * s * s);
            h = p / Math.Cos(lat) - n;
            lat = Math.Atan2(z, p * (1 - E2 * n / (n + h)));
        }
        return (lat * 180 / Math.PI, lon * 180 / Math.PI, h);
    }

    public static (double X, double Y, double Z) GeodeticToEcef(double latitude, double longitude, double height)
    {
        var la = latitude * Math.PI / 180;
        var lo = longitude * Math.PI / 180;
        var n = A / Math.Sqrt(1 - E2 * Math.Sin(la) * Math.Sin(la));
        return ((n + height) * Math.Cos(la) * Math.Cos(lo), (n + height) * Math.Cos(la) * Math.Sin(lo), (n * (1 - E2) + height) * Math.Sin(la));
    }

    /// <summary>Human name of the common RTCM 3 messages.</summary>
    public static string Describe(int type) => type switch
    {
        1005 or 1006 => "база",
        1007 or 1008 or 1033 => "антена",
        1019 => "GPS еф.",
        1020 => "ГЛОНАСС еф.",
        1042 => "BeiDou еф.",
        1045 or 1046 => "Galileo еф.",
        1230 => "ГЛОНАСС отм.",
        >= 1071 and <= 1077 => "GPS",
        >= 1081 and <= 1087 => "ГЛОНАСС",
        >= 1091 and <= 1097 => "Galileo",
        >= 1111 and <= 1117 => "QZSS",
        >= 1121 and <= 1127 => "BeiDou",
        >= 1001 and <= 1004 => "GPS (стар)",
        >= 1009 and <= 1012 => "ГЛОНАСС (стар)",
        _ => "",
    };
}
