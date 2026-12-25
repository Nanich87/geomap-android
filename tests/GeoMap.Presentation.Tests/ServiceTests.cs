namespace GeoMap.Presentation.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Ntrip;
    using GeoMap.Core.Survey;
    using GeoMap.Core.Tracks;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Logging.Abstractions;
    using Xunit;

    public sealed class ServiceTests : IDisposable
    {
        private readonly FakePlatform platform = new();

        public void Dispose()
        {
            platform.Dispose();
        }

        [Fact]
        public void Projects_are_created_listed_and_remembered()
        {
            var projects = new ProjectService(platform, platform);
            var info = projects.Create("УПИ III-125");
            projects.Open(info.FilePath);
            projects.AddPoint(Point("1", 4_700_000, 400_000));

            Assert.Equal("2", projects.NextPointName());
            var listed = Assert.Single(projects.List());
            Assert.Equal("УПИ III-125", listed.Name);
            Assert.Equal(1, listed.PointCount);

            // A new start opens the same project.
            var again = new ProjectService(platform, platform);
            again.RestoreLast();
            Assert.Equal(info.FilePath, again.Current?.FilePath);
        }

        [Fact]
        public void A_second_project_with_the_same_name_gets_its_own_file()
        {
            var projects = new ProjectService(platform, platform);
            var a = projects.Create("Обект");
            var b = projects.Create("Обект");

            Assert.NotEqual(a.FilePath, b.FilePath);
            Assert.Equal(2, projects.List().Count);
        }

        [Fact]
        public void Drawing_ignores_a_double_tap_and_saves_the_line()
        {
            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("Линии").FilePath);
            var a = projects.AddPoint(Point("1", 4_700_000, 400_000));
            var b = projects.AddPoint(Point("2", 4_700_030, 400_040));
            var drawing = new DrawingService(projects, new CalibrationService(projects), platform);

            drawing.Start(FeatureKind.Line);
            Assert.True(drawing.AddVertex(a));
            Assert.False(drawing.AddVertex(a));
            Assert.True(drawing.AddVertex(b));
            Assert.Equal(50, drawing.Measure().Length, 1e-9);

            var line = drawing.Finish("Ограда", "ОГР", null);
            Assert.False(drawing.IsActive);
            Assert.Equal([a.Id, b.Id], line.PointIds);
        }

        [Fact]
        public async Task Ntrip_password_goes_to_the_secret_store_not_the_settings()
        {
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var ntrip = new NtripService(gnss, NullLogger<NtripService>.Instance, platform, platform);
            await ntrip.SaveSettingsAsync(new NtripSettings { Host = "caster.example", Mountpoint = "BG01", Username = "u", Password = "secret" });

            var reloaded = new NtripService(gnss, NullLogger<NtripService>.Instance, platform, platform);
            Assert.Equal("caster.example", reloaded.Settings.Host);
            Assert.Equal("BG01", reloaded.Settings.Mountpoint);
            Assert.Equal(string.Empty, reloaded.Settings.Password);
            Assert.Equal("secret", await reloaded.GetPasswordAsync());
        }

        [Fact]
        public async Task Phone_gnss_connects_without_bluetooth_and_keeps_running_with_location()
        {
            var phone = new PhoneGnss();
            var background = new NoBackground();
            var gnss = new GnssService(new NoBluetooth(), phone, background, Geoid(), NullLogger<GnssService>.Instance);
            var epoch = new TaskCompletionSource<GnssSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            gnss.SnapshotUpdated += (_, s) => epoch.TrySetResult(s);

            await gnss.ConnectBuiltInAsync();
            Assert.Equal(ConnectionState.Connected, gnss.State);
            Assert.True(gnss.IsBuiltIn);
            Assert.True(background.UsesLocation);

            phone.Feed.AddLine(NmeaWriter.Gga(DateTimeOffset.UtcNow, 42.7, 23.3, 550, 38, 8));
            var s = await epoch.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(42.7, s.Latitude!.Value, 1e-9);

            // Location switched off: the stream ends and the service reports the loss.
            phone.Feed.Complete();
            for (var i = 0; i < 50 && gnss.State != ConnectionState.Disconnected; i++)
            {
                await Task.Delay(20);
            }

            Assert.Equal(ConnectionState.Disconnected, gnss.State);
        }

        [Fact]
        public async Task A_network_receiver_connects_is_remembered_and_its_loss_is_reported()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var address = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            using var log = new FileLoggerProvider(Path.Combine(platform.AppDataDirectory, "logs", "test.log"));
            var vm = new ReceiverViewModel(new NoBluetooth(), new PhoneGnss(), new NoUsb(), gnss, log, platform, platform, platform, platform, platform, platform);

            // Not an address: a message, and nothing is connected or remembered.
            platform.Answers.Enqueue("127.0.0.1");
            await vm.ConnectTcpCommand.ExecuteAsync(null);
            Assert.False(vm.IsConnected);
            Assert.Equal(Strings.TcpReceiverHint, vm.TcpDetails);

            platform.Answers.Enqueue(address);
            await vm.ConnectTcpCommand.ExecuteAsync(null);
            Assert.True(vm.IsConnected);
            Assert.True(vm.CanSetUp);
            Assert.Equal(address, vm.TcpDetails);
            Assert.Equal(address, gnss.DeviceName);

            // The receiver closes the connection.
            (await listener.AcceptTcpClientAsync()).Dispose();
            for (var i = 0; i < 100 && vm.IsConnected; i++)
            {
                await Task.Delay(20);
            }

            Assert.False(vm.IsConnected);
            Assert.Equal(Strings.ReceiverConnectionLost, vm.StatusText);
        }

        [Fact]
        public async Task The_compass_shows_true_magnetic_and_grid_azimuths()
        {
            var phone = new PhoneGnss();
            var gnss = new GnssService(new NoBluetooth(), phone, new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var stakeout = new StakeoutService(gnss, new CalibrationService(new ProjectService(platform, platform)), platform, platform);
            var vm = new CompassViewModel(gnss, stakeout);

            // Declination 5.5 degrees east; no position, so no grid azimuth.
            vm.SetReading(39.5);
            Assert.Equal(45, vm.Heading!.Value, 1e-9);
            Assert.Equal($"50 gon  {Strings.CompassNorth}{Strings.CompassEast}", vm.HeadingText);
            Assert.Equal("45°", vm.DegreesText);
            Assert.Equal("44 gon · 40°", vm.MagneticText);
            Assert.Equal(Strings.NeedsPosition, vm.GridText);

            // Across north, and never "360" or "400".
            vm.SetReading(354.4);
            Assert.Equal("0°", vm.DegreesText);
            Assert.Equal($"0 gon  {Strings.CompassNorth}", vm.HeadingText);

            // In Sofia true north is at a grid azimuth of about 1.5 degrees.
            var epoch = new TaskCompletionSource<GnssSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            gnss.SnapshotUpdated += (_, s) => epoch.TrySetResult(s);
            await gnss.ConnectBuiltInAsync();
            phone.Feed.AddLine(NmeaWriter.Gga(DateTimeOffset.UtcNow, 42.7, 23.3, 550, 38, 8));
            await epoch.Task.WaitAsync(TimeSpan.FromSeconds(5));
            vm.SetReading(84.5);
            Assert.Equal("90°", vm.DegreesText);
            Assert.EndsWith("91°", vm.GridText);
            await gnss.DisconnectAsync();
        }

        [Fact]
        public async Task Points_are_imported_with_duplicates_and_foreign_coordinates_left_out()
        {
            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("Импорт").FilePath);
            projects.AddPoint(Point("1", 4724385, 439142) with { Epochs = 5 });
            var recorded = 0;
            projects.PointAdded += (_, _) => recorded++;

            // East first, as GIS programs write it.
            var picker = new FilePicker("1;439142;4724385;519\n2;439150;4724390;520\n3;10;20;5\nA;439160;4724400;\n");
            var vm = new ImportViewModel(projects, new CalibrationService(projects), picker, platform, platform);
            Assert.False(vm.ImportCommand.CanExecute(null));
            await vm.ChooseCommand.ExecuteAsync(null);

            Assert.Equal((1, 3, 2, 4, 0), (vm.NameIndex, vm.XIndex, vm.YIndex, vm.HIndex, vm.CodeIndex));
            Assert.True(vm.HasDuplicates);
            Assert.Contains(" 3)", vm.WarningText);
            Assert.EndsWith(ProjectsViewModel.Points(2), vm.ImportText);
            vm.RenameDuplicates = true;
            Assert.EndsWith(ProjectsViewModel.Points(3), vm.ImportText);

            await vm.ImportCommand.ExecuteAsync(null);
            Assert.Equal(["1", "1_2", "2", "A"], projects.Points.Select(p => p.Name));
            Assert.Equal((4724390, 439150, 520), (projects.Points[2].X, projects.Points[2].Y, projects.Points[2].H));
            Assert.Null(projects.Points[3].H);
            Assert.Equal(0, recorded);
            Assert.Equal([".."], platform.Routes);

            // Numbering goes on from the measured point "1", past the imported "2"; the points are in the file.
            Assert.Equal("3", projects.NextPointName());
            projects.RestoreLast();
            Assert.Equal(4, projects.Points.Count);
        }

        [Fact]
        public async Task Points_in_the_local_system_go_through_the_calibration()
        {
            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("Локален").FilePath);
            var calibration = new CalibrationService(projects);
            calibration.AddFromSurveyPoint(Point("A", 4724000, 439000) with { EllipsoidalHeight = 560 }, 1000, 2000, 100);
            calibration.AddFromSurveyPoint(Point("B", 4724100, 439000) with { EllipsoidalHeight = 560 }, 1000, 2100, 100);
            calibration.AddFromSurveyPoint(Point("C", 4724000, 439100) with { EllipsoidalHeight = 560 }, 900, 2000, 100);
            calibration.SetEnabled(true);

            var vm = new ImportViewModel(projects, calibration, new FilePicker("P;1000;2050;101.5"), platform, platform);
            await vm.ChooseCommand.ExecuteAsync(null);
            Assert.True(vm.HasLocal);
            await vm.ImportCommand.ExecuteAsync(null);

            var p = Assert.Single(projects.Points);
            Assert.Equal(4724050, p.X, 1e-3);
            Assert.Equal(439000, p.Y, 1e-3);
            var (x, y) = calibration.ToLocal(p.X, p.Y)!.Value;
            Assert.Equal(1000, x, 1e-3);
            Assert.Equal(2050, y, 1e-3);
            Assert.Equal(101.5, calibration.ToLocalHeight(p.X, p.Y, p.EllipsoidalHeight!.Value)!.Value, 1e-3);
        }

        [Fact]
        public async Task A_known_point_is_measured_again_and_compared()
        {
            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("Контрола").FilePath);
            var (x, y) = Ccs2005.FromGeographic(42.7, 23.3);
            projects.AddPoint(Point("далече", x + 500, y));
            var known = projects.AddPoint(Point("РТ5", x - 0.03, y + 0.02) with { H = 548.0 });
            var phone = new PhoneGnss();
            var gnss = new GnssService(new NoBluetooth(), phone, new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var calibration = new CalibrationService(projects);
            await gnss.ConnectBuiltInAsync();
            await FeedUntil(phone, () => gnss.Snapshot.HasPosition);

            // The point the receiver stands on is suggested; the other can be chosen from its row.
            var vm = new CheckViewModel(gnss, Ntrip(gnss), projects, calibration, platform, platform, platform, platform, platform, platform);
            Assert.Equal(1, vm.SelectedPointIndex);
            vm.Select(projects.Points[0].Id);
            Assert.Equal(0, vm.SelectedPointIndex);
            vm.Select(known.Id);

            vm.HorizontalTolerance = "0";
            vm.MeasureCommand.Execute(null);
            Assert.Equal(Strings.CheckToleranceRange, vm.ErrorText);
            Assert.True(vm.IsIdle);

            // ΔX 3 cm, ΔY -2 cm, ΔH 550 - 1.8 - 548.0 = 20 cm.
            (vm.HorizontalTolerance, vm.VerticalTolerance, vm.Epochs, vm.MinimumFixIndex) = ("0,05", "0.25", "3", 0);
            vm.MeasureCommand.Execute(null);
            Assert.True(vm.IsMeasuring);
            await FeedUntil(phone, () => vm.HasResult);
            Assert.Equal(Strings.WithinTolerance, vm.VerdictText);
            Assert.Contains("+0.030", vm.DeltaText);
            Assert.Contains("-0.020", vm.DeltaText);
            Assert.Contains("+0.200", vm.DeltaText);

            vm.SaveCommand.Execute(null);
            Assert.True(vm.IsIdle);
            Assert.Equal(1, platform.Confirmations);
            Assert.Equal(2, projects.Points.Count);

            // A tighter height tolerance fails; discarding leaves only the saved one.
            vm.VerticalTolerance = "0.1";
            vm.MeasureCommand.Execute(null);
            await FeedUntil(phone, () => vm.HasResult);
            Assert.Equal(Strings.OutsideTolerance, vm.VerdictText);
            vm.DiscardCommand.Execute(null);

            var again = new CheckViewModel(gnss, Ntrip(gnss), projects, calibration, platform, platform, platform, platform, platform, platform);
            var row = Assert.Single(again.Items);
            Assert.Equal(("РТ5", 3), (row.Check.PointName, row.Check.Epochs));
            await again.DeleteCommand.ExecuteAsync(row);
            Assert.Single(again.Items);
            platform.Answers.Enqueue(true);
            await again.DeleteCommand.ExecuteAsync(row);
            Assert.Empty(again.Items);
            Assert.Empty(projects.Current!.GetChecks());
            await gnss.DisconnectAsync();
        }

        [Fact]
        public async Task A_control_measurement_uses_the_calibrated_heights_only()
        {
            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("Локална контрола").FilePath);
            var (x, y) = Ccs2005.FromGeographic(42.7, 23.3);
            var calibration = new CalibrationService(projects);
            calibration.AddFromSurveyPoint(Point("A", x, y) with { EllipsoidalHeight = 580 }, 1000, 2000, 100);
            calibration.AddFromSurveyPoint(Point("B", x + 100, y) with { EllipsoidalHeight = 580 }, 1100, 2000, 100);
            calibration.AddFromSurveyPoint(Point("C", x, y + 100) with { EllipsoidalHeight = 580 }, 1000, 2100, 100);
            calibration.SetEnabled(true);
            projects.AddPoint(Point("с височина", x, y) with { EllipsoidalHeight = 586.15 });
            var plain = projects.AddPoint(Point("без височина", x, y));

            var phone = new PhoneGnss();
            var gnss = new GnssService(new NoBluetooth(), phone, new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            await gnss.ConnectBuiltInAsync();
            var vm = new CheckViewModel(gnss, Ntrip(gnss), projects, calibration, platform, platform, platform, platform, platform, platform) { SelectedPointIndex = 0, Epochs = "1", MinimumFixIndex = 0 };
            Assert.Contains("X 1000.000  Y 2000.000  H 106.150", vm.KnownText);

            // Ground at 550 + 38 - 1.8 = 586.2, i.e. 106.2 local.
            vm.MeasureCommand.Execute(null);
            await FeedUntil(phone, () => vm.HasResult);
            Assert.Contains("106.200", vm.ResultText);
            Assert.Contains("+0.050", vm.DeltaText);
            vm.DiscardCommand.Execute(null);

            vm.Select(plain.Id);
            vm.MeasureCommand.Execute(null);
            await FeedUntil(phone, () => vm.HasResult);
            Assert.Equal(Strings.WithinTolerance, vm.VerdictText);
            Assert.EndsWith(Strings.HeightsNotCompared, vm.ResultText);
            await gnss.DisconnectAsync();
        }

        [Fact]
        public async Task A_point_is_recorded_from_the_averaged_epochs()
        {
            var projects = new ProjectService(platform, platform);
            var phone = new PhoneGnss();
            var gnss = new GnssService(new NoBluetooth(), phone, new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var vm = new RecordPointViewModel(gnss, Ntrip(gnss), projects, platform, platform, platform);
            vm.MeasureCommand.Execute(null);
            Assert.Equal(Strings.NoOpenProject, vm.ErrorText);
            projects.Open(projects.Create("Запис").FilePath);
            vm.MeasureCommand.Execute(null);
            Assert.Equal(Strings.NoConnectedReceiver, vm.ErrorText);
            await gnss.ConnectBuiltInAsync();
            projects.AddPoint(Point("7", 4_700_000, 400_000));
            vm.Name = "7";
            vm.MeasureCommand.Execute(null);
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.PointExists, "7"), vm.ErrorText);

            var closed = 0;
            vm.CloseRequested += (_, _) => closed++;
            (vm.Name, vm.Code, vm.AntennaHeight, vm.Epochs, vm.MinimumFixIndex) = ("8", "ОГР", "2,000", "2", 0);
            vm.MeasureCommand.Execute(null);
            await FeedUntil(phone, () => vm.HasResult);
            vm.RepeatCommand.Execute(null);
            Assert.True(vm.IsMeasuring);
            await FeedUntil(phone, () => vm.HasResult);
            vm.SaveCommand.Execute(null);

            Assert.Equal(1, closed);
            var p = projects.Points[1];
            Assert.Equal(("8", "ОГР", 2, 2.0), (p.Name, p.Code, p.Epochs, p.AntennaHeight));
            Assert.Equal(548, p.H!.Value, 1e-6);

            // The next point starts with the same settings.
            var next = new RecordPointViewModel(gnss, Ntrip(gnss), projects, platform, platform, platform);
            Assert.Equal(("9", "ОГР", "2.000", "2", 0), (next.Name, next.Code, next.AntennaHeight, next.Epochs, next.MinimumFixIndex));
            await gnss.DisconnectAsync();
        }

        [Fact]
        public async Task The_source_of_the_corrections_is_kept_and_reported()
        {
            // A caster that answers and sends the base station's position (message 1005, station 2003).
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var caster = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                await stream.ReadAtLeastAsync(new byte[4096], 16);
                await stream.WriteAsync("ICY 200 OK\r\n\r\n"u8.ToArray());
                await stream.WriteAsync(Convert.FromHexString("D300133ED7D30202980EDEEF34B4BD62AC0941986F33360B98"));
                await Task.Delay(TimeSpan.FromSeconds(10));
            });

            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("База").FilePath);
            projects.AddPoint(Point("далече", 4_700_000, 400_000));
            var feed = new NmeaFeedStream();
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var ntrip = Ntrip(gnss);
            await ntrip.SaveSettingsAsync(new NtripSettings { Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, Mountpoint = "SOFIA", SendGga = false, Version = NtripVersion.V1 });
            await gnss.ConnectAsync("rtk", _ => Task.FromResult<IGnssConnection>(new FeedConnection(feed)));
            await ntrip.StartAsync();
            for (var i = 0; i < 100 && ntrip.GetStats().Station is null; i++)
            {
                await Task.Delay(50);
            }

            Assert.Equal(2003, ntrip.GetStats().Station!.StationId);

            var vm = new CheckViewModel(gnss, ntrip, projects, new CalibrationService(projects), platform, platform, platform, platform, platform, platform) { SelectedPointIndex = 0, Epochs = "1" };
            vm.MeasureCommand.Execute(null);
            for (var i = 0; i < 100 && !vm.HasResult; i++)
            {
                feed.AddLine(Rtk(i));
                await Task.Delay(50);
            }

            vm.SaveCommand.Execute(null);
            var info = Assert.Single(projects.Current!.GetChecks()).Corrections!;
            Assert.Equal((1.5, "2003", "SOFIA"), (info.Age, info.StationId, info.Mountpoint));
            Assert.True(info.Baseline > 1_000_000);
            Assert.Contains("SOFIA", vm.Items[0].Details);

            // Without corrections through the phone only what the receiver says is kept.
            ntrip.Stop();
            for (var i = 0; i < 100 && ntrip.GetStats().State == NtripState.Receiving; i++)
            {
                await Task.Delay(50);
            }

            var record = new RecordPointViewModel(gnss, ntrip, projects, platform, platform, platform) { Name = "R", Epochs = "1" };
            record.MeasureCommand.Execute(null);
            for (var i = 0; i < 100 && !record.HasResult; i++)
            {
                feed.AddLine(Rtk(200 + i));
                await Task.Delay(50);
            }

            record.SaveCommand.Execute(null);
            Assert.Equal(new CorrectionInfo { Age = 1.5, StationId = "2003" }, projects.Points[^1].Corrections);

            platform.Answers.Enqueue(Strings.ReportHtml);
            await vm.ReportCommand.ExecuteAsync(null);
            platform.Answers.Enqueue(Strings.ReportCsv);
            await vm.ReportCommand.ExecuteAsync(null);
            await vm.ReportCommand.ExecuteAsync(null);
            Assert.Equal([".html", ".csv"], platform.Shared.Select(Path.GetExtension));
            Assert.Contains("SOFIA", await File.ReadAllTextAsync(platform.Shared[0]));
            await gnss.DisconnectAsync();
        }

        [Fact]
        public void The_map_view_is_remembered_between_starts()
        {
            // The first start: nothing stored.
            var store = new MapViewStore(platform);
            Assert.Null(store.Load());

            var view = new MapView(42.6525, 24.7578, 1.5, false, true);
            store.Save(view);
            Assert.Equal(view, new MapViewStore(platform).Load());

            // A receiver standing still moves the map by centimetres: not worth storing.
            store.Save(view with { Latitude = view.Latitude + 0.0000001 });
            Assert.Equal(view, new MapViewStore(platform).Load());

            // Switching following on is stored even if the map did not move.
            store.Save(view with { IsFollowing = true });
            Assert.True(new MapViewStore(platform).Load()!.IsFollowing);
        }

        [Fact]
        public void A_map_view_that_makes_no_sense_is_not_stored_or_restored()
        {
            var store = new MapViewStore(platform);
            store.Save(new MapView(double.NaN, 24.7, 1.5, true, true));
            store.Save(new MapView(42.6, 24.7, 0, true, true));
            Assert.Null(store.Load());

            platform.Set("map.latitude", 95.0);
            platform.Set("map.longitude", 24.7);
            platform.Set("map.resolution", 2.0);
            Assert.Null(store.Load());
        }

        [Fact]
        public void Track_records_the_positions_and_is_listed_after_stopping()
        {
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var tracks = new TrackService(gnss, platform, platform, NullLogger<TrackService>.Instance);
            var start = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

            // Not recording yet: nothing is kept.
            tracks.Add(Epoch(start, 42.7));
            Assert.Empty(tracks.Points);

            var path = tracks.Start(TrackSpacing.Every5Metres, start);
            Assert.True(tracks.IsRecording);
            tracks.Add(Epoch(start, 42.7));
            tracks.Add(Epoch(start.AddSeconds(1), 42.70001));
            tracks.Add(Epoch(start.AddSeconds(2), 42.7001));
            tracks.Add(GnssSnapshot.Empty);
            Assert.Equal(2, tracks.Points.Count);
            Assert.Equal(11.1, tracks.Length, 1);
            Assert.Empty(tracks.List());

            Assert.Equal(path, tracks.Stop());
            Assert.False(tracks.IsRecording);
            Assert.Equal(TrackSpacing.Every5Metres, tracks.LastSpacing);
            var saved = Assert.Single(tracks.List());
            Assert.Equal(path, saved.FilePath);
            Assert.Equal(2, tracks.Load(path).Count);

            tracks.Delete(path);
            Assert.Empty(tracks.List());
        }

        [Fact]
        public async Task Tracks_page_lists_shows_and_deletes_the_saved_tracks()
        {
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var tracks = new TrackService(gnss, platform, platform, NullLogger<TrackService>.Instance);
            var start = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
            tracks.Start(TrackSpacing.Every5Metres, start);
            tracks.Add(Epoch(start, 42.7));
            tracks.Add(Epoch(start.AddSeconds(2), 42.7001));
            var path = tracks.Stop();
            var vm = new TrackViewModel(tracks, gnss, platform, platform, platform, platform);

            // The menu opens the page.
            platform.Answers.Enqueue(string.Format(CultureInfo.CurrentCulture, Strings.SavedTracks, 1));
            await vm.MenuCommand.ExecuteAsync(null);
            Assert.Equal("tracks", Assert.Single(platform.Routes));

            await vm.RefreshSavedTracksAsync();
            var item = Assert.Single(vm.SavedTracks);
            Assert.Contains("11 m", item.Details);
            Assert.False(item.IsShown);

            // Showing goes back to the map with the line; showing again hides it.
            await vm.ShowSavedCommand.ExecuteAsync(item);
            Assert.Equal("..", platform.Routes[^1]);
            Assert.True(item.IsShown);
            Assert.Equal(path, vm.ShownPath);
            Assert.Equal(2, vm.Line.Count);
            await vm.ShowSavedCommand.ExecuteAsync(item);
            Assert.False(item.IsShown);
            Assert.Empty(vm.Line);

            await vm.ShareSavedCommand.ExecuteAsync(item);
            Assert.Equal(path, Assert.Single(platform.Shared));

            platform.Answers.Enqueue(true);
            await vm.DeleteSavedCommand.ExecuteAsync(item);
            Assert.Empty(vm.SavedTracks);
            Assert.Empty(tracks.List());
        }

        [Fact]
        public async Task A_line_is_staked_out_by_offset_and_station()
        {
            var projects = new ProjectService(platform, platform);
            projects.Open(projects.Create("Ос").FilePath);
            var calibration = new CalibrationService(projects);
            var phone = new PhoneGnss();
            var gnss = new GnssService(new NoBluetooth(), phone, new NoBackground(), Geoid(), NullLogger<GnssService>.Instance);
            var stakeout = new StakeoutService(gnss, calibration, platform, platform);
            var vm = new StakeoutViewModel(stakeout, projects, calibration, platform, platform);

            // A line 20 m long to the north, 2 m east of where the receiver will be.
            var (gx, gy) = Ccs2005.FromGeographic(42.7, 23.3);
            var a = projects.AddPoint(new SurveyPoint { Name = "A", X = gx - 10, Y = gy + 2, H = 548.0 });
            var b = projects.AddPoint(new SurveyPoint { Name = "B", X = gx + 10, Y = gy + 2, H = 549.0 });
            projects.AddFeature(new SurveyFeature { Name = "Ос 1", Kind = FeatureKind.Line, PointIds = [a.Id, b.Id] });
            Assert.Equal(["Ос 1"], vm.LineNames);

            vm.SelectedLineIndex = 0;
            Assert.True(vm.IsLine);
            Assert.False(vm.IsStation);
            Assert.NotNull(stakeout.Line);

            var epoch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stakeout.StateChanged += (_, _) =>
            {
                if (stakeout.State is not null)
                {
                    epoch.TrySetResult();
                }
            };
            await gnss.ConnectBuiltInAsync();
            phone.Feed.AddLine(NmeaWriter.Gga(DateTimeOffset.UtcNow, 42.7, 23.3, 550, 38, 8));
            await epoch.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var line = stakeout.State!.Line!;
            Assert.Equal(10, line.Station, 1e-3);
            Assert.Equal(-2, line.Offset, 1e-3);
            Assert.Equal("2.000 m", vm.DistanceText);
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.LeftOfLine, "2.000 m"), vm.Line1);
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.StationValue, "0+010.000"), vm.Line2);

            // The design height on the line is 548.5; the ground is 550 − 1.8 = 548.2.
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.Fill, "30.0 cm"), vm.HeightText);

            // A station on the line: the target is the point there; the line still gives the current station.
            vm.StationInput = "5";
            vm.OffsetInput = "-1";
            vm.StakeStationCommand.Execute(null);
            Assert.True(vm.IsStation);
            Assert.Equal(gx - 5, stakeout.Target!.GridX, 1e-6);
            Assert.Equal(gy + 1, stakeout.Target.GridY, 1e-6);
            Assert.Equal(548.25, stakeout.Target.ReceiverH!.Value, 1e-9);
            Assert.StartsWith(string.Format(CultureInfo.CurrentCulture, Strings.NowOnLine, "0+010.000", string.Empty).TrimEnd(), vm.StationText);

            vm.StepInput = "10";
            vm.NextStationCommand.Execute(null);
            Assert.Equal("15", vm.StationInput);
            vm.NextStationCommand.Execute(null);
            Assert.Equal("20", vm.StationInput);
            Assert.Equal(gx + 10, stakeout.Target!.GridX, 1e-6);

            vm.StationInput = "25";
            vm.StakeStationCommand.Execute(null);
            Assert.NotEmpty(vm.StationError);

            vm.BackToLineCommand.Execute(null);
            Assert.False(vm.IsStation);
            Assert.Null(stakeout.Target);

            // Choosing a point lets the line go.
            vm.SelectedPointIndex = 0;
            Assert.False(vm.IsLine);
            Assert.Equal(-1, vm.SelectedLineIndex);
        }

        [Fact]
        public void Log_file_rotates_and_exports_both_parts()
        {
            var provider = new FileLoggerProvider(Path.Combine(platform.AppDataDirectory, "logs", "geomap.log"));
            var log = provider.CreateLogger("GeoMap.Presentation.Services.GnssService");
            log.LogDebug("not written");
            log.LogWarning(new InvalidOperationException("boom"), "Connect to {Device} failed", "UM980");
            for (var i = 0; i < 6000; i++)
            {
                log.LogInformation("line {I} {Padding}", i, new string('x', 80));
            }

            Assert.True(File.Exists(provider.PreviousPath));
            Assert.True(new FileInfo(provider.FilePath).Length < 512 * 1024);

            var exported = Path.Combine(platform.AppDataDirectory, "export.txt");
            provider.Export(exported, "HEADER" + Environment.NewLine);
            var text = File.ReadAllText(exported);
            Assert.StartsWith("HEADER", text);
            Assert.Contains("WARN GnssService: Connect to UM980 failed", text);
            Assert.Contains("boom", text);
            Assert.Contains("line 5999 ", text);
            Assert.DoesNotContain("not written", text);
        }

        [Fact]
        public async Task The_geoid_model_gives_the_heights_of_the_receiver_and_is_kept_between_starts()
        {
            var geoid = Geoid();
            var phone = new PhoneGnss();
            var gnss = new GnssService(new NoBluetooth(), phone, new NoBackground(), geoid, NullLogger<GnssService>.Instance);
            var epochs = new List<GnssSnapshot>();
            gnss.SnapshotUpdated += (_, s) =>
            {
                lock (epochs)
                {
                    epochs.Add(s);
                }
            };

            // N rises 1 m per degree to the north: 44.7 at 42.7°.
            var isg = "lat min : 42\nlat max : 43\nlon min : 23\nlon max : 24\ndelta lat : 1\ndelta lon : 1\nnrows : 2\nncols : 2\nend_of_head\n45 45\n44 44\n";
            var model = await geoid.ImportAsync(new PickedFile("test.isg", () => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(isg)))));
            Assert.Equal("test", model.Name);
            Assert.True(geoid.IsEnabled);

            await gnss.ConnectBuiltInAsync();

            // The receiver: MSL 550 with its own separation 38, i.e. h = 588.
            phone.Feed.AddLine(NmeaWriter.Gga(DateTimeOffset.UtcNow, 42.7, 23.3, 550, 38, 8));
            var s = await NextEpoch(epochs, 1);
            Assert.Equal(588 - 44.7, s.AltitudeMsl!.Value, 1e-6);
            Assert.Equal(588, s.EllipsoidalHeight!.Value, 1e-6);
            Assert.Equal("test", s.HeightModel);
            Assert.Equal(588 - 44.7, gnss.Snapshot.AltitudeMsl!.Value, 1e-6);

            geoid.SetEnabled(false);
            phone.Feed.AddLine(NmeaWriter.Gga(DateTimeOffset.UtcNow, 42.7, 23.3, 550, 38, 8));
            s = await NextEpoch(epochs, 2);
            Assert.Equal(550, s.AltitudeMsl!.Value, 1e-6);
            Assert.Null(s.HeightModel);

            // Outside the model the receiver's height stays.
            geoid.SetEnabled(true);
            phone.Feed.AddLine(NmeaWriter.Gga(DateTimeOffset.UtcNow, 41.5, 23.3, 550, 38, 8));
            s = await NextEpoch(epochs, 3);
            Assert.Equal(550, s.AltitudeMsl!.Value, 1e-6);

            var again = Geoid();
            Assert.True(again.IsEnabled);
            Assert.Equal(44.7, again.Undulation(42.7, 23.3)!.Value, 1e-6);

            again.Remove();
            Assert.Null(again.Grid);
            Assert.Empty(Directory.GetFiles(Path.Combine(platform.AppDataDirectory, "geoid")));
            Assert.Null(Geoid().Grid);
        }

        private static async Task<GnssSnapshot> NextEpoch(List<GnssSnapshot> epochs, int count)
        {
            for (var i = 0; i < 250; i++)
            {
                lock (epochs)
                {
                    if (epochs.Count >= count)
                    {
                        return epochs[count - 1];
                    }
                }

                await Task.Delay(20);
            }

            throw new TimeoutException();
        }

        /// <summary>Sends epochs from one spot until something happens.</summary>
        /// <param name="phone">The receiver.</param>
        /// <param name="done">Whether it has happened.</param>
        /// <returns>A task that ends when it has.</returns>
        private static async Task FeedUntil(PhoneGnss phone, Func<bool> done)
        {
            var time = DateTimeOffset.UtcNow;
            for (var i = 0; i < 100; i++)
            {
                if (done())
                {
                    return;
                }

                phone.Feed.AddLine(NmeaWriter.Gga(time.AddSeconds(i), 42.7, 23.3, 550, 38, 8));
                await Task.Delay(50);
            }

            throw new TimeoutException();
        }

        /// <summary>A GGA with RTK Fixed, corrections 1.5 s old and station 2003.</summary>
        /// <param name="second">The second of the epoch.</param>
        /// <returns>The sentence.</returns>
        private static string Rtk(int second)
        {
            var body = $"GNGGA,12{second / 60:00}{second % 60:00}.00,4242.0000000,N,02318.0000000,E,4,20,0.6,550.000,M,38.000,M,1.5,2003";
            return $"${body}*{body.Aggregate(0, (x, c) => x ^ c):X2}";
        }

        private static GnssSnapshot Epoch(DateTimeOffset time, double latitude)
        {
            return new GnssSnapshot { ReceivedAt = time, Quality = FixQuality.Autonomous, Latitude = latitude, Longitude = 23.3, AltitudeMsl = 550 };
        }

        private static SurveyPoint Point(string name, double x, double y)
        {
            return new SurveyPoint { Name = name, X = x, Y = y, H = 500, StartedAt = DateTimeOffset.UtcNow };
        }

        private NtripService Ntrip(GnssService gnss)
        {
            return new NtripService(gnss, NullLogger<NtripService>.Instance, platform, platform);
        }

        private GeoidService Geoid()
        {
            return new GeoidService(platform, platform, NullLogger<GeoidService>.Instance);
        }

        /// <summary>A picker that always gives one text file.</summary>
        /// <param name="text">The file's text.</param>
        private sealed class FilePicker(string text) : IFilePickerService
        {
            /// <inheritdoc />
            public Task<PickedFile?> PickFileAsync(string title)
            {
                return Task.FromResult<PickedFile?>(new PickedFile("points.txt", () => Task.FromResult<Stream>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)))));
            }
        }

        private sealed class NoUsb : IUsbSerial
        {
            public bool IsAvailable => false;

            public IReadOnlyList<UsbDeviceInfo> GetDevices()
            {
                return [];
            }

            public Task<bool> EnsurePermissionAsync(UsbDeviceInfo device)
            {
                return Task.FromResult(false);
            }

            public Task<IGnssConnection> ConnectAsync(UsbDeviceInfo device, int baudRate, CancellationToken ct)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class NoBluetooth : IBluetoothConnector
        {
            public bool IsAvailable => false;

            public bool IsEnabled => false;

            public Task<bool> EnsurePermissionAsync()
            {
                return Task.FromResult(false);
            }

            public IReadOnlyList<BluetoothDeviceInfo> GetPairedDevices()
            {
                return [];
            }

            public Task<IGnssConnection> ConnectAsync(BluetoothDeviceInfo device, CancellationToken ct)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class PhoneGnss : IBuiltInGnss
        {
            public NmeaFeedStream Feed { get; } = new();

            public bool IsAvailable => true;

            public bool IsEnabled => true;

            public Task<bool> EnsurePermissionAsync()
            {
                return Task.FromResult(true);
            }

            public Task<IGnssConnection> OpenAsync(CancellationToken ct)
            {
                return Task.FromResult<IGnssConnection>(new FeedConnection(Feed));
            }
        }

        private sealed class FeedConnection(Stream input) : IGnssConnection
        {
            public string Name => "phone";

            public Stream Input { get; } = input;

            public Stream Output { get; } = Stream.Null;

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }

        private sealed class NoBackground : IBackgroundExecution
        {
            public bool UsesLocation { get; private set; }

            public void Start(bool usesLocation)
            {
                UsesLocation = usesLocation;
            }

            public void Stop()
            {
            }
        }
    }
}
