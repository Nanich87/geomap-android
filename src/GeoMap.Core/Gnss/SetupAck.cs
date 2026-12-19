namespace GeoMap.Core.Gnss
{
    /// <summary>What a step waits for: a UBX ACK/NAK for a message, or a Unicore "response: OK" for a command.</summary>
    public abstract record SetupAck
    {
        /// <summary>Waits for UBX-ACK-ACK or ACK-NAK for the message with this class and id.</summary>
        /// <param name="Class">The class of the message to acknowledge.</param>
        /// <param name="Id">The ID of the message to acknowledge.</param>
        public sealed record Ubx(byte Class, byte Id) : SetupAck;

        /// <summary>Waits for the Unicore "$command,…,response:" line for this command.</summary>
        /// <param name="Command">The command whose response to wait for.</param>
        public sealed record UnicoreText(string Command) : SetupAck;
    }
}
