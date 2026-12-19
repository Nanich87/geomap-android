namespace GeoMap.Core.Ntrip
{
    /// <summary>The NTRIP protocol version to talk to the caster.</summary>
    public enum NtripVersion
    {
        /// <summary>NTRIP 1.0: "ICY 200 OK", raw stream. The most compatible choice.</summary>
        V1,
        /// <summary>NTRIP 2.0: HTTP/1.1, chunked transfer.</summary>
        V2,
    }
}
