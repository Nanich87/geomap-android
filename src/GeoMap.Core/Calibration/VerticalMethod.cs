namespace GeoMap.Core.Calibration
{
    /// <summary>How the measured heights are fitted to the local ones.</summary>
    public enum VerticalMethod
    {
        /// <summary>1–2 points: constant shift; 3 or more: inclined plane.</summary>
        Auto,
        None,
        Shift,
        /// <summary>Shift plus slopes along X and Y (3 parameters).</summary>
        InclinedPlane,
    }
}
