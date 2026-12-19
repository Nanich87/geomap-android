namespace GeoMap.Core.Survey
{
    using System.Globalization;

    /// <summary>Names for new points and features.</summary>
    public static class PointNaming
    {
        /// <summary>
        /// The next point name after <paramref name="last"/>: the trailing number goes up by one and keeps its
        /// zero padding ("12" → "13", "T09" → "T10", "ОГР-7" → "ОГР-8"). A name without a number gets "1" appended.
        /// </summary>
        /// <param name="last">The last name used, or null for the first point.</param>
        /// <returns>The suggested name.</returns>
        public static string Next(string? last)
        {
            if (string.IsNullOrWhiteSpace(last))
            {
                return "1";
            }

            last = last.Trim();
            var end = last.Length;
            var start = end;
            while (start > 0 && char.IsAsciiDigit(last[start - 1]))
            {
                start--;
            }

            if (start == end)
            {
                return last + "1";
            }

            var digits = last[start..end];
            if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number == long.MaxValue)
            {
                return last + "-1";
            }

            var next = (number + 1).ToString(CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
            return last[..start] + next;
        }
    }
}
