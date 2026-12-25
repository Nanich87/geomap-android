namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Globalization;
    using CommunityToolkit.Mvvm.ComponentModel;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Stakeout;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The compass page: the direction the phone points to, from true, magnetic and grid north.</summary>
    public sealed partial class CompassViewModel : ObservableObject
    {
        private const string None = "—";
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly GnssService gnss;
        private readonly StakeoutService stakeout;

        /// <summary>Creates the view model.</summary>
        /// <param name="gnss">The receiver, whose position gives the direction of grid north.</param>
        /// <param name="stakeout">The stakeout, for the magnetic declination it uses.</param>
        public CompassViewModel(GnssService gnss, StakeoutService stakeout)
        {
            this.gnss = gnss;
            this.stakeout = stakeout;
        }

        /// <summary>The heading from true north, degrees; null before the first reading.</summary>
        [ObservableProperty]
        public partial double? Heading { get; set; }

        /// <summary>The heading from true north in gon, with the wind direction.</summary>
        [ObservableProperty]
        public partial string HeadingText { get; set; } = None;

        /// <summary>The heading from true north in degrees.</summary>
        [ObservableProperty]
        public partial string DegreesText { get; set; } = None;

        /// <summary>The heading from grid north of CCS2005; needs a position.</summary>
        [ObservableProperty]
        public partial string GridText { get; set; } = None;

        /// <summary>The heading from magnetic north, as the sensor gives it.</summary>
        [ObservableProperty]
        public partial string MagneticText { get; set; } = None;

        /// <summary>How far to trust the compass, or that the phone has none.</summary>
        [ObservableProperty]
        public partial string Note { get; set; } = Strings.CompassNote;

        /// <summary>Tells the user whether there is a compass.</summary>
        /// <param name="isAvailable">Whether the phone has one.</param>
        public void SetAvailable(bool isAvailable)
        {
            Note = isAvailable ? Strings.CompassNote : Strings.NoCompass;
        }

        /// <summary>Shows a new reading.</summary>
        /// <param name="magnetic">The heading from magnetic north, degrees.</param>
        public void SetReading(double magnetic)
        {
            var heading = StakeoutMath.Normalize360(magnetic + stakeout.MagneticDeclination);
            HeadingText = $"{Gon(heading)}  {Wind(heading)}";
            DegreesText = Degrees(heading);
            MagneticText = $"{Gon(magnetic)} · {Degrees(magnetic)}";

            var s = gnss.Snapshot;
            if (s.HasPosition)
            {
                var grid = StakeoutMath.Normalize360(heading + Ccs2005.TrueNorthGridAzimuth(s.Latitude!.Value, s.Longitude!.Value));
                GridText = $"{Gon(grid)} · {Degrees(grid)}";
            }
            else
            {
                GridText = Strings.NeedsPosition;
            }

            // Last: the page redraws the rose on it.
            Heading = heading;
        }

        /// <summary>One of the eight wind directions, e.g. "NE".</summary>
        /// <param name="heading">The heading, degrees from 0 to 360.</param>
        /// <returns>The direction's letters.</returns>
        internal static string Wind(double heading)
        {
            return ((int)Math.Round(heading / 45) % 8) switch
            {
                0 => Strings.CompassNorth,
                1 => Strings.CompassNorth + Strings.CompassEast,
                2 => Strings.CompassEast,
                3 => Strings.CompassSouth + Strings.CompassEast,
                4 => Strings.CompassSouth,
                5 => Strings.CompassSouth + Strings.CompassWest,
                6 => Strings.CompassWest,
                _ => Strings.CompassNorth + Strings.CompassWest,
            };
        }

        /// <summary>A direction in whole gon; the compass is no better than that.</summary>
        /// <param name="degrees">The direction, degrees.</param>
        /// <returns>The text, from 0 to 399.</returns>
        private static string Gon(double degrees)
        {
            return ((int)Math.Round(StakeoutMath.DegreesToGon(degrees)) % 400).ToString(Num) + " gon";
        }

        /// <summary>A direction in whole degrees.</summary>
        /// <param name="degrees">The direction, degrees.</param>
        /// <returns>The text, from 0 to 359.</returns>
        private static string Degrees(double degrees)
        {
            return ((int)Math.Round(degrees) % 360).ToString(Num) + "°";
        }
    }
}
