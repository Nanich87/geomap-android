namespace GeoMap.Presentation.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Ntrip;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Services;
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
            var gnss = new GnssService(new NoBluetooth(), new NoBackground(), NullLogger<GnssService>.Instance);
            var ntrip = new NtripService(gnss, NullLogger<NtripService>.Instance, platform, platform);
            await ntrip.SaveSettingsAsync(new NtripSettings { Host = "caster.example", Mountpoint = "BG01", Username = "u", Password = "secret" });

            var reloaded = new NtripService(gnss, NullLogger<NtripService>.Instance, platform, platform);
            Assert.Equal("caster.example", reloaded.Settings.Host);
            Assert.Equal("BG01", reloaded.Settings.Mountpoint);
            Assert.Equal(string.Empty, reloaded.Settings.Password);
            Assert.Equal("secret", await reloaded.GetPasswordAsync());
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

        private sealed class NoBackground : IBackgroundExecution
        {
            public void Start()
            {
            }

            public void Stop()
            {
            }
        }
    }
}
