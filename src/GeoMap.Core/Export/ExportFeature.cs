namespace GeoMap.Core.Export
{
    using System.Collections.Generic;
    using GeoMap.Core.Survey;

    /// <summary>A line or polygon with its vertices resolved to points, in order.</summary>
    /// <param name="Feature">The line or polygon.</param>
    /// <param name="Vertices">Its vertices as project points, in order.</param>
    public sealed record ExportFeature(SurveyFeature Feature, IReadOnlyList<SurveyPoint> Vertices);
}
