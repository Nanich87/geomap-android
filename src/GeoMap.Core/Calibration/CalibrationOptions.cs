namespace GeoMap.Core.Calibration
{
    /// <summary>The chosen methods and the limits used to flag suspicious points.</summary>
    public sealed record CalibrationOptions
    {
        /// <summary>The horizontal method; Auto picks one from the number of points.</summary>
        public HorizontalMethod Horizontal { get; init; } = HorizontalMethod.Auto;

        /// <summary>The vertical method; Auto picks one from the number of points.</summary>
        public VerticalMethod Vertical { get; init; } = VerticalMethod.Auto;

        /// <summary>Residuals above these limits are flagged, metres.</summary>
        public double HorizontalTolerance { get; init; } = 0.03;

        /// <summary>Height residuals above this are flagged, metres.</summary>
        public double VerticalTolerance { get; init; } = 0.05;

        /// <summary>A scale further from 1 than this (ppm) is flagged: usually a wrong point or system.</summary>
        public double ScaleWarningPpm { get; init; } = 100;

        /// <summary>A plane steeper than this (ppm, i.e. mm per km) is flagged.</summary>
        public double SlopeWarningPpm { get; init; } = 100;
    }
}
