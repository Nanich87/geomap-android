namespace GeoMap.Core.Ogc
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Resources;

    /// <summary>Builds OGC request URLs: keeps the service's own query parameters (map=..., key=...) and replaces ours.</summary>
    public static class OgcUrl
    {
        private static readonly string[] Reserved = ["SERVICE", "REQUEST", "VERSION", "ACCEPTVERSIONS"];

        /// <summary>Accepts a pasted address with or without scheme and with or without GetCapabilities parameters.</summary>
        /// <param name="url">The pasted address.</param>
        /// <returns>The address with a scheme and without the GetCapabilities parameters.</returns>
        public static string Normalize(string url)
        {
            var u = url.Trim();
            if (!u.Contains("://", StringComparison.Ordinal))
            {
                u = "https://" + u;
            }

            if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new OgcException(CoreStrings.InvalidServiceAddress);
            }

            return With(u, []);
        }

        /// <summary>
        /// The URL with these query parameters set (replacing ones of the same name, any case) and the others kept.
        /// </summary>
        /// <param name="url">The URL.</param>
        /// <param name="parameters">The parameters to set.</param>
        /// <returns>The new URL.</returns>
        public static string With(string url, IEnumerable<(string Key, string Value)> parameters)
        {
            var p = parameters.ToList();
            var q = url.IndexOf('?');
            var path = q < 0 ? url : url[..q];
            var keep = q < 0
                ? []
                : url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Where(kv =>
                    {
                        var key = Uri.UnescapeDataString(kv.Split('=')[0]);
                        return !Reserved.Contains(key, StringComparer.OrdinalIgnoreCase) &&
                               !p.Any(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
                    })
                    .ToList();
            var all = keep.Concat(p.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}")).ToList();
            return all.Count == 0 ? path : $"{path}?{string.Join("&", all)}";
        }

        /// <summary>The GetCapabilities URL of a service.</summary>
        /// <param name="url">The service address.</param>
        /// <param name="kind">WMS or WFS.</param>
        /// <returns>The URL.</returns>
        public static string Capabilities(string url, OgcServiceKind kind)
        {
            return With(url, [("SERVICE", kind == OgcServiceKind.Wms ? "WMS" : "WFS"), ("REQUEST", "GetCapabilities")]);
        }
    }
}
