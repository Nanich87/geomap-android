namespace GeoMap.Core.Ntrip
{
    using System;

    /// <summary>Where and how to connect: caster, mountpoint, credentials and GGA reporting.</summary>
    public sealed record NtripSettings
    {
        /// <summary>The caster's host name or IP address.</summary>
        public string Host { get; init; } = string.Empty;

        /// <summary>The caster's TCP port, usually 2101.</summary>
        public int Port { get; init; } = 2101;

        /// <summary>The mountpoint (stream) to receive corrections from.</summary>
        public string Mountpoint { get; init; } = string.Empty;

        /// <summary>The user name; empty for open casters.</summary>
        public string Username { get; init; } = string.Empty;

        /// <summary>The password, sent with HTTP Basic authentication.</summary>
        public string Password { get; init; } = string.Empty;

        /// <summary>The protocol version; 1.0 works with nearly every caster.</summary>
        public NtripVersion Version { get; init; } = NtripVersion.V1;

        /// <summary>Send the receiver's GGA to the caster. Required by network (VRS/nearest) mountpoints.</summary>
        public bool SendGga { get; init; } = true;

        /// <summary>How often the receiver's GGA is sent to the caster.</summary>
        public TimeSpan GgaInterval { get; init; } = TimeSpan.FromSeconds(10);

        /// <summary>The User-Agent sent to the caster; NTRIP 1.0 casters want it to start with "NTRIP".</summary>
        public string UserAgent { get; init; } = "NTRIP GeoMap/0.1";
    }
}
