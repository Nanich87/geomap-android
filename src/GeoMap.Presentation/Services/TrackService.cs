namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Tracks;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Records the receiver's positions as GPX tracks, one file per track in the tracks folder. A track keeps
    /// recording while the receiver is away and goes on when it comes back.
    /// </summary>
    public sealed class TrackService
    {
        private const string SpacingKey = "track.spacing";

        private readonly IAppEnvironment environment;
        private readonly ISettings settings;
        private readonly ILogger<TrackService> logger;
        private readonly object sync = new();
        private readonly List<TrackPoint> points = [];

        private GpxTrackWriter? writer;
        private TrackFilter? filter;

        /// <summary>Creates the service; it records only when started.</summary>
        /// <param name="gnss">The receiver, whose epochs are recorded.</param>
        /// <param name="environment">Where the app keeps its files.</param>
        /// <param name="settings">Remembers the last spacing.</param>
        /// <param name="logger">The log.</param>
        public TrackService(GnssService gnss, IAppEnvironment environment, ISettings settings, ILogger<TrackService> logger)
        {
            this.environment = environment;
            this.settings = settings;
            this.logger = logger;
            Directory = Path.Combine(environment.AppDataDirectory, "tracks");
            gnss.SnapshotUpdated += (_, s) => Add(s);
        }

        /// <summary>Raised when recording starts or stops, or a point is added; on any thread.</summary>
        public event EventHandler? Changed;

        /// <summary>The folder of the track files.</summary>
        public string Directory { get; }

        /// <summary>Whether a track is being recorded.</summary>
        public bool IsRecording => writer is not null;

        /// <summary>The file of the track being recorded.</summary>
        public string? CurrentPath { get; private set; }

        /// <summary>The length of the track being recorded, metres.</summary>
        public double Length { get; private set; }

        /// <summary>The spacing chosen last, offered first the next time.</summary>
        public TrackSpacing LastSpacing =>
            Enum.TryParse<TrackSpacing>(settings.Get(SpacingKey, string.Empty), out var s) ? s : TrackSpacing.EverySecond;

        /// <summary>A copy of the points of the track being recorded.</summary>
        public IReadOnlyList<TrackPoint> Points
        {
            get
            {
                lock (sync)
                {
                    return [.. points];
                }
            }
        }

        /// <summary>Starts a new track; one being recorded is saved first.</summary>
        /// <param name="spacing">How often to take a point.</param>
        /// <param name="now">The start time; the file is named after it.</param>
        /// <returns>The new track's file.</returns>
        public string Start(TrackSpacing spacing, DateTimeOffset now)
        {
            lock (sync)
            {
                StopCore();
                System.IO.Directory.CreateDirectory(Directory);
                var local = now.ToLocalTime();
                var path = Path.Combine(Directory, local.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".gpx");
                writer = new GpxTrackWriter(path, "GeoMap " + local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), "GeoMap " + environment.AppVersion, now);
                filter = new TrackFilter(spacing);
                CurrentPath = path;
                Length = 0;
                points.Clear();
                settings.Set(SpacingKey, spacing.ToString());
                logger.LogInformation("Track started: {Path}, {Spacing}", path, spacing);
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return CurrentPath!;
        }

        /// <summary>Saves and closes the track being recorded.</summary>
        /// <returns>The saved file, or null when nothing was recorded.</returns>
        public string? Stop()
        {
            string? path;
            lock (sync)
            {
                path = CurrentPath;
                StopCore();
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return path;
        }

        /// <summary>The saved tracks, newest first; files left open by a killed app are closed first.</summary>
        /// <returns>The tracks.</returns>
        public IReadOnlyList<TrackInfo> List()
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return [];
            }

            var current = CurrentPath;
            var list = new List<TrackInfo>();
            foreach (var path in System.IO.Directory.GetFiles(Directory, "*.gpx"))
            {
                if (path == current)
                {
                    continue;
                }

                try
                {
                    GpxTrackWriter.Close(path);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not close the track {Path}", path);
                }

                var info = new FileInfo(path);
                list.Add(new TrackInfo(path, Path.GetFileNameWithoutExtension(path).Replace('_', ' '), info.LastWriteTime, info.Length));
            }

            return [.. list.OrderByDescending(t => t.Name, StringComparer.Ordinal)];
        }

        /// <summary>Reads a saved track's points.</summary>
        /// <param name="path">The GPX file.</param>
        /// <returns>The points.</returns>
        public IReadOnlyList<TrackPoint> Load(string path)
        {
            using var stream = File.OpenRead(path);
            return GpxReader.Read(stream).Points;
        }

        /// <summary>Deletes a saved track; the one being recorded is left alone.</summary>
        /// <param name="path">The GPX file.</param>
        public void Delete(string path)
        {
            if (path != CurrentPath)
            {
                File.Delete(path);
            }
        }

        /// <summary>Adds a receiver's epoch to the track when recording and the filter takes it.</summary>
        /// <param name="s">The epoch.</param>
        internal void Add(GnssSnapshot s)
        {
            if (TrackPoint.From(s) is not TrackPoint point)
            {
                return;
            }

            lock (sync)
            {
                if (writer is null || filter is null || !filter.Accept(point))
                {
                    return;
                }

                try
                {
                    writer.Add(point);
                }
                catch (IOException ex)
                {
                    logger.LogWarning(ex, "Could not write the track point");
                    return;
                }

                if (points.Count > 0)
                {
                    Length += TrackFilter.Distance(points[^1], point);
                }

                points.Add(point);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Closes the file; the caller holds the lock.</summary>
        private void StopCore()
        {
            if (writer is null)
            {
                return;
            }

            try
            {
                writer.Dispose();
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Could not close the track");
            }

            logger.LogInformation("Track saved: {Path}, {Count} points", CurrentPath, points.Count);
            writer = null;
            filter = null;
            CurrentPath = null;
        }
    }
}
