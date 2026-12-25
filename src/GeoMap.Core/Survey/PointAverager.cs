namespace GeoMap.Core.Survey
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Gnss;

    /// <summary>
    /// Collects epochs for one point and averages them. Feed it every epoch; it accepts or rejects each one.
    /// Averaging is done in CCS2005 metres so the standard deviations are in metres.
    /// </summary>
    public sealed class PointAverager
    {
        private readonly RecordingOptions options;
        private readonly List<Sample> samples = [];
        private FixQuality worst = FixQuality.RtkFixed;

        /// <summary>Starts averaging with these options.</summary>
        /// <param name="options">Which epochs to accept and how many to collect.</param>
        public PointAverager(RecordingOptions options)
        {
            if (options.Epochs < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "At least one epoch is needed.");
            }

            this.options = options;
        }

        /// <summary>Epochs accepted so far.</summary>
        public int Accepted => samples.Count;

        /// <summary>Epochs rejected so far (no fix, worse fix or too inaccurate).</summary>
        public int Rejected { get; private set; }

        /// <summary>Whether enough epochs are accepted.</summary>
        public bool IsComplete => samples.Count >= options.Epochs;

        /// <summary>The options in use.</summary>
        public RecordingOptions Options => options;

        /// <summary>Standard deviations so far (metres), for live feedback. Null under two epochs.</summary>
        public (double X, double Y, double? H)? CurrentStdDev =>
            samples.Count < 2
                ? null
                : (StdDev(samples.Select(p => p.X)), StdDev(samples.Select(p => p.Y)),
                   HeightSamples() is { Count: >= 2 } h ? StdDev(h) : null);

        /// <summary>Offers one epoch; it is kept when it meets the options.</summary>
        /// <param name="s">The epoch.</param>
        /// <returns>Whether the epoch was accepted, and why not.</returns>
        public EpochResult Add(GnssSnapshot s)
        {
            if (IsComplete)
            {
                return EpochResult.Accepted;
            }

            var result = Check(s);
            if (result != EpochResult.Accepted)
            {
                Rejected++;
                return result;
            }

            var (x, y) = Ccs2005.FromGeographic(s.Latitude!.Value, s.Longitude!.Value);
            samples.Add(new Sample(s, x, y));
            if (Rank(s.Quality) < Rank(worst))
            {
                worst = s.Quality;
            }

            return EpochResult.Accepted;
        }

        /// <summary>The averaged point. Needs at least one accepted epoch.</summary>
        /// <param name="name">The point's name.</param>
        /// <param name="code">The point's code, if any.</param>
        /// <param name="description">The point's description, if any.</param>
        /// <param name="receiver">The receiver's name, if known.</param>
        /// <returns>The point with the averaged coordinates and their spread.</returns>
        public SurveyPoint Build(string name, string? code = null, string? description = null, string? receiver = null)
        {
            if (samples.Count == 0)
            {
                throw new InvalidOperationException("No accepted epochs.");
            }

            var n = samples.Count;
            var x = samples.Average(p => p.X);
            var y = samples.Average(p => p.Y);
            var (lat, lon) = Ccs2005.ToGeographic(x, y);

            var msl = HeightSamples();
            var ell = samples.Where(p => p.Snapshot.EllipsoidalHeight is not null).Select(p => p.Snapshot.EllipsoidalHeight!.Value).ToList();

            return new SurveyPoint
            {
                Name = name,
                Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                X = x,
                Y = y,
                H = msl.Count > 0 ? msl.Average() - options.AntennaHeight : null,
                Latitude = lat,
                Longitude = lon,
                EllipsoidalHeight = ell.Count > 0 ? ell.Average() - options.AntennaHeight : null,
                AntennaHeight = options.AntennaHeight,
                Quality = worst,
                Satellites = AverageOrNull(samples.Select(p => (double?)p.Snapshot.SatellitesUsed)) is double sats ? (int)Math.Round(sats) : null,
                Hdop = AverageOrNull(samples.Select(p => p.Snapshot.Hdop)),
                Pdop = AverageOrNull(samples.Select(p => p.Snapshot.Pdop)),
                HorizontalAccuracy = AverageOrNull(samples.Select(p => p.Snapshot.HorizontalAccuracy)),
                VerticalAccuracy = AverageOrNull(samples.Select(p => p.Snapshot.VerticalAccuracy)),
                StdDevX = n >= 2 ? StdDev(samples.Select(p => p.X)) : null,
                StdDevY = n >= 2 ? StdDev(samples.Select(p => p.Y)) : null,
                StdDevH = msl.Count >= 2 ? StdDev(msl) : null,
                Epochs = n,
                StartedAt = samples[0].Snapshot.ReceivedAt,
                EndedAt = samples[^1].Snapshot.ReceivedAt,
                Receiver = receiver,
                Corrections = Corrections(),
            };
        }

        /// <summary>Higher is better.</summary>
        /// <param name="q">The fix quality.</param>
        /// <returns>The quality's rank, for comparing with the minimum.</returns>
        private static int Rank(FixQuality q)
        {
            return q switch
            {
                FixQuality.RtkFixed => 5,
                FixQuality.RtkFloat => 4,
                FixQuality.Dgps => 3,
                FixQuality.Autonomous or FixQuality.Pps => 2,
                _ => 1,
            };
        }

        /// <summary>The mean of the non-null values; null when there are none.</summary>
        /// <param name="values">The values, some of them null.</param>
        /// <returns>The mean, or null.</returns>
        private static double? AverageOrNull(IEnumerable<double?> values)
        {
            var list = values.Where(v => v is not null).Select(v => v!.Value).ToList();
            return list.Count > 0 ? list.Average() : null;
        }

        /// <summary>Sample standard deviation (n − 1).</summary>
        /// <param name="values">The values; at least two.</param>
        /// <returns>The standard deviation.</returns>
        private static double StdDev(IEnumerable<double> values)
        {
            var list = values as IList<double> ?? values.ToList();
            var mean = list.Average();
            var sum = list.Sum(v => (v - mean) * (v - mean));
            return Math.Sqrt(sum / (list.Count - 1));
        }

        /// <summary>Whether an epoch meets the options, and why not.</summary>
        /// <param name="s">The epoch.</param>
        /// <returns>Accepted, or the reason for rejecting it.</returns>
        private EpochResult Check(GnssSnapshot s)
        {
            if (!s.HasPosition)
            {
                return EpochResult.RejectedNoPosition;
            }

            var ok = options.MinimumFix switch
            {
                MinimumFix.Any => true,
                MinimumFix.Dgps => s.Quality is FixQuality.Dgps or FixQuality.RtkFloat or FixQuality.RtkFixed,
                MinimumFix.RtkFloat => s.Quality.IsRtk(),
                MinimumFix.RtkFixed => s.Quality == FixQuality.RtkFixed,
                _ => false,
            };
            if (!ok)
            {
                return EpochResult.RejectedFix;
            }

            if (options.MaxHorizontalAccuracy is double max && s.HorizontalAccuracy is double acc && acc > max)
            {
                return EpochResult.RejectedAccuracy;
            }

            return EpochResult.Accepted;
        }

        /// <summary>The corrections as the receiver reports them: the largest age and the last station.</summary>
        /// <returns>The corrections; null when no epoch used any.</returns>
        private CorrectionInfo? Corrections()
        {
            var corrected = samples.Select(p => p.Snapshot).Where(s => s.Quality is FixQuality.Dgps or FixQuality.RtkFloat or FixQuality.RtkFixed).ToList();
            return corrected.Count == 0
                ? null
                : new CorrectionInfo
                {
                    Age = corrected.Max(s => s.CorrectionAge),
                    StationId = corrected.LastOrDefault(s => !string.IsNullOrWhiteSpace(s.ReferenceStationId))?.ReferenceStationId,
                };
        }

        /// <summary>The heights of the accepted epochs that have one.</summary>
        /// <returns>The heights, metres.</returns>
        private List<double> HeightSamples()
        {
            return samples.Where(p => p.Snapshot.AltitudeMsl is not null).Select(p => p.Snapshot.AltitudeMsl!.Value).ToList();
        }

        /// <summary>One accepted epoch with its plane coordinates.</summary>
        /// <param name="Snapshot">The receiver's state at that epoch.</param>
        /// <param name="X">The CCS2005 X.</param>
        /// <param name="Y">The CCS2005 Y.</param>
        private sealed record Sample(GnssSnapshot Snapshot, double X, double Y);
    }
}
