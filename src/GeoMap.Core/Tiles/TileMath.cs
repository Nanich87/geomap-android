namespace GeoMap.Core.Tiles
{
    using System;
    using System.Collections.Generic;

    /// <summary>Web Mercator XYZ tiles (row 0 at the top), as used by OSM-style tile URLs.</summary>
    public static class TileMath
    {
        public const double MaxLatitude = 85.05112878;

        /// <summary>The XYZ tile at zoom <paramref name="z"/> that holds a WGS84 position.</summary>
        /// <param name="lon">The longitude, degrees.</param>
        /// <param name="lat">The latitude, degrees.</param>
        /// <param name="z">The zoom level.</param>
        /// <returns>The tile's column and row.</returns>
        public static (int X, int Y) FromLonLat(double lon, double lat, int z)
        {
            var n = 1 << z;
            lat = Math.Clamp(lat, -MaxLatitude, MaxLatitude);
            var x = (int)Math.Floor((lon + 180) / 360 * n);
            var r = lat * Math.PI / 180;
            var y = (int)Math.Floor((1 - (Math.Log(Math.Tan(r) + (1 / Math.Cos(r))) / Math.PI)) / 2 * n);
            return (Math.Clamp(x, 0, n - 1), Math.Clamp(y, 0, n - 1));
        }

        /// <summary>North-west corner of a tile.</summary>
        /// <param name="x">The tile's column.</param>
        /// <param name="y">The tile's row.</param>
        /// <param name="z">The zoom level.</param>
        /// <returns>The longitude and latitude of the corner, degrees.</returns>
        public static (double Lon, double Lat) ToLonLat(int x, int y, int z)
        {
            var n = 1 << z;
            var lon = (x / (double)n * 360) - 180;
            var lat = Math.Atan(Math.Sinh(Math.PI * (1 - (2.0 * y / n)))) * 180 / Math.PI;
            return (lon, lat);
        }

        /// <summary>The tile range covering a box at one zoom level.</summary>
        /// <param name="box">The area in WGS84 degrees.</param>
        /// <param name="z">The zoom level.</param>
        /// <returns>The first and last column and row.</returns>
        public static (int MinX, int MinY, int MaxX, int MaxY) Range((double MinLon, double MinLat, double MaxLon, double MaxLat) box, int z)
        {
            var (x1, y1) = FromLonLat(box.MinLon, box.MaxLat, z); // north-west
            var (x2, y2) = FromLonLat(box.MaxLon, box.MinLat, z); // south-east
            return (x1, y1, x2, y2);
        }

        /// <summary>The number of tiles covering a box over a zoom range.</summary>
        /// <param name="box">The area in WGS84 degrees.</param>
        /// <param name="minZoom">The first zoom level.</param>
        /// <param name="maxZoom">The last zoom level.</param>
        /// <returns>The number of tiles.</returns>
        public static long Count((double MinLon, double MinLat, double MaxLon, double MaxLat) box, int minZoom, int maxZoom)
        {
            long total = 0;
            for (var z = minZoom; z <= maxZoom; z++)
            {
                var (x1, y1, x2, y2) = Range(box, z);
                total += (long)(x2 - x1 + 1) * (y2 - y1 + 1);
            }

            return total;
        }

        /// <summary>Tiles of a box, zoom by zoom, rows top to bottom.</summary>
        /// <param name="box">The area in WGS84 degrees.</param>
        /// <param name="minZoom">The first zoom level.</param>
        /// <param name="maxZoom">The last zoom level.</param>
        /// <returns>The tiles as zoom, column and row.</returns>
        public static IEnumerable<(int Z, int X, int Y)> Tiles((double MinLon, double MinLat, double MaxLon, double MaxLat) box, int minZoom, int maxZoom)
        {
            for (var z = minZoom; z <= maxZoom; z++)
            {
                var (x1, y1, x2, y2) = Range(box, z);
                for (var y = y1; y <= y2; y++)
                {
                    for (var x = x1; x <= x2; x++)
                    {
                        yield return (z, x, y);
                    }
                }
            }
        }

        /// <summary>The zoom level whose resolution is closest to a map resolution in metres per pixel (256 px tiles).</summary>
        /// <param name="metresPerPixel">The map resolution.</param>
        /// <returns>The zoom level, 0–24.</returns>
        public static int ZoomFor(double metresPerPixel)
        {
            return Math.Clamp((int)Math.Round(Math.Log2(156543.03392804097 / metresPerPixel)), 0, 24);
        }
    }
}
