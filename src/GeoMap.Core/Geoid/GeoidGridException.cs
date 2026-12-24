namespace GeoMap.Core.Geoid
{
    using System;

    /// <summary>A geoid file that cannot be read; the message is for the user.</summary>
    /// <param name="message">What is wrong with the file, in words for the user.</param>
    public sealed class GeoidGridException(string message) : Exception(message);
}
