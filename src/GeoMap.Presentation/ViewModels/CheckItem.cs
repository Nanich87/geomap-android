namespace GeoMap.Presentation.ViewModels
{
    using GeoMap.Core.Survey;
    using Microsoft.Maui.Graphics;

    /// <summary>One saved control measurement as a row.</summary>
    /// <param name="Check">The control measurement.</param>
    /// <param name="Title">The point and the time.</param>
    /// <param name="Details">The differences, the fix and the epochs.</param>
    /// <param name="Icon">The Font Awesome glyph: a check mark or a cross.</param>
    /// <param name="Color">Green within the tolerances, red outside them.</param>
    public sealed record CheckItem(PointCheck Check, string Title, string Details, string Icon, Color Color);
}
