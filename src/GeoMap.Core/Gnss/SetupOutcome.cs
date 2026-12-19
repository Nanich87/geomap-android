namespace GeoMap.Core.Gnss
{
    /// <summary>How the receiver answered one setup step.</summary>
    public enum SetupOutcome
    {
        /// <summary>The receiver acknowledged the command.</summary>
        Ok,

        /// <summary>The receiver refused it (UBX-ACK-NAK or a Unicore error).</summary>
        Refused,

        /// <summary>No answer within the timeout, after every attempt.</summary>
        NoAnswer,
    }
}
