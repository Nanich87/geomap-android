namespace GeoMap.Core.Tests
{
    using System;
    using System.IO;
    using System.Text;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Tracks;
    using Xunit;

    public class TrackTests : IDisposable
    {
        private static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

        private readonly string path = Path.Combine(Path.GetTempPath(), "geomap-track-" + Guid.NewGuid().ToString("N") + ".gpx");

        public void Dispose()
        {
            File.Delete(path);
        }

        [Fact]
        public void Distance_of_one_minute_of_latitude_is_about_a_nautical_mile()
        {
            var a = new TrackPoint(Start, 42, 23);
            var b = new TrackPoint(Start, 42 + (1 / 60.0), 23);
            Assert.Equal(1853, TrackFilter.Distance(a, b), 0);
        }

        [Fact]
        public void Every_second_keeps_one_point_a_second()
        {
            var filter = new TrackFilter(TrackSpacing.EverySecond);
            Assert.True(filter.Accept(new TrackPoint(Start, 42, 23)));
            Assert.False(filter.Accept(new TrackPoint(Start.AddSeconds(0.2), 42, 23)));
            Assert.True(filter.Accept(new TrackPoint(Start.AddSeconds(0.95), 42, 23)));
            Assert.True(filter.Accept(new TrackPoint(Start.AddSeconds(2), 42, 23)));
        }

        [Fact]
        public void Every_5_metres_skips_standing_still()
        {
            var filter = new TrackFilter(TrackSpacing.Every5Metres);
            var metre = 1 / 111_195.0;
            Assert.True(filter.Accept(new TrackPoint(Start, 42, 23)));
            Assert.False(filter.Accept(new TrackPoint(Start.AddSeconds(10), 42 + (3 * metre), 23)));
            Assert.True(filter.Accept(new TrackPoint(Start.AddSeconds(20), 42 + (6 * metre), 23)));

            // Compared with the last point taken, not the last one seen.
            Assert.False(filter.Accept(new TrackPoint(Start.AddSeconds(30), 42 + (10 * metre), 23)));
            Assert.True(filter.Accept(new TrackPoint(Start.AddSeconds(40), 42 + (11.5 * metre), 23)));
        }

        [Fact]
        public void Written_track_reads_back()
        {
            using (var writer = new GpxTrackWriter(path, "Обект <1>", "GeoMap 1.0", Start))
            {
                writer.Add(new TrackPoint(Start, 42.123456789, 23.987654321, 550.25, FixQuality.RtkFixed, 24, 0.6));
                writer.Add(new TrackPoint(Start.AddSeconds(1.5), -42.5, -23.5));
            }

            var text = File.ReadAllText(path);
            Assert.Contains("<fix>dgps</fix><sat>24</sat><hdop>0.6</hdop>", text);
            Assert.Contains("<time>2026-12-20T09:00:01.5Z</time>", text);
            Assert.False(GpxTrackWriter.Close(path));

            using var stream = File.OpenRead(path);
            var (name, points) = GpxReader.Read(stream);
            Assert.Equal("Обект <1>", name);
            Assert.Equal(2, points.Count);
            Assert.Equal(42.123456789, points[0].Latitude, 1e-9);
            Assert.Equal(23.987654321, points[0].Longitude, 1e-9);
            Assert.Equal(550.25, points[0].Elevation);
            Assert.Equal(24, points[0].Satellites);
            Assert.Equal(0.6, points[0].Hdop);
            Assert.Equal(Start, points[0].Time);
            Assert.Equal(Start.AddSeconds(1.5), points[1].Time);
            Assert.Equal(-23.5, points[1].Longitude);
            Assert.Null(points[1].Elevation);
        }

        [Fact]
        public void Track_left_open_is_closed_without_its_cut_line()
        {
            var writer = new GpxTrackWriter(path, "t", "GeoMap", Start);
            writer.Add(new TrackPoint(Start, 42, 23));
            writer.Add(new TrackPoint(Start.AddSeconds(1), 42.1, 23.1));

            // The app is killed: no closing tags, and the last line cut in the middle.
            File.AppendAllText(path, "      <trkpt lat=\"42.2\" lo", new UTF8Encoding(false));

            using (var cut = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Assert.Equal(2, GpxReader.Read(cut).Points.Count);
            }

            Assert.True(GpxTrackWriter.Close(path));
            Assert.EndsWith("</gpx>\n", File.ReadAllText(path));
            using var stream = File.OpenRead(path);
            Assert.Equal(2, GpxReader.Read(stream).Points.Count);
        }

        [Fact]
        public void Reads_gpx_from_other_programs()
        {
            var gpx = """
                <?xml version="1.0"?>
                <gpx version="1.1" creator="x" xmlns="http://www.topografix.com/GPX/1/1">
                  <trk><name>Walk</name>
                    <trkseg><trkpt lat="42.5" lon="23.5"><ele>600</ele><time>2026-05-01T10:00:00Z</time><extensions><x>1</x></extensions></trkpt></trkseg>
                    <trkseg><trkpt lat="42.6" lon="23.6"/></trkseg>
                  </trk>
                </gpx>
                """;
            var (name, points) = GpxReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(gpx)));
            Assert.Equal("Walk", name);
            Assert.Equal(2, points.Count);
            Assert.Equal(600, points[0].Elevation);
            Assert.Equal(42.6, points[1].Latitude);
        }
    }
}
