namespace GeoMap.Core.Gnss.Messages
{
    /// <summary>HDT: true heading, e.g. from a dual-antenna Unicore UM982.</summary>
    /// <param name="Talker">The talker ID, e.g. "GN".</param>
    /// <param name="HeadingDegrees">The true heading, degrees.</param>
    public sealed record HdtMessage(string Talker, double? HeadingDegrees) : NmeaMessage(Talker);
}
