namespace GeoMap.Core.Gnss
{
    using System;
    using System.Globalization;

    /// <summary>The network address of a receiver that serves its data on a TCP port.</summary>
    /// <param name="Host">The IP address or host name; an IPv6 address without brackets.</param>
    /// <param name="Port">The TCP port.</param>
    public sealed record TcpEndpoint(string Host, int Port)
    {
        private const int MaxPort = 65535;

        /// <summary>Reads an address such as "192.168.1.10:9000", "rover.local:9000" or "[fe80::1]:9000".</summary>
        /// <param name="text">The text; spaces around it are ignored.</param>
        /// <returns>The address, or null when the host or the port is missing or not valid.</returns>
        public static TcpEndpoint? Parse(string? text)
        {
            var value = (text ?? string.Empty).Trim();
            var colon = value.LastIndexOf(':');
            if (colon <= 0)
            {
                return null;
            }

            if (!int.TryParse(value.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > MaxPort)
            {
                return null;
            }

            var host = value[..colon];
            var isBracketed = host.StartsWith('[') && host.EndsWith(']');
            if (isBracketed)
            {
                host = host[1..^1];
            }

            // Without brackets "fe80::1" would read as the host "fe80:" and the port 1.
            var kind = Uri.CheckHostName(host);
            if (kind == UriHostNameType.Unknown || (kind == UriHostNameType.IPv6) != isBracketed)
            {
                return null;
            }

            return new TcpEndpoint(host, port);
        }

        /// <summary>The address as the user writes it.</summary>
        /// <returns>The host and the port; an IPv6 host in brackets.</returns>
        public override string ToString()
        {
            var host = Host.Contains(':') ? $"[{Host}]" : Host;
            return string.Create(CultureInfo.InvariantCulture, $"{host}:{Port}");
        }
    }
}
