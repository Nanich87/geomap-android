namespace GeoMap.Presentation.ViewModels
{
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;

    /// <summary>The corrections of a measured point as one line.</summary>
    public static class CorrectionText
    {
        /// <summary>The mountpoint, the station, the distance to it and the age, as far as they are known.</summary>
        /// <param name="info">The corrections, if any.</param>
        /// <returns>The line, e.g. "SOFIA · base 0001 · 12.3 km · 1.0 s"; empty without corrections.</returns>
        public static string Format(CorrectionInfo? info)
        {
            var parts = new List<string>();
            if (info?.Mountpoint is string mountpoint)
            {
                parts.Add(mountpoint);
            }

            if (info?.StationId is string station)
            {
                parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.StationShort, station));
            }

            if (info?.Baseline is double baseline)
            {
                parts.Add($"{(baseline / 1000).ToString("0.0", CultureInfo.InvariantCulture)} km");
            }

            if (info?.Age is double age)
            {
                parts.Add($"{age.ToString("0.0", CultureInfo.InvariantCulture)} s");
            }

            // A value stays on one line with its unit.
            return string.Join(" · ", parts.Select(p => p.Replace(' ', '\u00A0')));
        }
    }
}
