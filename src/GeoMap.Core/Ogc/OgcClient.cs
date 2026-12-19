namespace GeoMap.Core.Ogc
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Resources;

    /// <summary>Talks to WMS and WFS services over HTTP.</summary>
    /// <param name="http">The HTTP client to send the requests with.</param>
    public sealed class OgcClient(HttpClient http)
    {
        /// <summary>Reads a service's capabilities; without a scheme it tries https first, then http.</summary>
        /// <param name="url">The service address, as pasted.</param>
        /// <param name="kind">WMS or WFS.</param>
        /// <param name="ct">Cancels the request.</param>
        /// <returns>What the service offers.</returns>
        public async Task<OgcCapabilities> GetCapabilitiesAsync(string url, OgcServiceKind kind, CancellationToken ct = default)
        {
            var normalized = OgcUrl.Normalize(url);
            string xml;
            try
            {
                xml = await GetStringAsync(OgcUrl.Capabilities(normalized, kind), ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null && !url.Contains("://", StringComparison.Ordinal))
            {
                // No scheme was typed and https did not connect: many services are plain http.
                normalized = "http://" + normalized["https://".Length..];
                xml = await GetCapabilitiesXmlAsync(normalized, kind, ct);
            }
            catch (HttpRequestException ex)
            {
                throw Describe(ex);
            }

            var caps = OgcCapabilitiesParser.Parse(xml);
            if (caps.Kind != kind)
            {
                throw new OgcException(kind == OgcServiceKind.Wms ? CoreStrings.AddressIsWfs : CoreStrings.AddressIsWms);
            }

            if (caps.Layers.Count == 0)
            {
                throw new OgcException(CoreStrings.ServiceHasNoLayers);
            }

            return caps;
        }

        /// <summary>Features of a WFS feature type inside a lon/lat box, converted to lon/lat.</summary>
        /// <param name="url">The GetFeature URL.</param>
        /// <param name="version">The service's WFS version.</param>
        /// <param name="featureType">The feature type to read.</param>
        /// <param name="outputFormat">A GeoJSON format if offered; null for GML.</param>
        /// <param name="box">The area in lon/lat.</param>
        /// <param name="maxFeatures">The most features to read.</param>
        /// <param name="ct">Cancels the request.</param>
        /// <returns>The features in lon/lat.</returns>
        public async Task<IReadOnlyList<OgcFeature>> GetFeaturesAsync(
            string url,
            string version,
            OgcLayer featureType,
            string? outputFormat,
            (double MinLon, double MinLat, double MaxLon, double MaxLat) box,
            int maxFeatures,
            CancellationToken ct = default)
        {
            var errors = new List<string>();
            foreach (var candidate in WfsRequest.Candidates(url, version, featureType, outputFormat, box, maxFeatures))
            {
                try
                {
                    var text = await GetStringAsync(candidate.Url, ct);
                    var features = OgcFeatureReader.Read(text);
                    return OgcFeatureReader.ToLonLat(features, candidate.Epsg, box);
                }
                catch (Exception ex) when (ex is OgcException or HttpRequestException or System.Xml.XmlException or System.Text.Json.JsonException or FormatException)
                {
                    errors.Add(ex.Message);
                }
            }

            throw new OgcException(string.Join(" / ", errors.Distinct()));
        }

        /// <summary>A user message in Bulgarian for an HTTP failure.</summary>
        /// <param name="ex">The HTTP error.</param>
        /// <returns>The exception to show.</returns>
        private static OgcException Describe(HttpRequestException ex)
        {
            return new(ex.StatusCode is HttpStatusCode code
            ? string.Format(CultureInfo.CurrentCulture, CoreStrings.ServiceAnsweredStatus, (int)code, code)
            : CoreStrings.CannotReachServicePrefix + ex.Message);
        }

        /// <summary>The capabilities XML, with network errors turned into <see cref="OgcException"/>.</summary>
        /// <param name="url">The service address.</param>
        /// <param name="kind">WMS or WFS.</param>
        /// <param name="ct">Cancels the request.</param>
        /// <returns>The XML.</returns>
        private async Task<string> GetCapabilitiesXmlAsync(string url, OgcServiceKind kind, CancellationToken ct)
        {
            try
            {
                return await GetStringAsync(OgcUrl.Capabilities(url, kind), ct);
            }
            catch (HttpRequestException ex)
            {
                throw Describe(ex);
            }
        }

        /// <summary>The body of a GET request; throws for any status but 200.</summary>
        /// <param name="url">The URL.</param>
        /// <param name="ct">Cancels the request.</param>
        /// <returns>The body.</returns>
        private async Task<string> GetStringAsync(string url, CancellationToken ct)
        {
            using var response = await http.GetAsync(url, ct);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
            }

            return await response.Content.ReadAsStringAsync(ct);
        }
    }
}
