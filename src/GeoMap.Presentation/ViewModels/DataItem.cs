namespace GeoMap.Presentation.ViewModels
{
    using GeoMap.Core.Survey;

    /// <summary>One row of the data page: a point or a feature with its icon and details.</summary>
    /// <param name="Icon">The Font Awesome glyph.</param>
    /// <param name="Name">The name.</param>
    /// <param name="Details">The second line.</param>
    /// <param name="Point">The point, for a point row.</param>
    /// <param name="Feature">The line or polygon, for a feature row.</param>
    public sealed record DataItem(string Icon, string Name, string Details, SurveyPoint? Point, SurveyFeature? Feature)
    {
        /// <summary>Whether the row is a point (it can be staked out).</summary>
        public bool IsPoint => Point is not null;
    }
}
