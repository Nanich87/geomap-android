namespace GeoMap.Core.Ntrip
{
    /// <summary>Where the client is in its connection cycle.</summary>
    public enum NtripState
    {
        Stopped,
        Connecting,
        /// <summary>Connected, waiting for the first data (some casters wait for GGA).</summary>
        Connected,
        Receiving,
        /// <summary>Waiting before reconnecting.</summary>
        Retrying,
        /// <summary>Stopped on an error retrying would not fix.</summary>
        Failed,
    }
}
