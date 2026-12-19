namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using BruTile;
    using GeoMap.Core.Tiles;
    using GeoMap.Presentation.Resources;

    /// <summary>
    /// Downloads the tiles of an area into a WMS layer's cache, so the layer works offline. Only for WMS layers: the OSM,
    /// OpenTopoMap and OSMF imagery (MAF orthophoto) tile policies forbid bulk downloads. Progress goes to the layer's status line.
    /// </summary>
    /// <param name="layers">The layers, whose status lines show the progress.</param>
    /// <param name="cache">The tile caches.</param>
    /// <param name="uiThread">Runs the status updates on the UI thread.</param>
    public sealed class TileDownloadService(MapLayersService layers, TileCacheService cache, IUiThread uiThread)
    {
        public const int MaxTiles = 30000;
        private const int Parallel = 4;

        private readonly Dictionary<string, CancellationTokenSource> jobs = [];

        /// <summary>Whether a download runs for this layer.</summary>
        /// <param name="overlayId">The layer's ID.</param>
        /// <returns>True while it downloads.</returns>
        public bool IsRunning(string overlayId)
        {
            return jobs.ContainsKey(overlayId);
        }

        /// <summary>Stops the download for this layer.</summary>
        /// <param name="overlayId">The layer's ID.</param>
        public void Cancel(string overlayId)
        {
            if (jobs.TryGetValue(overlayId, out var cts))
            {
                cts.Cancel();
            }
        }

        /// <summary>Runs in the background; call on the main thread.</summary>
        /// <param name="overlay">The WMS layer.</param>
        /// <param name="box">The area in lon/lat.</param>
        /// <param name="minZoom">The first zoom level.</param>
        /// <param name="maxZoom">The last zoom level.</param>
        public void Start(MapOverlay overlay, (double MinLon, double MinLat, double MaxLon, double MaxLat) box, int minZoom, int maxZoom)
        {
            if (jobs.ContainsKey(overlay.Id))
            {
                return;
            }

            var cts = new CancellationTokenSource();
            jobs[overlay.Id] = cts;
            _ = RunAsync(overlay, box, minZoom, maxZoom, cts.Token).ContinueWith(
                _ => uiThread.Post(() => Finished(overlay.Id)),
                TaskScheduler.Default);
        }

        /// <summary>
        /// Downloads the missing tiles of the box, 4 at a time, reporting progress on the layer's status line.
        /// </summary>
        /// <param name="overlay">The WMS layer.</param>
        /// <param name="box">The area in lon/lat.</param>
        /// <param name="minZoom">The first zoom level.</param>
        /// <param name="maxZoom">The last zoom level.</param>
        /// <param name="ct">Stops the download.</param>
        private async Task RunAsync(MapOverlay overlay, (double, double, double, double) box, int minZoom, int maxZoom, CancellationToken ct)
        {
            var source = TileSources.WmsSource(overlay, cache);
            var store = cache.Cache(TileSources.CacheKey(overlay), overlay.Title);
            var tiles = TileMath.Tiles(box, minZoom, maxZoom).ToList();
            var progress = new DownloadProgress();

            try
            {
                await System.Threading.Tasks.Parallel.ForEachAsync(
                    tiles,
                    new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = ct },
                    async (t, token) =>
                    {
                        if (store.Has(t.Z, t.X, t.Y))
                        {
                            Interlocked.Increment(ref progress.Skipped);
                        }
                        else
                        {
                            try
                            {
                                var info = new TileInfo { Index = new TileIndex(t.X, t.Y, t.Z), Extent = TileSources.TileExtent(t.Z, t.X, t.Y) };

                                // HttpTileSource stores the tile in the layer's cache itself.
                                var data = await source.GetTileAsync(layers.Http, info, token);
                                if (data is null || !TileCacheService.IsImage(data))
                                {
                                    Interlocked.Increment(ref progress.Failed);
                                }
                                else
                                {
                                    Interlocked.Add(ref progress.Bytes, data.Length);
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception)
                            {
                                Interlocked.Increment(ref progress.Failed);
                            }
                        }

                        Interlocked.Increment(ref progress.Done);
                        ReportProgress(overlay.Id, progress, tiles.Count, minZoom, maxZoom);
                    });
                var (count, size) = store.Stats();
                var summary = string.Format(CultureInfo.CurrentCulture, Strings.DownloadedTiles, progress.Done - progress.Skipped - progress.Failed, progress.Skipped) +
                              (progress.Failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.ErrorCountSuffix, progress.Failed) : string.Empty) +
                              string.Format(CultureInfo.CurrentCulture, Strings.OfflineSummary, count, size / 1024.0 / 1024);
                uiThread.Post(() => layers.SetStatus(overlay.Id, summary));
            }
            catch (OperationCanceledException)
            {
                uiThread.Post(() => layers.SetStatus(overlay.Id, string.Format(CultureInfo.CurrentCulture, Strings.DownloadStopped, progress.Done, tiles.Count)));
            }
        }

        /// <summary>Forgets a finished or stopped download and refreshes the layer's menu state.</summary>
        /// <param name="overlayId">The layer whose download ended.</param>
        private void Finished(string overlayId)
        {
            jobs.Remove(overlayId);
            layers.SetStatus(overlayId, layers.Status(overlayId));
        }

        /// <summary>Shows the progress on the layer's status line, at most twice a second.</summary>
        /// <param name="overlayId">The layer being downloaded.</param>
        /// <param name="progress">The counters of the download.</param>
        /// <param name="total">The number of tiles in the area.</param>
        /// <param name="minZoom">The first zoom level downloaded.</param>
        /// <param name="maxZoom">The last zoom level downloaded.</param>
        private void ReportProgress(string overlayId, DownloadProgress progress, int total, int minZoom, int maxZoom)
        {
            if (!progress.TryStartReport())
            {
                return;
            }

            var text = string.Format(CultureInfo.CurrentCulture, Strings.DownloadProgress, progress.Done, total, minZoom, maxZoom, progress.Bytes / 1024.0 / 1024) +
                       (progress.Failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.ErrorCountSuffix, progress.Failed) : string.Empty);
            uiThread.Post(() => layers.SetStatus(overlayId, text));
        }

        /// <summary>The counters of one download, updated by the parallel workers with <see cref="Interlocked"/>.</summary>
        private sealed class DownloadProgress
        {
            /// <summary>Tiles handled so far, whatever the outcome.</summary>
            public int Done;

            /// <summary>Tiles that were already in the cache.</summary>
            public int Skipped;

            /// <summary>Tiles that could not be downloaded or were not images.</summary>
            public int Failed;

            /// <summary>Bytes downloaded.</summary>
            public long Bytes;

            private long lastReportTicks;

            /// <summary>Whether half a second has passed since the last report; if so, this call is the new last report.</summary>
            /// <returns>True when the progress should be shown now.</returns>
            public bool TryStartReport()
            {
                var now = DateTime.UtcNow.Ticks;
                var last = Interlocked.Read(ref lastReportTicks);

                if (now - last < TimeSpan.TicksPerMillisecond * 500)
                {
                    return false;
                }

                return Interlocked.CompareExchange(ref lastReportTicks, now, last) == last;
            }
        }
    }
}
