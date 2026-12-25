namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Gnss.Messages;

    /// <summary>
    /// Puts the satellites together from GSV (where they are, how strong) and GSA (which ones the solution uses).
    /// </summary>
    public sealed class SatelliteTracker
    {
        // A list that is not repeated for this long is dropped: the receiver no longer sees or reports that system.
        private static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(10);

        private readonly TimeProvider time;

        // Complete GSV lists by talker and signal: NMEA 4.10 sends one per signal, with the same satellites in them.
        private readonly Dictionary<(string Talker, string? Signal), (DateTimeOffset At, List<SatelliteInfo> Satellites)> lists = [];
        private readonly Dictionary<(string Talker, string? Signal), (int LastPage, List<SatelliteInfo> Satellites)> partial = [];
        private readonly HashSet<(GnssSystem System, int Number)> collecting = [];
        private HashSet<(GnssSystem System, int Number)>? used;
        private bool hasNewGsa;

        /// <summary>Creates an empty tracker.</summary>
        /// <param name="time">The clock, for dropping old lists.</param>
        public SatelliteTracker(TimeProvider time)
        {
            this.time = time;
        }

        /// <summary>The system and the number within it, from the ID numbering that receivers use in NMEA.</summary>
        /// <param name="system">The system the sentence names; null when it does not (talker GN without a system ID).</param>
        /// <param name="id">The satellite ID in the sentence.</param>
        /// <returns>The system and the satellite's number.</returns>
        public static (GnssSystem System, int Number) Identify(GnssSystem? system, int id)
        {
            switch (system)
            {
                case GnssSystem.Glonass:
                {
                    return (GnssSystem.Glonass, id is >= 65 and <= 96 ? id - 64 : id);
                }

                case GnssSystem.Galileo:
                {
                    return (GnssSystem.Galileo, id is > 300 and < 400 ? id - 300 : id);
                }

                case GnssSystem.BeiDou:
                {
                    return (GnssSystem.BeiDou, id is > 400 and < 500 ? id - 400 : id is > 200 and < 300 ? id - 200 : id);
                }

                case GnssSystem.Qzss:
                {
                    return (GnssSystem.Qzss, id is > 192 and < 203 ? id - 192 : id);
                }

                case GnssSystem.NavIc or GnssSystem.Sbas:
                {
                    return (system.Value, id);
                }

                default:
                {
                    // GPS sentences also carry SBAS (33-64), and older receivers put every system in one numbering.
                    return id switch
                    {
                        >= 1 and <= 32 => (GnssSystem.Gps, id),
                        >= 33 and <= 64 => (GnssSystem.Sbas, id + 87),
                        >= 65 and <= 96 => (GnssSystem.Glonass, id - 64),
                        >= 120 and <= 158 => (GnssSystem.Sbas, id),
                        >= 193 and <= 202 => (GnssSystem.Qzss, id - 192),
                        >= 301 and <= 336 => (GnssSystem.Galileo, id - 300),
                        >= 401 and <= 463 => (GnssSystem.BeiDou, id - 400),
                        _ => (GnssSystem.Unknown, id),
                    };
                }
            }
        }

        /// <summary>Adds one page of a GSV list; the list counts when its last page arrives.</summary>
        /// <param name="gsv">The sentence.</param>
        public void Apply(GsvMessage gsv)
        {
            var key = (gsv.Talker, gsv.SignalId);
            if (gsv.MessageNumber == 1)
            {
                partial[key] = (1, [.. gsv.Satellites]);
            }
            else if (partial.TryGetValue(key, out var begun) && begun.LastPage == gsv.MessageNumber - 1)
            {
                begun.Satellites.AddRange(gsv.Satellites);
                partial[key] = (gsv.MessageNumber, begun.Satellites);
            }
            else
            {
                // A page was lost: wait for the next list.
                partial.Remove(key);
                return;
            }

            if (gsv.MessageNumber >= gsv.TotalMessages)
            {
                lists[key] = (time.GetUtcNow(), partial[key].Satellites);
                partial.Remove(key);
            }
        }

        /// <summary>Adds the used satellites of one GSA; an epoch can have several, one or more per system.</summary>
        /// <param name="gsa">The sentence.</param>
        public void Apply(GsaMessage gsa)
        {
            hasNewGsa = true;
            var system = SystemOf(gsa);
            foreach (var id in gsa.SatelliteIds)
            {
                collecting.Add(Identify(system, id));
            }
        }

        /// <summary>Closes the epoch and lists the satellites, by system and number.</summary>
        /// <returns>The satellites in view, each once.</returns>
        public IReadOnlyList<SkySatellite> CompleteEpoch()
        {
            // GSA may come less often than GGA: keep the last known set until then.
            if (hasNewGsa)
            {
                used = [.. collecting];
                collecting.Clear();
                hasNewGsa = false;
            }

            var oldest = time.GetUtcNow() - KeepFor;
            foreach (var key in lists.Where(l => l.Value.At < oldest).Select(l => l.Key).ToList())
            {
                lists.Remove(key);
            }

            return
            [
                .. lists
                    .SelectMany(l => l.Value.Satellites.Select(s => (Key: Identify(SystemOf(l.Key.Talker), s.Id), Info: s)))
                    .GroupBy(s => s.Key, s => s.Info)
                    .OrderBy(g => g.Key.System)
                    .ThenBy(g => g.Key.Number)
                    .Select(g => new SkySatellite(
                        g.Key.System,
                        g.Key.Number,
                        g.Max(s => s.ElevationDegrees),
                        g.Max(s => s.AzimuthDegrees),
                        g.Max(s => s.Snr),
                        used?.Contains(g.Key))),
            ];
        }

        /// <summary>Forgets everything.</summary>
        public void Reset()
        {
            lists.Clear();
            partial.Clear();
            collecting.Clear();
            used = null;
            hasNewGsa = false;
        }

        /// <summary>The system a GSA is about: its system ID (NMEA 4.10), otherwise its talker.</summary>
        /// <param name="gsa">The sentence.</param>
        /// <returns>The system, or null when the sentence does not name one.</returns>
        private static GnssSystem? SystemOf(GsaMessage gsa)
        {
            return gsa.SystemId switch
            {
                1 => GnssSystem.Gps,
                2 => GnssSystem.Glonass,
                3 => GnssSystem.Galileo,
                4 => GnssSystem.BeiDou,
                5 => GnssSystem.Qzss,
                6 => GnssSystem.NavIc,
                _ => SystemOf(gsa.Talker),
            };
        }

        /// <summary>The system a talker ID names.</summary>
        /// <param name="talker">The talker ID, e.g. "GL".</param>
        /// <returns>The system, or null for GN and unknown talkers.</returns>
        private static GnssSystem? SystemOf(string talker)
        {
            return talker switch
            {
                "GP" => GnssSystem.Gps,
                "GL" => GnssSystem.Glonass,
                "GA" => GnssSystem.Galileo,
                "GB" or "BD" => GnssSystem.BeiDou,
                "GQ" or "QZ" => GnssSystem.Qzss,
                "GI" => GnssSystem.NavIc,
                _ => null,
            };
        }
    }
}
