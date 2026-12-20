namespace GeoMap.Core.Tracks
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Security;
    using System.Text;
    using GeoMap.Core.Gnss;

    /// <summary>
    /// Writes a GPX 1.1 track point by point, flushing each one, so a track survives the app being killed; such a file
    /// lacks only its closing tags, which <see cref="Close(string)"/> adds.
    /// </summary>
    public sealed class GpxTrackWriter : IDisposable
    {
        private const string Footer = "    </trkseg>\n  </trk>\n</gpx>\n";

        private readonly StreamWriter writer;

        /// <summary>Creates the file and writes the header.</summary>
        /// <param name="path">The file to create.</param>
        /// <param name="name">The track's name.</param>
        /// <param name="creator">The program, for the GPX creator attribute.</param>
        /// <param name="time">When the track starts.</param>
        public GpxTrackWriter(string path, string name, string creator, DateTimeOffset time)
        {
            writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
            writer.Write(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                $"<gpx version=\"1.1\" creator=\"{Escape(creator)}\" xmlns=\"http://www.topografix.com/GPX/1/1\">\n" +
                $"  <metadata>\n    <name>{Escape(name)}</name>\n    <time>{Time(time)}</time>\n  </metadata>\n" +
                $"  <trk>\n    <name>{Escape(name)}</name>\n    <trkseg>\n");
            writer.Flush();
        }

        /// <summary>Adds the closing tags to a track file that was not closed, e.g. after the app was killed.</summary>
        /// <param name="path">The file.</param>
        /// <returns>True when the file needed them.</returns>
        public static bool Close(string path)
        {
            var text = File.ReadAllText(path);
            if (text.TrimEnd().EndsWith("</gpx>", StringComparison.Ordinal))
            {
                return false;
            }

            // A line cut in the middle is dropped: the file ends after the last complete point.
            var end = text.LastIndexOf("</trkpt>", StringComparison.Ordinal);
            var keep = end >= 0 ? text[..(end + "</trkpt>".Length)] + "\n" : text[..(text.IndexOf("<trkseg>", StringComparison.Ordinal) + "<trkseg>".Length)] + "\n";
            File.WriteAllText(path, keep + Footer, new UTF8Encoding(false));
            return true;
        }

        /// <summary>Writes a point and flushes it to the file.</summary>
        /// <param name="p">The point.</param>
        public void Add(TrackPoint p)
        {
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"      <trkpt lat=\"{p.Latitude:0.000000000}\" lon=\"{p.Longitude:0.000000000}\">");
            if (p.Elevation is double ele)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<ele>{ele:0.000}</ele>");
            }

            sb.Append(CultureInfo.InvariantCulture, $"<time>{Time(p.Time)}</time>");
            if (Fix(p.Quality) is string fix)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<fix>{fix}</fix>");
            }

            if (p.Satellites is int sat)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<sat>{sat}</sat>");
            }

            if (p.Hdop is double hdop)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<hdop>{hdop:0.0#}</hdop>");
            }

            sb.Append("</trkpt>");
            writer.WriteLine(sb.ToString());
            writer.Flush();
        }

        /// <summary>Writes the closing tags and closes the file.</summary>
        public void Dispose()
        {
            writer.Write(Footer);
            writer.Dispose();
        }

        /// <summary>A time as GPX wants it: UTC, with milliseconds only when there are some.</summary>
        /// <param name="time">The time.</param>
        /// <returns>The text.</returns>
        private static string Time(DateTimeOffset time)
        {
            return time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFF'Z'", CultureInfo.InvariantCulture);
        }

        /// <summary>The GPX fix type of a receiver's fix; RTK counts as differential.</summary>
        /// <param name="quality">The fix.</param>
        /// <returns>The GPX value, or null to leave it out.</returns>
        private static string? Fix(FixQuality? quality)
        {
            return quality switch
            {
                FixQuality.Autonomous => "3d",
                FixQuality.Dgps or FixQuality.RtkFixed or FixQuality.RtkFloat => "dgps",
                FixQuality.Pps => "pps",
                _ => null,
            };
        }

        /// <summary>Text safe inside XML.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The escaped text.</returns>
        private static string Escape(string text)
        {
            return SecurityElement.Escape(text) ?? string.Empty;
        }
    }
}
