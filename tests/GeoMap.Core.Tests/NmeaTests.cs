namespace GeoMap.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Gnss.Messages;
    using Xunit;

    public class NmeaTests
    {
        [Fact]
        public void Checksum_of_known_sentence_is_accepted()
        {
            Assert.True(NmeaSentence.TryParse("$GPGGA,123519,4807.038,N,01131.000,E,1,08,0.9,545.4,M,46.9,M,,*47", out var s));
            Assert.Equal("GP", s!.Talker);
            Assert.Equal("GGA", s.Type);
        }

        [Fact]
        public void Wrong_checksum_is_rejected()
        {
            Assert.False(NmeaSentence.TryParse("$GPGGA,123519,4807.038,N,01131.000,E,1,08,0.9,545.4,M,46.9,M,,*48", out _));
        }

        [Fact]
        public void Proprietary_sentence_is_parsed()
        {
            Assert.True(NmeaSentence.TryParse(NmeaSentence.Build("PUBX,00,123519.00"), out var s));
            Assert.Equal("P", s!.Talker);
            Assert.Equal("UBX", s.Type);
        }

        [Fact]
        public void Gga_rtk_fixed_is_decoded()
        {
            var line = NmeaSentence.Build("GNGGA,092750.00,4241.86200,N,02319.31400,E,4,24,0.6,560.123,M,38.456,M,1.0,0001");
            var gga = Assert.IsType<GgaMessage>(Decode(line));

            Assert.Equal(new TimeOnly(9, 27, 50), gga.UtcTime);
            Assert.Equal(42 + (41.862 / 60), gga.Latitude!.Value, 1e-12);
            Assert.Equal(23 + (19.314 / 60), gga.Longitude!.Value, 1e-12);
            Assert.Equal(FixQuality.RtkFixed, gga.Quality);
            Assert.Equal(24, gga.SatellitesUsed);
            Assert.Equal(0.6, gga.Hdop);
            Assert.Equal(560.123, gga.AltitudeMsl);
            Assert.Equal(38.456, gga.GeoidSeparation);
            Assert.Equal(1.0, gga.DifferentialAge);
            Assert.Equal("0001", gga.ReferenceStationId);
        }

        [Fact]
        public void Gga_southern_western_hemisphere_is_negative()
        {
            var gga = Assert.IsType<GgaMessage>(Decode(NmeaSentence.Build("GPGGA,000000,3330.000,S,07030.000,W,1,05,1.0,10,M,0,M,,")));
            Assert.Equal(-33.5, gga.Latitude);
            Assert.Equal(-70.5, gga.Longitude);
        }

        [Fact]
        public void Gga_without_fix_has_no_position()
        {
            var gga = Assert.IsType<GgaMessage>(Decode(NmeaSentence.Build("GNGGA,,,,,,0,00,99.99,,,,,,")));
            Assert.Equal(FixQuality.Invalid, gga.Quality);
            Assert.Null(gga.Latitude);
            Assert.Null(gga.Longitude);
        }

        [Fact]
        public void Rmc_is_decoded()
        {
            var rmc = Assert.IsType<RmcMessage>(Decode("$GPRMC,123519,A,4807.038,N,01131.000,E,022.4,084.4,230394,003.1,W*6A"));
            Assert.True(rmc.IsValid);
            Assert.Equal(new DateOnly(2094, 3, 23), rmc.UtcDate); // two-digit year is read as 20yy
            Assert.Equal(22.4, rmc.SpeedKnots);
            Assert.Equal(84.4, rmc.CourseDegrees);
        }

        [Fact]
        public void Gsa_is_decoded()
        {
            var gsa = Assert.IsType<GsaMessage>(Decode("$GPGSA,A,3,04,05,,09,12,,,24,,,,,2.5,1.3,2.1*39"));
            Assert.Equal(3, gsa.FixType);
            Assert.Equal([4, 5, 9, 12, 24], gsa.SatelliteIds);
            Assert.Equal(2.5, gsa.Pdop);
            Assert.Equal(1.3, gsa.Hdop);
            Assert.Equal(2.1, gsa.Vdop);
        }

        [Fact]
        public void Gsv_is_decoded()
        {
            var gsv = Assert.IsType<GsvMessage>(Decode("$GPGSV,2,1,08,01,40,083,46,02,17,308,41,12,07,344,39,14,22,228,45*75"));
            Assert.Equal(8, gsv.SatellitesInView);
            Assert.Equal(4, gsv.Satellites.Count);
            Assert.Equal(new SatelliteInfo(14, 22, 228, 45), gsv.Satellites[3]);
            Assert.Null(gsv.SignalId);
        }

        [Fact]
        public void Gsv_with_signal_id_is_decoded()
        {
            var gsv = Assert.IsType<GsvMessage>(Decode(NmeaSentence.Build("GAGSV,1,1,02,05,40,083,46,09,17,308,,7")));
            Assert.Equal(2, gsv.Satellites.Count);
            Assert.Null(gsv.Satellites[1].Snr);
            Assert.Equal("7", gsv.SignalId);
        }

        [Fact]
        public void Gst_is_decoded()
        {
            var gst = Assert.IsType<GstMessage>(Decode(NmeaSentence.Build("GNGST,092750.00,0.8,0.012,0.009,45.0,0.010,0.008,0.020")));
            Assert.Equal(0.010, gst.LatitudeSigma);
            Assert.Equal(0.008, gst.LongitudeSigma);
            Assert.Equal(0.020, gst.AltitudeSigma);
        }

        [Fact]
        public void Splitter_extracts_lines_and_skips_binary()
        {
            var gga = NmeaSentence.Build("GNGGA,092750.00,4241.86200,N,02319.31400,E,4,24,0.6,560.1,M,38.4,M,1.0,0001");
            var rmc = NmeaSentence.Build("GNRMC,092750.00,A,4241.86200,N,02319.31400,E,0.0,,181226,,,R");

            var bytes = new List<byte>();
            bytes.AddRange([0xD3, 0x00, 0x13, 0x3E, 0xD0]); // RTCM3 frame start
            bytes.AddRange(Encoding.ASCII.GetBytes(gga + "\r\n"));
            bytes.AddRange([0xB5, 0x62, 0x01, 0x07]); // UBX header
            bytes.AddRange(Encoding.ASCII.GetBytes("$GNGSA,A,3,0\u0001garbage\r\n")); // broken by a binary byte
            bytes.AddRange(Encoding.ASCII.GetBytes(rmc + "\r\n"));

            var splitter = new NmeaLineSplitter();
            var lines = new List<string>();

            // Feed in small chunks, as Bluetooth delivers them.
            foreach (var chunk in bytes.Chunk(7))
            {
                splitter.Push(chunk, lines);
            }

            Assert.Equal([gga, rmc], lines);
        }

        [Fact]
        public void Tracker_combines_an_epoch()
        {
            var tracker = new GnssStateTracker();
            string[] epoch =
            [
                NmeaSentence.Build("GNRMC,092750.00,A,4241.86200,N,02319.31400,E,1.944,90.0,181226,,,R"),
                NmeaSentence.Build("GNGSA,A,3,01,02,03,04,,,,,,,,,1.2,0.6,1.0,1"),
                NmeaSentence.Build("GPGSV,1,1,04,01,40,083,46,02,17,308,41,03,07,344,39,04,22,228,45,1"),
                NmeaSentence.Build("GPGSV,1,1,03,01,40,083,46,02,17,308,41,03,07,344,39,,,,,8"),
                NmeaSentence.Build("GLGSV,1,1,02,65,40,083,46,66,17,308,41,1"),
                NmeaSentence.Build("GNGST,092750.00,0.8,0.012,0.009,45.0,0.003,0.004,0.020"),
            ];

            foreach (var line in epoch)
            {
                Assert.False(tracker.Apply(Decode(line)!));
            }

            Assert.True(tracker.Apply(Decode(NmeaSentence.Build("GNGGA,092751.00,4241.86200,N,02319.31400,E,4,24,0.6,560.1,M,38.4,M,1.0,0001"))!));

            var s = tracker.Current;
            Assert.True(s.HasPosition);
            Assert.Equal(FixQuality.RtkFixed, s.Quality);
            Assert.Equal(new DateTime(2026, 12, 18, 9, 27, 51, DateTimeKind.Utc), s.UtcDateTime);
            Assert.Equal(6, s.SatellitesInView); // GP max(4, 3) + GL 2
            Assert.Equal(0.005, s.HorizontalAccuracy!.Value, 1e-9);
            Assert.Equal(0.020, s.VerticalAccuracy);
            Assert.Equal(1.2, s.Pdop);
            Assert.Equal(1.0, s.SpeedMetresPerSecond!.Value, 0.001);
            Assert.Equal(598.5, s.EllipsoidalHeight!.Value, 1e-9);
        }

        private static NmeaMessage? Decode(string line)
        {
            Assert.True(NmeaSentence.TryParse(line, out var s));
            return NmeaMessageParser.Parse(s!);
        }
    }
}
