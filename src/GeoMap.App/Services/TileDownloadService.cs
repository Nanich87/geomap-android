using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BruTile;
using GeoMap.App.Views;
using GeoMap.Core.Tiles;
using Microsoft.Maui.ApplicationModel;

namespace GeoMap.App.Services
{
    /// <summary>
    /// Downloads the tiles of an area into a WMS layer's cache, so the layer works offline. Only for WMS layers: the OSM,
    /// OpenTopoMap and OSMF imagery (MAF orthophoto) tile policies forbid bulk downloads. Progress goes to the layer's status line.
    /// </summary>
    public sealed class TileDownloadService(MapLayersService layers, TileCacheService cache)
    {
        public const int MaxTiles = 30000;
        private const int Parallel = 4;

        private readonly Dictionary<string, CancellationTokenSource> jobs = [];

        /// <summary>Whether a download runs for this layer.</summary>
        public bool IsRunning(string overlayId)
        {
            return jobs.ContainsKey(overlayId);
        }

        /// <summary>Stops the download for this layer.</summary>
        public void Cancel(string overlayId)
        {
            if (jobs.TryGetValue(overlayId, out var cts))
            {
                cts.Cancel();
            }
        }

        /// <summary>Runs in the background; call on the main thread.</summary>
        public void Start(MapOverlay overlay, (double MinLon, double MinLat, double MaxLon, double MaxLat) box, int minZoom, int maxZoom)
        {
            if (jobs.ContainsKey(overlay.Id))
            {
                return;
            }

            var cts = new CancellationTokenSource();
            jobs[overlay.Id] = cts;
            _ = RunAsync(overlay, box, minZoom, maxZoom, cts.Token).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() =>
            {
                jobs.Remove(overlay.Id);
                layers.SetStatus(overlay.Id, layers.Status(overlay.Id)); // refresh the menu state
            }), TaskScheduler.Default);
        }

        /// <summary>
        /// Downloads the missing tiles of the box, 4 at a time, reporting progress on the layer's status line.
        /// </summary>
        private async Task RunAsync(MapOverlay overlay, (double, double, double, double) box, int minZoom, int maxZoom, CancellationToken ct)
        {
            var source = MapLayerFactory.WmsSource(overlay, cache);
            var store = cache.Cache(MapLayerFactory.CacheKey(overlay), overlay.Title);
            var tiles = TileMath.Tiles(box, minZoom, maxZoom).ToList();
            int done = 0, skipped = 0, failed = 0;
            long bytes = 0;
            var lastReport = DateTime.MinValue;

            void Report(bool force = false)
            {
                if (!force && DateTime.UtcNow - lastReport < TimeSpan.FromMilliseconds(500))
                {
                    return;
                }

                lastReport = DateTime.UtcNow;
                var text = $"Изтегляне {done}/{tiles.Count} (zoom {minZoom}–{maxZoom}), {bytes / 1024.0 / 1024:0.0} MB" +
                           (failed > 0 ? $", грешки {failed}" : "");
                MainThread.BeginInvokeOnMainThread(() => layers.SetStatus(overlay.Id, text));
            }

            try
            {
                await System.Threading.Tasks.Parallel.ForEachAsync(tiles,
                    new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = ct },
                    async (t, token) =>
                    {
                        if (store.Has(t.Z, t.X, t.Y))
                        {
                            Interlocked.Increment(ref skipped);
                        }
                        else
                        {
                            try
                            {
                                var info = new TileInfo { Index = new TileIndex(t.X, t.Y, t.Z), Extent = MapLayerFactory.TileExtent(t.Z, t.X, t.Y) };
                                // HttpTileSource stores the tile in the layer's cache itself.
                                var data = await source.GetTileAsync(layers.Http, info, token);
                                if (data is null || !TileCacheService.IsImage(data))
                                {
                                    Interlocked.Increment(ref failed);
                                }
                                else
                                {
                                    Interlocked.Add(ref bytes, data.Length);
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception)
                            {
                                Interlocked.Increment(ref failed);
                            }
                        }

                        Interlocked.Increment(ref done);
                        Report();
                    });
                var (count, size) = store.Stats();
                var summary = $"Изтеглени {done - skipped - failed} нови плочки (вече имаше {skipped}" +
                              (failed > 0 ? $", грешки {failed}" : "") + $"). Офлайн: {count} плочки, {size / 1024.0 / 1024:0.0} MB";
                MainThread.BeginInvokeOnMainThread(() => layers.SetStatus(overlay.Id, summary));
            }
            catch (OperationCanceledException)
            {
                MainThread.BeginInvokeOnMainThread(() => layers.SetStatus(overlay.Id, $"Изтеглянето е спряно на {done}/{tiles.Count}."));
            }
        }
    }
}
