namespace GeoMap.Core.Tests
{
    using System;
    using System.Linq;
    using System.Text;
    using GeoMap.Core.Export;
    using GeoMap.Core.Import;
    using GeoMap.Core.Survey;
    using Xunit;

    public class ImportTests
    {
        [Theory]
        [InlineData("1;4724385,12;439142,45;519,3;ОГР\n2;4724390,5;439150;520;ОГР")]
        [InlineData("1,4724385.12,439142.45,519.3,ОГР\r\n2,4724390.5,439150,520,ОГР\r\n")]
        [InlineData("1, 4724385.12, 439142.45, 519.3, ОГР\n2, 4724390.5, 439150, 520, ОГР")]
        [InlineData("1\t4724385.12\t439142.45\t519.3\tОГР\n2\t4724390.5\t439150\t520\tОГР")]
        [InlineData("  1   4724385.12  439142.45  519.3  ОГР\n\n  2   4724390.5  439150  520  ОГР")]
        [InlineData("1 4724385,12 439142,45 519,3 ОГР\n2 4724390,5 439150 520 ОГР")]
        [InlineData("1;4 724 385,12;439 142,45;519,3;ОГР\n2;4 724 390,5;439 150;520;ОГР")]
        [InlineData("№;X;Y;H;Код\n1;4724385.12;439142.45;519.3;ОГР\n2;4724390.5;439150;520;ОГР")]
        [InlineData("Code,East,North,Point,Z\nОГР,439142.45,4724385.12,1,519.3\nОГР,439150,4724390.5,2,520")]
        [InlineData("Обект: Нива\n# експорт\nname;x;y;h;code\n1;4724385.12;439142.45;519.3;ОГР\n2;4724390.5;439150;520;ОГР")]
        [InlineData("\"1\",\"4,724,385.12\",\"439,142.45\",519.3,\"ОГР\"\n2,4724390.5,439150,520,ОГР")]
        public void Reads_common_layouts(string text)
        {
            foreach (var data in new[] { Encoding.UTF8.GetBytes(text), [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)], CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetBytes(text) })
            {
                var table = PointTextReader.Read(data);
                var (points, _) = table.Read(table.GuessColumns());

                Assert.Equal(2, points.Count);
                Assert.Equal(("1", 4724385.12, 439142.45, 519.3, "ОГР"), (points[0].Name, points[0].X, points[0].Y, points[0].H, points[0].Code));
                Assert.Equal(("2", 4724390.5, 439150, 520, "ОГР"), (points[1].Name, points[1].X, points[1].Y, points[1].H, points[1].Code));
            }
        }

        [Fact]
        public void Bad_lines_are_reported_by_number()
        {
            var table = PointTextReader.Read(Encoding.UTF8.GetBytes("1;100;200;5\n\n2;x;200;5\n3;100\n4;100;200;\n5;100;200;?\n6;NaN;200;5"));
            var (points, bad) = table.Read(table.GuessColumns());

            Assert.Equal(["1", "4"], points.Select(p => p.Name));
            Assert.Null(points[1].H);
            Assert.Equal([3, 4, 6, 7], bad);
        }

        [Fact]
        public void Coordinates_without_names_and_an_empty_file()
        {
            var table = PointTextReader.Read(Encoding.UTF8.GetBytes("4724385.12 439142.45 519.3\n4724390.50 439150.00 520.0"));
            Assert.Equal(new PointColumns(null, 0, 1, 2, null), table.GuessColumns());

            var empty = PointTextReader.Read([]);
            Assert.Empty(empty.Rows);
            Assert.Empty(empty.Read(empty.GuessColumns()).Points);
        }

        [Theory]
        [InlineData(ExportFormat.Csv)]
        [InlineData(ExportFormat.Pxyhc)]
        public void Reads_back_what_the_app_exports(ExportFormat format)
        {
            var point = new SurveyPoint { Name = "T1", Code = "ОГР", X = 4724385.123, Y = 439142.456, H = 519.012, StartedAt = DateTimeOffset.UtcNow };
            var table = PointTextReader.Read(PointExporter.Export([point, point with { Name = "T2" }], format));
            var (points, bad) = table.Read(table.GuessColumns());

            Assert.Empty(bad);
            Assert.Equal(["T1", "T2"], points.Select(p => p.Name));
            Assert.Equal((4724385.123, 439142.456, 519.012, "ОГР"), (points[0].X, points[0].Y, points[0].H, points[0].Code));
        }
    }
}
