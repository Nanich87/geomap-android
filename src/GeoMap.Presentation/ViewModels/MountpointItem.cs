namespace GeoMap.Presentation.ViewModels
{
    using System.Collections.Generic;
    using System.Globalization;
    using GeoMap.Core.Ntrip;
    using GeoMap.Presentation.Resources;

    /// <summary>One mountpoint in the list, with its distance from the receiver when known.</summary>
    /// <param name="Entry">The sourcetable entry.</param>
    /// <param name="DistanceKm">The distance from the receiver, km, when known.</param>
    public sealed record MountpointItem(SourcetableEntry Entry, double? DistanceKm)
    {
        /// <summary>The mountpoint name.</summary>
        public string Name => Entry.Mountpoint;

        /// <summary>Format, constellations, place and distance as the row's second line.</summary>
        public string Details
        {
            get
            {
                var parts = new List<string>();
                if (DistanceKm is double d)
                {
                    parts.Add(d < 10 ? $"{d.ToString("0.0", CultureInfo.InvariantCulture)} km" : $"{d:0} km");
                }

                if (Entry.IsNetwork || Entry.NeedsGga)
                {
                    parts.Add(Strings.Network);
                }

                if (Entry.Format.Length > 0)
                {
                    parts.Add(Entry.Format);
                }

                if (Entry.NavSystem.Length > 0)
                {
                    parts.Add(Entry.NavSystem);
                }

                if (Entry.Identifier.Length > 0)
                {
                    parts.Add(Entry.Identifier);
                }

                return string.Join(" · ", parts);
            }
        }
    }
}
