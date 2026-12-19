namespace GeoMap.Core.Calibration
{
    using System;

    /// <summary>A calibration that cannot be computed, e.g. points on one line; the message is for the user.</summary>
    /// <param name="message">Why the calibration cannot be computed, in words for the user.</param>
    public sealed class CalibrationException(string message) : Exception(message);
}
