namespace GeoMap.Core.Tests
{
    using System;
    using System.Linq;
    using GeoMap.Core.Gnss;
    using Xunit;

    public class SatelliteTests
    {
        private readonly Clock clock = new();
        private readonly GnssStateTracker tracker;

        public SatelliteTests()
        {
            tracker = new GnssStateTracker(clock);
        }

        [Fact]
        public void The_test_receiver_order_with_gsa_and_gsv_after_gga_shows_from_the_next_epoch()
        {
            Feed("GPGSA,A,3,05,14,15,17,19,20,22,24,30,,,,2.0,1.2,1.6,1");
            Feed("GPGSV,3,1,12,05,20,223,42,07,06,090,00,14,56,055,47,15,52,298,48,0");
            Feed("GPGSV,3,2,12,17,35,122,45,19,22,150,44,20,79,241,49,21,07,195,00,0");
            Feed("GPGSV,3,3,12,22,79,080,47,23,12,323,00,24,19,286,41,30,34,084,43,0");
            var satellites = Epoch();

            Assert.Equal(12, satellites.Length);
            Assert.Equal(9, satellites.Count(s => s.IsUsed == true));
            Assert.Equal(new SkySatellite(GnssSystem.Gps, 5, 20, 223, 42, true), satellites[0]);
            Assert.Equal("G07", satellites[1].Label);
            Assert.False(satellites[1].IsUsed);
        }

        [Fact]
        public void Systems_with_the_same_ids_are_kept_apart()
        {
            Feed("GNGSA,A,3,05,,,,,,,,,,,,1.2,0.6,1.0,1");
            Feed("GNGSA,A,3,65,,,,,,,,,,,,1.2,0.6,1.0,2");
            Feed("GNGSA,A,3,12,,,,,,,,,,,,1.2,0.6,1.0,3");
            Feed("GPGSV,1,1,02,05,40,083,46,12,17,308,41,1");
            Feed("GLGSV,1,1,01,65,40,083,46,1");
            Feed("GAGSV,1,1,02,05,40,083,46,12,17,308,41,7");
            Feed("GBGSV,1,1,01,05,40,083,46,1");

            Assert.Equal(["G05+", "G12", "R01+", "E05", "E12+", "C05"], Epoch().Select(s => s.Label + (s.IsUsed == true ? "+" : string.Empty)));
        }

        [Fact]
        public void A_satellite_on_two_signals_is_listed_once_with_the_stronger()
        {
            Feed("GPGSV,1,1,02,01,40,083,38,02,17,308,41,1");
            Feed("GPGSV,1,1,01,01,40,083,46,8");
            var satellites = Epoch();

            Assert.Equal(2, satellites.Length);
            Assert.Equal(46, satellites[0].Snr);

            // No GSA: unknown, not "unused".
            Assert.All(satellites, s => Assert.Null(s.IsUsed));
        }

        [Fact]
        public void A_list_with_a_lost_page_does_not_replace_the_last_complete_one()
        {
            Feed("GPGSV,1,1,01,01,40,083,38");
            Feed("GPGSV,3,1,09,02,40,083,38,03,40,083,38,04,40,083,38,05,40,083,38");
            Feed("GPGSV,3,3,09,10,40,083,38");
            Assert.Equal("G01", Assert.Single(Epoch()).Label);
        }

        [Fact]
        public void A_system_that_is_no_longer_reported_disappears()
        {
            Feed("GPGSV,1,1,01,01,40,083,38");
            Feed("GLGSV,1,1,01,70,40,083,38");
            Assert.Equal(2, Epoch().Length);

            clock.Now += TimeSpan.FromSeconds(8);
            Feed("GPGSV,1,1,01,01,40,083,38");
            Assert.Equal(2, Epoch().Length);

            clock.Now += TimeSpan.FromSeconds(8);
            Assert.Equal("G01", Assert.Single(Epoch()).Label);
        }

        [Fact]
        public void The_used_satellites_stay_between_two_gsa_and_clear_when_the_fix_is_lost()
        {
            Feed("GPGSA,A,3,01,,,,,,,,,,,,2.0,1.2,1.6");
            Feed("GPGSV,1,1,01,01,40,083,38");
            Assert.True(Epoch()[0].IsUsed);
            Assert.True(Epoch()[0].IsUsed);

            Feed("GPGSA,A,1,,,,,,,,,,,,,99,99,99");
            Assert.False(Epoch()[0].IsUsed);
        }

        [Theory]
        [InlineData(null, 5, GnssSystem.Gps, 5)]
        [InlineData(null, 70, GnssSystem.Glonass, 6)]
        [InlineData(null, 305, GnssSystem.Galileo, 5)]
        [InlineData(null, 419, GnssSystem.BeiDou, 19)]
        [InlineData(GnssSystem.Gps, 36, GnssSystem.Sbas, 123)]
        [InlineData(GnssSystem.Gps, 193, GnssSystem.Qzss, 1)]
        [InlineData(GnssSystem.Glonass, 88, GnssSystem.Glonass, 24)]
        [InlineData(GnssSystem.BeiDou, 45, GnssSystem.BeiDou, 45)]
        [InlineData(null, 999, GnssSystem.Unknown, 999)]
        public void Ids_give_the_system_and_number(GnssSystem? named, int id, GnssSystem system, int number)
        {
            Assert.Equal((system, number), SatelliteTracker.Identify(named, id));
        }

        private void Feed(string body)
        {
            Assert.True(NmeaSentence.TryParse(NmeaSentence.Build(body), out var sentence));
            tracker.Apply(NmeaMessageParser.Parse(sentence!)!);
        }

        private SkySatellite[] Epoch()
        {
            Feed("GPGGA,075619.00,4239.1509416,N,02445.4655250,E,5,09,1.0,518.692,M,41.505,M,1.0,0000");
            return [.. tracker.Current.Satellites];
        }

        private sealed class Clock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow()
            {
                return Now;
            }
        }
    }
}
