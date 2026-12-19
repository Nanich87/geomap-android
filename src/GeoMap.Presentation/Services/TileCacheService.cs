namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using BruTile;
    using BruTile.Cache;
    using GeoMap.Data;

    /// <summary>
    /// Map tiles on the device, as MBTiles files: one cache per base map and per WMS layer (in AppData/tiles), and the
    /// MBTiles files the user imported (in AppData/mbtiles). Base map caches keep the tiles that were viewed and are trimmed
    /// to <see cref="BasemapLimitBytes"/>; WMS caches also hold downloaded areas and are not trimmed.
    /// </summary>
    public sealed class TileCacheService
    {
        public const long BasemapLimitBytes = 300L * 1024 * 1024;

        private readonly Dictionary<string, MbTiles> open = [];
        private readonly HashSet<string> pruned = [];
        private readonly object sync = new();
        private readonly IAppEnvironment environment;

        /// <summary>Creates the cache folders and removes caches of base maps that are no longer offered.</summary>
        /// <param name="environment">Where the app keeps its files.</param>
        public TileCacheService(IAppEnvironment environment)
        {
            this.environment = environment;
            CacheDirectory = Path.Combine(environment.AppDataDirectory, "tiles");
            ImportDirectory = Path.Combine(environment.AppDataDirectory, "mbtiles");
            Directory.CreateDirectory(CacheDirectory);
            Directory.CreateDirectory(ImportDirectory);
            Delete(CachePath("imagery")); // Esri tiles from before the switch to the MAF orthophoto
        }

        /// <summary>The folder with the tile caches (one MBTiles file per base map or WMS layer).</summary>
        public string CacheDirectory { get; }

        /// <summary>The folder with imported MBTiles files.</summary>
        public string ImportDirectory { get; }

        /// <summary>Whether the bytes are a PNG, JPEG, WebP or GIF image (not a WMS error page).</summary>
        /// <param name="d">The bytes.</param>
        /// <returns>True for an image.</returns>
        public static bool IsImage(byte[] d)
        {
            return d.Length > 8 && (
                (d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47) || // PNG
                (d[0] == 0xFF && d[1] == 0xD8) ||                                 // JPEG
                (d[0] == 0x52 && d[1] == 0x49 && d[2] == 0x46 && d[3] == 0x46) || // RIFF (WebP)
                (d[0] == 0x47 && d[1] == 0x49 && d[2] == 0x46));                  // GIF
        }

        /// <summary>The cache file for a key.</summary>
        /// <param name="key">The cache's key.</param>
        /// <returns>The file's path.</returns>
        public string CachePath(string key)
        {
            return Path.Combine(CacheDirectory, key + ".mbtiles");
        }

        /// <summary>The cache file for a key ("osm", "imagery", "topo", "wms-…"), created on first use.</summary>
        /// <param name="key">The cache's key.</param>
        /// <param name="name">The name for the file's metadata.</param>
        /// <returns>The open file.</returns>
        public MbTiles Cache(string key, string name)
        {
            var path = CachePath(key);
            MbTiles m;
            lock (sync)
            {
                if (!open.TryGetValue(path, out m!))
                {
                    open[path] = m = MbTiles.OpenOrCreate(path, name);
                }
            }

            if (!key.StartsWith("wms-", StringComparison.Ordinal) && pruned.Add(key))
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        m.Prune(BasemapLimitBytes * 5 / 6);
                    }
                    catch (Exception)
                    {
                        // Pruning is best effort; the cache only grows until the next start.
                    }
                });
            }

            return m;
        }

        /// <summary>An imported MBTiles file, read only.</summary>
        /// <param name="path">The file.</param>
        /// <returns>The open file.</returns>
        public MbTiles Imported(string path)
        {
            lock (sync)
            {
                if (!open.TryGetValue(path, out var m))
                {
                    open[path] = m = MbTiles.Open(path, readOnly: true);
                }

                return m;
            }
        }

        /// <summary>A BruTile cache over an MBTiles file. Tiles older than <paramref name="maxAge"/> are fetched again when
        /// online; offline they are still shown.</summary>
        /// <param name="key">The cache's key.</param>
        /// <param name="name">The name for the file's metadata.</param>
        /// <param name="maxAge">How long a tile stays fresh.</param>
        /// <returns>The cache.</returns>
        public IPersistentCache<byte[]> PersistentCache(string key, string name, TimeSpan maxAge)
        {
            return new MbTilesCache(Cache(key, name), maxAge, environment);
        }

        /// <summary>Closes a file if it is open.</summary>
        /// <param name="path">The file.</param>
        public void Close(string path)
        {
            lock (sync)
            {
                if (open.Remove(path, out var m))
                {
                    m.Dispose();
                }
            }
        }

        /// <summary>Closes and deletes a file (a removed layer's cache, or an imported MBTiles).</summary>
        /// <param name="path">The file.</param>
        public void Delete(string path)
        {
            Close(path);
            foreach (var f in new[] { path, path + "-wal", path + "-shm" })
            {
                try
                {
                    File.Delete(f);
                }
                catch (IOException)
                {
                    // The file is in use or already gone; the next start tries again.
                }
            }
        }

        /// <summary>The size of all tile caches, bytes.</summary>
        /// <returns>The size.</returns>
        public long CacheBytes()
        {
            return Directory.EnumerateFiles(CacheDirectory).Sum(f => new FileInfo(f).Length);
        }

        /// <summary>The size of all imported MBTiles files, bytes.</summary>
        /// <returns>The size.</returns>
        public long ImportedBytes()
        {
            return Directory.EnumerateFiles(ImportDirectory).Sum(f => new FileInfo(f).Length);
        }

        /// <summary>Empties every cache (downloaded WMS areas too). Imported MBTiles stay.</summary>
        public void ClearCaches()
        {
            foreach (var f in Directory.EnumerateFiles(CacheDirectory, "*.mbtiles"))
            {
                lock (sync)
                {
                    if (open.TryGetValue(f, out var m))
                    {
                        m.Clear();
                        continue;
                    }
                }

                Delete(f);
            }
        }

        /// <summary>
        /// A Mapsui/BruTile tile cache in an MBTiles file; tiles older than <paramref name="maxAge"/> are fetched again
        /// when online.
        /// </summary>
        /// <param name="m">The open file.</param>
        /// <param name="maxAge">How long a tile stays fresh.</param>
        /// <param name="environment">Tells whether the phone is online.</param>
        private sealed class MbTilesCache(MbTiles m, TimeSpan maxAge, IAppEnvironment environment) : IPersistentCache<byte[]>
        {
            /// <summary>Stores a downloaded tile, unless it is not an image.</summary>
            /// <param name="index">The tile's position.</param>
            /// <param name="tile">The bytes.</param>
            public void Add(TileIndex index, byte[] tile)
            {
                // A WMS error comes back as XML with status 200: never keep it as a tile.
                if (!IsImage(tile))
                {
                    return;
                }

                try
                {
                    m.Put(index.Level, index.Col, index.Row, tile);
                }
                catch (Exception)
                {
                    // Closed or full: the map still shows the downloaded tile.
                }
            }

            /// <summary>Removes a tile.</summary>
            /// <param name="index">The tile's position.</param>
            public void Remove(TileIndex index)
            {
                try
                {
                    m.Remove(index.Level, index.Col, index.Row);
                }
                catch (Exception)
                {
                    // The cache file was closed while the layer was being removed.
                }
            }

            /// <summary>A cached tile; null when missing, or when old and the phone is online.</summary>
            /// <param name="index">The tile's position.</param>
            /// <returns>The bytes, or null.</returns>
            public byte[]? Find(TileIndex index)
            {
                try
                {
                    if (m.GetWithAge(index.Level, index.Col, index.Row) is not { } t)
                    {
                        return null;
                    }

                    if (t.Updated is DateTimeOffset u && DateTimeOffset.UtcNow - u > maxAge && environment.IsOnline)
                    {
                        return null; // stale and we can refresh it
                    }

                    return t.Data;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }
    }
}
