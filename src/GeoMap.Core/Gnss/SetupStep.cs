namespace GeoMap.Core.Gnss
{
    /// <summary>One command to send to the receiver and the answer to wait for.</summary>
    /// <param name="Optional">A failure does not fail the setup (e.g. HDT on a single-antenna Unicore).</param>
    /// <param name="Fallback">Sent instead after a NAK (F9: save to RAM and BBR when the flash layer is refused).</param>
    /// <param name="Description">What the step does, for the user.</param>
    /// <param name="Data">The bytes to send.</param>
    /// <param name="Ack">The answer to wait for.</param>
    public sealed record SetupStep(string Description, byte[] Data, SetupAck Ack, bool Optional = false, SetupStep? Fallback = null);
}
