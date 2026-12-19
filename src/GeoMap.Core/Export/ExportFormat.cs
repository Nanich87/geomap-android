namespace GeoMap.Core.Export
{
    /// <summary>The file formats points and features are exported to.</summary>
    public enum ExportFormat
    {
        /// <summary>All attributes, comma separated, UTF-8 with BOM (opens in Excel and LibreOffice).</summary>
        Csv,
        /// <summary>"Number X Y H Code", space separated: CAD, total station and cadastre software.</summary>
        Pxyhc,
        /// <summary>AutoCAD DXF R12: a point and a label per survey point, a layer per code.</summary>
        Dxf,
        /// <summary>GeoJSON (RFC 7946, WGS 84 longitude/latitude).</summary>
        GeoJson,
        /// <summary>KML for Google Earth.</summary>
        Kml,
    }
}
