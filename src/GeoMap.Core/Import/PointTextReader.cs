namespace GeoMap.Core.Import
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;

    /// <summary>
    /// Reads CSV and TXT point files as surveying programs write them: separated by semicolons, tabs, commas or spaces,
    /// with a decimal point or comma, in UTF-8, UTF-16 or Windows-1251.
    /// </summary>
    public static class PointTextReader
    {
        // The most certain first. A space stands for any run of spaces.
        private static readonly char[] Separators = [';', '\t', ',', ' '];

        /// <summary>Reads a file's rows.</summary>
        /// <param name="data">The file's bytes.</param>
        /// <returns>The rows; none when the file is empty.</returns>
        public static PointTable Read(byte[] data)
        {
            var lines = new List<(int Number, string Text)>();
            using var reader = new StringReader(Decode(data));
            for (var n = 1; reader.ReadLine() is string line; n++)
            {
                if (!string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
                {
                    lines.Add((n, line));
                }
            }

            // The separator that gives most rows at least two numbers, i.e. coordinates.
            var sample = lines.Take(200).ToList();
            var separator = Separators.MaxBy(s => sample.Count(l => Split(l.Text, s).Count(IsPlainNumber) >= 2));
            return new PointTable(lines.Select(l => new PointRow(l.Number, Split(l.Text, separator))).ToList());
        }

        /// <summary>The text of a file: by its byte order mark, otherwise UTF-8, and Windows-1251 when it is not valid UTF-8.</summary>
        /// <param name="data">The file's bytes.</param>
        /// <returns>The text.</returns>
        private static string Decode(byte[] data)
        {
            try
            {
                using var reader = new StreamReader(new MemoryStream(data), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
                return reader.ReadToEnd();
            }
            catch (DecoderFallbackException)
            {
                return CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetString(data);
            }
        }

        /// <summary>Whether the text is a number without spaces: with them, a wrong separator could pass for a right one.</summary>
        /// <param name="text">The text.</param>
        /// <returns>True for a number.</returns>
        private static bool IsPlainNumber(string text)
        {
            return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        }

        /// <summary>Splits a line; a separator inside quotes stays in the text.</summary>
        /// <param name="line">The line.</param>
        /// <param name="separator">The separator; a space stands for any run of spaces and tabs.</param>
        /// <returns>The columns, trimmed.</returns>
        private static List<string> Split(string line, char separator)
        {
            if (separator == ' ')
            {
                return [.. line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
            }

            var fields = new List<string>();
            var field = new StringBuilder();
            var isQuoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (isQuoted && c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    // A doubled quote is a quote in the text.
                    field.Append(c);
                    i++;
                }
                else if (c == '"' && (isQuoted || string.IsNullOrWhiteSpace(field.ToString())))
                {
                    isQuoted = !isQuoted;
                }
                else if (c == separator && !isQuoted)
                {
                    fields.Add(field.ToString().Trim());
                    field.Clear();
                }
                else
                {
                    field.Append(c);
                }
            }

            fields.Add(field.ToString().Trim());
            return fields;
        }
    }
}
