namespace GeoMap.Core.Export
{
    using System;
    using GeoMap.Core.Survey;

    /// <summary>How to export: the coordinates to write and the details of some formats.</summary>
    public sealed record ExportOptions
    {
        /// <summary>Plane coordinates for CSV/PXYHC/DXF. Null: CCS2005 X/Y and the point's H.</summary>
        public Func<SurveyPoint, ExportCoordinates>? Coordinates { get; init; }

        /// <summary>Name of the coordinate system, written where the format has room for it.</summary>
        public string SystemName { get; init; } = "BGS2005 / CCS2005 (EPSG:7801)";

        /// <summary>The project name, written into KML and GeoJSON.</summary>
        public string ProjectName { get; init; } = "GeoMap";

        /// <summary>DXF label height, drawing units (metres).</summary>
        public double DxfTextHeight { get; init; } = 0.5;
    }
}
