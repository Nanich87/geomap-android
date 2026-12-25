namespace GeoMap.Core.Import
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;

    /// <summary>The rows of a CSV or TXT point file, and what its columns seem to be.</summary>
    public sealed class PointTable
    {
        private static readonly string[] NameTitles = ["name", "number", "no", "no.", "nr", "id", "point", "pt", "p", "№", "номер", "име", "точка", "т.", "n"];
        private static readonly string[] XTitles = ["x", "north", "northing", "север", "х"];
        private static readonly string[] YTitles = ["y", "east", "easting", "изток", "у"];
        private static readonly string[] HTitles = ["h", "z", "height", "elevation", "elev", "кота", "височина", "н"];
        private static readonly string[] CodeTitles = ["code", "код"];

        /// <summary>Takes the rows; a title row is found and set apart.</summary>
        /// <param name="rows">All rows of the file that are not empty.</param>
        internal PointTable(IReadOnlyList<PointRow> rows)
        {
            // The titles may come after a few lines about the site.
            var title = rows.Take(10).ToList().FindIndex(r => Find(r, XTitles) is not null && Find(r, YTitles) is not null);
            if (title < 0 && rows.Count > 1 && !rows[0].Fields.Any(f => ParseNumber(f) is not null))
            {
                title = 0;
            }

            Titles = title >= 0 ? rows[title] : null;
            Rows = rows.Where((_, i) => i != title).ToList();
            ColumnCount = rows.Count == 0 ? 0 : rows.Max(r => r.Fields.Count);
        }

        /// <summary>The row with the columns' titles; null when the file has none.</summary>
        public PointRow? Titles { get; }

        /// <summary>The rows without the titles.</summary>
        public IReadOnlyList<PointRow> Rows { get; }

        /// <summary>The most columns in a row.</summary>
        public int ColumnCount { get; }

        /// <summary>
        /// A number with a decimal point or comma, also with spaces or commas between the thousands ("4 724 385,12").
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The number, or null when it is not one.</returns>
        public static double? ParseNumber(string text)
        {
            var s = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
            var commas = s.Count(c => c == ',');
            s = commas > 1 || (commas == 1 && s.Contains('.')) ? s.Replace(",", string.Empty) : s.Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
        }

        /// <summary>Which column is what: by the titles, otherwise as name, X, Y, H, code.</summary>
        /// <returns>The columns.</returns>
        public PointColumns GuessColumns()
        {
            if (Rows.Count == 0)
            {
                return new PointColumns(null, null, null, null, null);
            }

            if (Titles is PointRow t && Find(t, XTitles) is int tx && Find(t, YTitles) is int ty)
            {
                return new PointColumns(Find(t, NameTitles), tx, ty, Find(t, HTitles), Find(t, CodeTitles));
            }

            // Judge by most of the rows: single ones may be damaged.
            var numeric = Enumerable.Range(0, ColumnCount).Select(IsNumeric).ToList();

            // A first column that looks like a coordinate and not like a number of a point: there are no names.
            var first = numeric[0] && Rows.Count(r => r.Fields[0].IndexOfAny(['.', ',']) > 0) * 2 > Rows.Count ? 0 : 1;
            int? name = first == 1 ? 0 : null;
            int? x = numeric.FindIndex(first, n => n) is int i && i >= 0 ? i : null;
            int? y = x is int xi && xi + 1 < ColumnCount && numeric[xi + 1] ? xi + 1 : null;
            int? h = y is int yi && yi + 1 < ColumnCount && numeric[yi + 1] ? yi + 1 : null;
            var next = (h ?? y) + 1;
            int? code = next is int c && c < ColumnCount && Rows.Any(r => c < r.Fields.Count && r.Fields[c].Length > 0) ? c : null;
            return new PointColumns(name, x, y, h, code);
        }

        /// <summary>Reads the points.</summary>
        /// <param name="columns">Which column is what; X and Y are needed.</param>
        /// <returns>The points, and the numbers of the lines without valid X and Y, or with a height that is not a number.</returns>
        public (IReadOnlyList<ImportedPoint> Points, IReadOnlyList<int> BadLines) Read(PointColumns columns)
        {
            var points = new List<ImportedPoint>();
            var bad = new List<int>();
            foreach (var row in Rows)
            {
                var h = Text(row, columns.H);
                if (Number(row, columns.X) is not double x || Number(row, columns.Y) is not double y || (h is not null && ParseNumber(h) is null))
                {
                    bad.Add(row.Line);
                    continue;
                }

                points.Add(new ImportedPoint(row.Line, Text(row, columns.Name), x, y, h is null ? null : ParseNumber(h), Text(row, columns.Code)));
            }

            return (points, bad);
        }

        /// <summary>The first column with one of the titles.</summary>
        /// <param name="row">The row that may hold titles.</param>
        /// <param name="titles">The titles, in lower case, the most certain first.</param>
        /// <returns>The column, or null.</returns>
        private static int? Find(PointRow row, string[] titles)
        {
            foreach (var title in titles)
            {
                for (var i = 0; i < row.Fields.Count; i++)
                {
                    if (string.Equals(row.Fields[i], title, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }
            }

            return null;
        }

        /// <summary>A row's text in a column.</summary>
        /// <param name="row">The row.</param>
        /// <param name="column">The column, if any.</param>
        /// <returns>The text; null when it is empty or missing.</returns>
        private static string? Text(PointRow row, int? column)
        {
            return column is int c && c < row.Fields.Count && row.Fields[c].Length > 0 ? row.Fields[c] : null;
        }

        /// <summary>A row's number in a column.</summary>
        /// <param name="row">The row.</param>
        /// <param name="column">The column, if any.</param>
        /// <returns>The number, or null.</returns>
        private static double? Number(PointRow row, int? column)
        {
            return Text(row, column) is string s ? ParseNumber(s) : null;
        }

        /// <summary>Whether most of a column's texts are numbers.</summary>
        /// <param name="column">The column.</param>
        /// <returns>True when more than half of those present are.</returns>
        private bool IsNumeric(int column)
        {
            var texts = Rows.Select(r => Text(r, column)).OfType<string>().ToList();
            return texts.Count > 0 && texts.Count(s => ParseNumber(s) is not null) * 2 > texts.Count;
        }
    }
}
