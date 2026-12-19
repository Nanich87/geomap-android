namespace GeoMap.Core.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using GeoMap.Core.Tiles;
    using GeoMap.Data;
    using Xunit;

    public class TileTests
    {
        [Theory]

        // Reference values from the OSM slippy-map formula (asinh form), computed independently in Python.
        [InlineData(23.3225, 42.6975, 0, 0, 0)]
        [InlineData(23.3225, 42.6975, 10, 578, 377)]
        [InlineData(23.3225, 42.6975, 17, 74027, 48312)]
        [InlineData(-180, 85.06, 3, 0, 0)]
        [InlineData(179.999, -85.06, 3, 7, 7)]
        public void Lon_lat_to_tile(double lon, double lat, int z, int x, int y)
        {
            Assert.Equal((x, y), TileMath.FromLonLat(lon, lat, z));
        }

        [Fact]
        public void Tile_corner_round_trips()
        {
            var (lon, lat) = TileMath.ToLonLat(74027, 48312, 17);
            Assert.Equal((74027, 48312), TileMath.FromLonLat(lon + 1e-9, lat - 1e-9, 17));
        }

        [Fact]
        public void Counting_matches_enumeration()
        {
            var box = (23.30, 42.68, 23.34, 42.71);
            Assert.Equal(TileMath.Tiles(box, 12, 17).LongCount(), TileMath.Count(box, 12, 17));
            Assert.Equal(1, TileMath.Count(box, 0, 0));
        }

        [Theory]
        [InlineData(156543.03392804097, 0)]
        [InlineData(1.194, 17)]
        [InlineData(2.4, 16)]
        public void Zoom_for_resolution(double res, int z)
        {
            Assert.Equal(z, TileMath.ZoomFor(res));
        }

        [Fact]
        public void MbTiles_cache_stores_xyz_rows_as_tms_and_tracks_age()
        {
            var path = TempFile();
            try
            {
                using (var m = MbTiles.OpenOrCreate(path, "Тест"))
                {
                    var t0 = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
                    m.Put(17, 74029, 48457, [1, 2, 3], t0);
                    m.Put(15, 1, 2, [9]);
                    Assert.True(m.Has(17, 74029, 48457));
                    Assert.False(m.Has(17, 74029, 48458));
                    var (data, updated) = m.GetWithAge(17, 74029, 48457)!.Value;
                    Assert.Equal([1, 2, 3], data);
                    Assert.Equal(t0, updated);
                    Assert.Equal(15, m.MinZoom);
                    Assert.Equal(17, m.MaxZoom);
                    Assert.Equal((2L, 4L), m.Stats());
                    m.Checkpoint();
                }

                // A plain MBTiles reader sees the TMS row.
                using var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
                raw.Open();
                using var cmd = raw.CreateCommand();
                cmd.CommandText = "SELECT tile_row FROM tiles WHERE zoom_level = 17";
                Assert.Equal((long)((1 << 17) - 1 - 48457), cmd.ExecuteScalar());
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + "-wal");
                File.Delete(path + "-shm");
            }
        }

        [Fact]
        public void Prune_drops_the_oldest_tiles()
        {
            var path = TempFile();
            try
            {
                using var m = MbTiles.OpenOrCreate(path, "Тест");
                for (var i = 0; i < 10; i++)
                {
                    m.Put(10, i, 0, new byte[100], DateTimeOffset.FromUnixTimeSeconds(1_000 + i));
                }

                Assert.Equal(6, m.Prune(450));
                Assert.Equal((4L, 400L), m.Stats());
                Assert.False(m.Has(10, 0, 0));
                Assert.True(m.Has(10, 9, 0));
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + "-wal");
                File.Delete(path + "-shm");
            }
        }

        [Fact]
        public void Plain_mbtiles_without_updated_column_opens_read_only()
        {
            var path = TempFile();
            try
            {
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
                {
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = """
                    CREATE TABLE metadata (name TEXT, value TEXT);
                    CREATE TABLE tiles (zoom_level INTEGER, tile_column INTEGER, tile_row INTEGER, tile_data BLOB);
                    INSERT INTO metadata VALUES ('name', 'Ортофото'), ('format', 'jpg'), ('bounds', '23.2,42.6,23.4,42.8'), ('minzoom', '12'), ('maxzoom', '18');
                    INSERT INTO tiles VALUES (12, 2313, 2582, X'FFD8');
                    """;
                    cmd.ExecuteNonQuery();
                }

                using var m = MbTiles.Open(path, readOnly: true);
                Assert.Equal("Ортофото", m.Name);
                Assert.True(m.IsRaster);
                Assert.Equal((23.2, 42.6, 23.4, 42.8), m.Bounds);
                Assert.Equal(18, m.MaxZoom);
                var (data, updated) = m.GetWithAge(12, 2313, (1 << 12) - 1 - 2582)!.Value;
                Assert.Equal([0xFF, 0xD8], data);
                Assert.Null(updated);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Not_an_mbtiles_file()
        {
            var path = TempFile();
            File.WriteAllText(path, "hello");
            try
            {
                Assert.Throws<InvalidDataException>(() => MbTiles.Open(path, readOnly: true));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string TempFile()
        {
            return Path.Combine(Path.GetTempPath(), $"geomap-{Guid.NewGuid():N}.mbtiles");
        }
    }
}
