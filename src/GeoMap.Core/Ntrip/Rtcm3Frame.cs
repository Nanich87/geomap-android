namespace GeoMap.Core.Ntrip
{
    /// <summary>One RTCM 3 frame: preamble 0xD3, 10-bit length, payload, CRC-24Q.</summary>
    /// <param name="MessageType">The message type, e.g. 1005.</param>
    /// <param name="Length">The payload length, bytes.</param>
    public readonly record struct Rtcm3Frame(int MessageType, int Length);
}
