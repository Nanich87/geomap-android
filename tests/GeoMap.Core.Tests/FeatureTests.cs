namespace GeoMap.Core.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Text;
    using GeoMap.Core.Export;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Survey;
    using GeoMap.Data;
    using Xunit;

    public class FeatureTests
    {
        [Fact]
        public void Length_area_and_perimeter()
        {
            // A 30 x 40 m rectangle, then a right triangle 3-4-5.
            (double, double)[] rect = [(0, 0), (30, 0), (30, 40), (0, 40)];
            Assert.Equal(100, FeatureGeometry.Length(rect, closed: false), 1e-9);
            Assert.Equal(140, FeatureGeometry.Length(rect, closed: true), 1e-9);
            Assert.Equal(1200, FeatureGeometry.Area(rect), 1e-9);
            Assert.Equal(1200, FeatureGeometry.Area(rect.Reverse().ToArray()), 1e-9); // orientation does not matter

            // Far from the origin, like real CCS2005 coordinates: centring keeps the precision.
            var far = rect.Select(p => (p.Item1 + 4731436.07, p.Item2 + 321559.18)).ToArray();
            Assert.Equal(1200, FeatureGeometry.Area(far), 1e-6);

            (double, double, double?)[] slope = [(0, 0, 100), (3, 4, 112), (6, 8, null)];
            Assert.Equal(13 + 5, FeatureGeometry.Length3D(slope, closed: false), 1e-9);
        }

        [Fact]
        public void Self_intersecting_ring_is_detected()
        {
            Assert.False(FeatureGeometry.IsSelfIntersecting([(0, 0), (10, 0), (10, 10), (0, 10)]));
            Assert.True(FeatureGeometry.IsSelfIntersecting([(0, 0), (10, 10), (10, 0), (0, 10)])); // bow tie
            Assert.False(FeatureGeometry.IsSelfIntersecting([(0, 0), (10, 0), (5, 8)]));
        }

        [Fact]
        public void Geometry_blobs_round_trip()
        {
            var line = GeoPackageGeometry.LineString(7801, [(321559.18, 4731436.07, 558.2), (321600.0, 4731450.0, 559.0)]);
            Assert.Equal(0x03, line[3]); // little endian + XY envelope
            Assert.Equal([(321559.18, 4731436.07, (double?)558.2), (321600.0, 4731450.0, 559.0)], GeoPackageGeometry.ReadVertices(line));

            // One vertex without a height: the whole geometry is 2D.
            var poly = GeoPackageGeometry.Polygon(7801, [(0, 0, 1), (10, 0, null), (10, 10, 1)]);
            var ring = GeoPackageGeometry.ReadVertices(poly);
            Assert.Equal(4, ring.Count);
            Assert.Equal(ring[0], ring[^1]); // closed
            Assert.All(ring, v => Assert.Null(v.Z));
        }

        [Fact]
        public void Features_are_stored_and_protect_their_points()
        {
            var path = Path.Combine(Path.GetTempPath(), $"geomap-test-{Guid.NewGuid():N}.gpkg");
            try
            {
                var project = GeoPackageProject.Create(path, "Обекти");
                var a = project.AddPoint(P("1", 4731436.0, 321559.0, 558.0));
                var b = project.AddPoint(P("2", 4731466.0, 321559.0, 558.5));
                var c = project.AddPoint(P("3", 4731466.0, 321599.0, 559.0));
                var d = project.AddPoint(P("4", 4731436.0, 321599.0, null));

                var line = project.AddFeature(new SurveyFeature { Kind = FeatureKind.Line, Name = "Ограда 1", Code = "ОГР", PointIds = [a.Id, b.Id, c.Id] }, [a, b, c]);
                var poly = project.AddFeature(new SurveyFeature { Kind = FeatureKind.Polygon, Name = "Сграда 1", Code = "СГР", PointIds = [a.Id, b.Id, c.Id, d.Id] }, [a, b, c, d]);
                Assert.True(line.Id > 0 && poly.Id > 0);

                Assert.Throws<ArgumentException>(() =>
                    project.AddFeature(new SurveyFeature { Kind = FeatureKind.Polygon, Name = "x", PointIds = [a.Id, b.Id] }, [a, b]));
                Assert.Throws<ArgumentException>(() =>
                    project.AddFeature(new SurveyFeature { Kind = FeatureKind.Line, Name = "x", PointIds = [a.Id, b.Id] }, [b, a]));

                var reopened = GeoPackageProject.Open(path);
                var features = reopened.GetFeatures();
                Assert.Equal(2, features.Count);
                Assert.Equal([a.Id, b.Id, c.Id], features.Single(f => f.Kind == FeatureKind.Line).PointIds);
                Assert.Equal("СГР", features.Single(f => f.Kind == FeatureKind.Polygon).Code);
                Assert.Equal("Сграда 1", reopened.LastFeatureName(FeatureKind.Polygon));

                // Stored measurements, as QGIS will see them.
                using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
                {
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT area, perimeter FROM polygons; ";
                    using var r = cmd.ExecuteReader();
                    Assert.True(r.Read());
                    Assert.Equal(1200, r.GetDouble(0), 1e-6);
                    Assert.Equal(140, r.GetDouble(1), 1e-6);
                }

                // A vertex cannot be deleted while a feature uses it; a free point can.
                var ex = Assert.Throws<InvalidOperationException>(() => reopened.DeletePoint(b.Id));
                Assert.Contains("Ограда 1", ex.Message);
                Assert.Contains("Сграда 1", ex.Message);
                Assert.Equal(["Сграда 1"], reopened.FeaturesUsingPoint(d.Id));

                reopened.UpdateFeatureAttributes(FeatureKind.Line, line.Id, "Ограда 1a", null, "дървена");
                Assert.True(reopened.DeleteFeature(FeatureKind.Line, line.Id));
                Assert.True(reopened.DeleteFeature(FeatureKind.Polygon, poly.Id));
                Assert.True(reopened.DeletePoint(b.Id));
                Assert.Empty(reopened.GetFeatures());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Old_projects_get_the_feature_tables()
        {
            var path = Path.Combine(Path.GetTempPath(), $"geomap-test-{Guid.NewGuid():N}.gpkg");
            try
            {
                GeoPackageProject.Create(path, "Стар");
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
                {
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "DROP TABLE lines; DROP TABLE polygons; " +
                                      "DELETE FROM gpkg_geometry_columns WHERE table_name IN ('lines','polygons'); " +
                                      "DELETE FROM gpkg_contents WHERE table_name IN ('lines','polygons');";
                    cmd.ExecuteNonQuery();
                }

                var project = GeoPackageProject.Open(path);
                Assert.Empty(project.GetFeatures());
                var a = project.AddPoint(P("1", 4731436.0, 321559.0, 558.0));
                var b = project.AddPoint(P("2", 4731466.0, 321559.0, 558.5));
                project.AddFeature(new SurveyFeature { Kind = FeatureKind.Line, Name = "Л", PointIds = [a.Id, b.Id] }, [a, b]);
                Assert.Single(GeoPackageProject.Open(path).GetFeatures());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Export_writes_lines_and_polygons()
        {
            var pts = new[] { P("1", 0 + 4731436, 0 + 321559, 1), P("2", 30 + 4731436, 0 + 321559, 2), P("3", 30 + 4731436, 40 + 321559, 3) };
            var features = new[]
            {
                new ExportFeature(new SurveyFeature { Kind = FeatureKind.Line, Name = "Л1", Code = "ОГР" }, pts),
                new ExportFeature(new SurveyFeature { Kind = FeatureKind.Polygon, Name = "П1" }, pts),
            };

            var dxf = Encoding.ASCII.GetString(PointExporter.Export(pts, ExportFormat.Dxf, null, features));
            Assert.Contains("POLYLINE\r\n8\r\nPT_OGR\r\n66\r\n1\r\n", dxf);
            Assert.Contains("70\r\n8\r\n", dxf);  // 3D open polyline
            Assert.Contains("70\r\n9\r\n", dxf);  // 3D closed polygon
            Assert.Contains("SEQEND", dxf);

            var json = Encoding.UTF8.GetString(PointExporter.Export(pts, ExportFormat.GeoJson, null, features));
            var doc = System.Text.Json.JsonDocument.Parse(json);
            var feats = doc.RootElement.GetProperty("features").EnumerateArray().ToList();
            Assert.Equal(5, feats.Count);
            var polygon = feats.Single(f => f.GetProperty("geometry").GetProperty("type").GetString() == "Polygon");
            Assert.Equal(4, polygon.GetProperty("geometry").GetProperty("coordinates")[0].GetArrayLength()); // closed ring
            Assert.Equal(600, polygon.GetProperty("properties").GetProperty("area").GetDouble(), 1e-6);
            Assert.Equal(120, polygon.GetProperty("properties").GetProperty("perimeter").GetDouble(), 1e-6);

            var kml = Encoding.UTF8.GetString(PointExporter.Export(pts, ExportFormat.Kml, null, features));
            Assert.Contains("<LineString>", kml);
            Assert.Contains("<outerBoundaryIs>", kml);
        }

        private static SurveyPoint P(string name, double x, double y, double? h)
        {
            return new()
            {
                Name = name,
                X = x,
                Y = y,
                H = h,
                Latitude = 42.6977 + ((x - 4731436) / 111000),
                Longitude = 23.3219 + ((y - 321559) / 81800),
                EllipsoidalHeight = h + 38.5,
                AntennaHeight = 1.8,
                Quality = FixQuality.RtkFixed,
                Epochs = 1,
                StartedAt = DateTimeOffset.UtcNow,
                EndedAt = DateTimeOffset.UtcNow,
            };
        }
    }
}
