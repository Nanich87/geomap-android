namespace GeoMap.Core.Ogc
{
    using System;

    /// <summary>A service error or a response GeoMap cannot read; the message is for the user.</summary>
    /// <param name="message">The message for the user.</param>
    public sealed class OgcException(string message) : Exception(message);
}
