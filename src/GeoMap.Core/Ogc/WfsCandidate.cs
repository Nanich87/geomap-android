namespace GeoMap.Core.Ogc
{
    /// <summary>A GetFeature request to try, and the CRS its coordinates come back in.</summary>
    /// <param name="Url">The GetFeature URL.</param>
    /// <param name="Epsg">The EPSG code of the coordinates in the response.</param>
    public sealed record WfsCandidate(string Url, int Epsg);
}
