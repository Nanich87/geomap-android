namespace GeoMap.Presentation.Services
{
    /// <summary>What the map shows.</summary>
    /// <param name="Latitude">The latitude of the centre, degrees.</param>
    /// <param name="Longitude">The longitude of the centre, degrees.</param>
    /// <param name="Resolution">The zoom, Web Mercator metres per pixel.</param>
    /// <param name="IsFollowing">Whether the map follows the receiver.</param>
    /// <param name="HasCentred">Whether the map has already zoomed to a receiver, so the next position keeps the zoom.</param>
    public sealed record MapView(double Latitude, double Longitude, double Resolution, bool IsFollowing, bool HasCentred);
}
