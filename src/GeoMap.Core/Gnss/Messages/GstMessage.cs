namespace GeoMap.Core.Gnss.Messages
{
    using System;

    /// <summary>GST: pseudorange error statistics, i.e. the receiver's accuracy estimate (1 sigma, metres).</summary>
    /// <param name="Talker">The talker ID, e.g. "GN".</param>
    /// <param name="UtcTime">The UTC time of the position.</param>
    /// <param name="RmsResidual">The RMS of the range residuals.</param>
    /// <param name="SemiMajorSigma">The semi-major axis of the error ellipse, metres.</param>
    /// <param name="SemiMinorSigma">The semi-minor axis of the error ellipse, metres.</param>
    /// <param name="SemiMajorOrientation">The orientation of the semi-major axis, degrees from true north.</param>
    /// <param name="LatitudeSigma">The latitude error, metres.</param>
    /// <param name="LongitudeSigma">The longitude error, metres.</param>
    /// <param name="AltitudeSigma">The height error, metres.</param>
    public sealed record GstMessage(
        string Talker,
        TimeOnly? UtcTime,
        double? RmsResidual,
        double? SemiMajorSigma,
        double? SemiMinorSigma,
        double? SemiMajorOrientation,
        double? LatitudeSigma,
        double? LongitudeSigma,
        double? AltitudeSigma) : NmeaMessage(Talker);
}
