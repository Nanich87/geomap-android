namespace GeoMap.Core.Calibration
{
    /// <summary>How the grid coordinates are fitted to the local ones.</summary>
    public enum HorizontalMethod
    {
        /// <summary>1 point: translation; 2 or more: Helmert.</summary>
        Auto,
        None,
        Translation,
        /// <summary>2D similarity: translation, rotation, one scale (4 parameters).</summary>
        Helmert,
        /// <summary>2D affine (6 parameters). Needs 3 points; use for distorted old networks.</summary>
        Affine,
    }
}
