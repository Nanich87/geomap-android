namespace GeoMap.Core.Survey
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// A line or polygon whose vertices are survey points of the project, in order. The polygon ring is implicitly
    /// closed: the first point is not repeated in <see cref="PointIds"/>.
    /// </summary>
    public sealed record SurveyFeature
    {
        /// <summary>The feature's id in the project.</summary>
        public long Id { get; init; }

        /// <summary>Line or polygon.</summary>
        public FeatureKind Kind { get; init; }

        /// <summary>The feature's name, e.g. "Линия 1".</summary>
        public required string Name { get; init; }

        /// <summary>Optional code (layer in DXF).</summary>
        public string? Code { get; init; }

        /// <summary>Optional free text.</summary>
        public string? Description { get; init; }

        /// <summary>The ids of its vertices, in order; a polygon is closed implicitly.</summary>
        public IReadOnlyList<long> PointIds { get; init; } = [];

        /// <summary>When the feature was created.</summary>
        public DateTimeOffset CreatedAt { get; init; }

        /// <summary>Whether it has enough vertices: 2 for a line, 3 for a polygon.</summary>
        public bool IsComplete => PointIds.Count >= MinimumVertices(Kind);

        /// <summary>The fewest vertices a feature of this kind needs.</summary>
        /// <param name="kind">The kind of feature.</param>
        /// <returns>2 for a line, 3 for a polygon.</returns>
        public static int MinimumVertices(FeatureKind kind)
        {
            return kind == FeatureKind.Polygon ? 3 : 2;
        }
    }
}
