namespace GeoMap.Core.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Text;
    using GeoMap.Core.Geoid;
    using Xunit;

    public class GeoidTests
    {
        [Theory]
        [InlineData("egm08-sofia.gtx")]
        [InlineData("egm08-sofia.isg")]
        [InlineData("egm08-sofia.asc")]
        public void Egm2008_matches_proj_in_every_format(string file)
        {
            var grid = Load(file);

            // PROJ 9 (cs2cs EPSG:4979 → EPSG:4326+3855 with us_nga_egm08_25.tif) gives N = 44.6115 m at the centre of Sofia.
            Assert.Equal(44.6115, grid.Undulation(42.6977, 23.3219)!.Value, 0.0005);
            Assert.Equal(10, grid.Rows);
            Assert.Equal(10, grid.Columns);
            Assert.Equal(42.5, grid.South, 9);
            Assert.Equal(23.125, grid.West, 9);
            Assert.Equal(42.875, grid.North, 9);
            Assert.Equal(1 / 24.0, grid.DeltaLatitude, 9);
        }

        [Fact]
        public void The_isg_header_gives_the_model_name()
        {
            Assert.Equal("EGM2008 Sofia test", Load("egm08-sofia.isg").Name);
            Assert.Equal("egm08-sofia", Load("egm08-sofia.gtx").Name);
        }

        [Fact]
        public void Nodes_are_returned_exactly_and_the_middle_is_bilinear()
        {
            var grid = new GeoidGrid("t", 42, 23, 0.5, 1, 2, 2, [10, 20, 30, 40]);
            Assert.Equal(10, grid.Undulation(42, 23)!.Value, 9);
            Assert.Equal(20, grid.Undulation(42, 24)!.Value, 9);
            Assert.Equal(30, grid.Undulation(42.5, 23)!.Value, 9);
            Assert.Equal(40, grid.Undulation(42.5, 24)!.Value, 9);
            Assert.Equal(25, grid.Undulation(42.25, 23.5)!.Value, 9);
            Assert.Equal(17.5, grid.Undulation(42.125, 23.25)!.Value, 9);
        }

        [Fact]
        public void Outside_the_grid_and_next_to_missing_nodes_there_is_no_value()
        {
            var grid = new GeoidGrid("t", 42, 23, 1, 1, 2, 3, [1, 2, float.NaN, 4, 5, 6]);
            Assert.Null(grid.Undulation(41.99, 23.5));
            Assert.Null(grid.Undulation(42.5, 25.01));
            Assert.Null(grid.Undulation(42.5, 24.5));
            Assert.Equal(3, grid.Undulation(42.5, 23.5)!.Value, 9);
            Assert.Equal((1.0, 6.0), grid.Range());
        }

        [Fact]
        public void A_cell_registered_isg_grid_is_moved_to_the_cell_centres()
        {
            var isg = """
                begin_of_head ====
                lat min = 42.0
                lat max = 43.0
                lon min = 23.0
                lon max = 25.0
                delta lat = 0.5
                delta lon = 1.0
                nrows = 2
                ncols = 2
                nodata = -9999
                end_of_head ======
                  30.0  40.0
                  10.0 -9999
                """;
            var grid = Read(isg, "cells.isg");
            Assert.Equal(42.25, grid.South, 9);
            Assert.Equal(23.5, grid.West, 9);
            Assert.Equal(10, grid.Undulation(42.25, 23.5)!.Value, 9);
            Assert.Equal(30, grid.Undulation(42.75, 23.5)!.Value, 9);
            Assert.Null(grid.Undulation(42.25, 24.5));
        }

        [Fact]
        public void A_gtx_grid_from_0_to_360_degrees_is_read_with_negative_west()
        {
            var data = new byte[40 + 16];
            var span = data.AsSpan();
            BinaryPrimitives.WriteDoubleBigEndian(span, 42);
            BinaryPrimitives.WriteDoubleBigEndian(span[8..], 350);
            BinaryPrimitives.WriteDoubleBigEndian(span[16..], 1);
            BinaryPrimitives.WriteDoubleBigEndian(span[24..], 1);
            BinaryPrimitives.WriteInt32BigEndian(span[32..], 2);
            BinaryPrimitives.WriteInt32BigEndian(span[36..], 2);
            float[] values = [1, 2, 3, -88.8888f];
            for (var k = 0; k < 4; k++)
            {
                BinaryPrimitives.WriteSingleBigEndian(span[(40 + (k * 4))..], values[k]);
            }

            // Found by its size even without the extension.
            var grid = GeoidGridReader.Read(new MemoryStream(data), "model.bin");
            Assert.Equal(-10, grid.West, 9);
            Assert.Equal(1, grid.Undulation(42, -10)!.Value, 9);
            Assert.True(float.IsNaN(grid[1, 1]));
        }

        [Theory]
        [InlineData("hello world", "ISG")]
        [InlineData("begin_of_head\nlat min : 42\nend_of_head\n1 2 3 4", "lat max")]
        [InlineData("ncols 2\nnrows 2\nxllcorner 23\nyllcorner 42\ncellsize 1\n1 2 3", "стойностите")]
        [InlineData("ncols 2\nnrows 2\nxllcorner 500000\nyllcorner 4700000\ncellsize 25\n1 2 3 4", "географски")]
        public void Bad_files_are_refused_with_a_reason(string content, string reason)
        {
            var ex = Assert.Throws<GeoidGridException>(() => Read(content, "bad.txt"));
            Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void A_grid_too_big_for_the_phone_is_refused()
        {
            var isg = "lat min : 0\nlat max : 90\nlon min : 0\nlon max : 180\ndelta lat : 0.01\ndelta lon : 0.01\nnrows : 9001\nncols : 18001\nend_of_head\n";
            Assert.Throws<GeoidGridException>(() => Read(isg, "world.isg"));
        }

        private static GeoidGrid Load(string file)
        {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", file));
            return GeoidGridReader.Read(stream, file);
        }

        private static GeoidGrid Read(string text, string file)
        {
            return GeoidGridReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)), file);
        }
    }
}
