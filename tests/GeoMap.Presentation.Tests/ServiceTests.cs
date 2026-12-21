namespace GeoMap.Presentation.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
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
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), NullLogger<GnssService>.Instance);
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
            var gnss = new GnssService(new NoBluetooth(), phone, background, NullLogger<GnssService>.Instance);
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
        public void Track_records_the_positions_and_is_listed_after_stopping()
        {
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), NullLogger<GnssService>.Instance);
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
            var gnss = new GnssService(new NoBluetooth(), new PhoneGnss(), new NoBackground(), NullLogger<GnssService>.Instance);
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

        private static GnssSnapshot Epoch(DateTimeOffset time, double latitude)
        {
            return new GnssSnapshot { ReceivedAt = time, Quality = FixQuality.Autonomous, Latitude = latitude, Longitude = 23.3, AltitudeMsl = 550 };
        }

        private static SurveyPoint Point(string name, double x, double y)
        {
            return new SurveyPoint { Name = name, X = x, Y = y, H = 500, StartedAt = DateTimeOffset.UtcNow };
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
