using System.Text;

namespace GeoMap.Core.Gnss;

/// <summary>
/// Splits a raw byte stream from a receiver into NMEA lines.
/// The stream may also carry binary data (UBX, Unicore binary, echoed RTCM): any line
/// that contains a non-printable byte is dropped, and so is anything outside a line.
/// </summary>
public sealed class NmeaLineSplitter
{
    /// <summary>Longer than NMEA's 82 characters, because some receivers send longer sentences.</summary>
    public const int MaxLineLength = 512;

    private readonly StringBuilder _line = new(128);
    private bool _inLine;

    /// <summary>Feeds bytes and adds each complete line to <paramref name="lines"/>.</summary>
    public void Push(ReadOnlySpan<byte> data, List<string> lines)
    {
        foreach (var b in data)
        {
            if (b == (byte)'$' || b == (byte)'!')
            {
                _line.Clear();
                _line.Append((char)b);
                _inLine = true;
                continue;
            }

            if (!_inLine)
                continue;

            if (b == (byte)'\r' || b == (byte)'\n')
            {
                if (_line.Length > 1)
                    lines.Add(_line.ToString());
                Reset();
            }
            else if (b < 0x20 || b > 0x7E || _line.Length >= MaxLineLength)
            {
                Reset();
            }
            else
            {
                _line.Append((char)b);
            }
        }
    }

    public void Reset()
    {
        _line.Clear();
        _inLine = false;
    }
}
