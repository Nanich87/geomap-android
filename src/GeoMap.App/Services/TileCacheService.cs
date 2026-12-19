using BruTile;
using BruTile.Cache;
using GeoMap.Data;

namespace GeoMap.App.Services;

/// <summary>
/// Map tiles on the device, as MBTiles files: one cache per base map and per WMS layer (in AppData/tiles), and the
/// MBTiles files the user imported (in AppData/mbtiles). Base map caches keep the tiles that were viewed and are trimmed
/// to <see cref="BasemapLimitBytes"/>; WMS caches also hold downloaded areas and are not trimmed.
/// </summary>
public sealed class TileCacheService
{
    public const long BasemapLimitBytes = 300L * 1024 * 1024;

    private readonly Dictionary<string, MbTiles> _open = [];
    private readonly HashSet<string> _pruned = [];
    private readonly object _lock = new();

    public string CacheDirectory { get; } = Path.Combine(FileSystem.AppDataDirectory, "tiles");
    public string ImportDirectory { get; } = Path.Combine(FileSystem.AppDataDirectory, "mbtiles");

    public TileCacheService()
    {
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(ImportDirectory);
        Delete(CachePath("imagery")); // Esri tiles from before the switch to the MAF orthophoto
    }

    public string CachePath(string key) => Path.Combine(CacheDirectory, key + ".mbtiles");

    /// <summary>The cache file for a key ("osm", "imagery", "topo", "wms-…"), created on first use.</summary>
    public MbTiles Cache(string key, string name)
    {
        var path = CachePath(key);
        MbTiles m;
        lock (_lock)
        {
            if (!_open.TryGetValue(path, out m!))
                _open[path] = m = MbTiles.OpenOrCreate(path, name);
        }
        if (!key.StartsWith("wms-", StringComparison.Ordinal) && _pruned.Add(key))
            _ = Task.Run(() =>
            {
                try { m.Prune(BasemapLimitBytes * 5 / 6); }
                catch (Exception) { }
            });
        return m;
    }

    /// <summary>An imported MBTiles file, read only.</summary>
    public MbTiles Imported(string path)
    {
        lock (_lock)
        {
            if (!_open.TryGetValue(path, out var m))
                _open[path] = m = MbTiles.Open(path, readOnly: true);
            return m;
        }
    }

    /// <summary>A BruTile cache over an MBTiles file. Tiles older than <paramref name="maxAge"/> are fetched again when
    /// online; offline they are still shown.</summary>
    public IPersistentCache<byte[]> PersistentCache(string key, string name, TimeSpan maxAge) => new MbTilesCache(Cache(key, name), maxAge);

    public void Close(string path)
    {
        lock (_lock)
        {
            if (_open.Remove(path, out var m))
                m.Dispose();
        }
    }

    /// <summary>Closes and deletes a file (a removed layer's cache, or an imported MBTiles).</summary>
    public void Delete(string path)
    {
        Close(path);
        foreach (var f in new[] { path, path + "-wal", path + "-shm" })
            try { File.Delete(f); }
            catch (IOException) { }
    }

    public long CacheBytes() => Directory.EnumerateFiles(CacheDirectory).Sum(f => new FileInfo(f).Length);

    public long ImportedBytes() => Directory.EnumerateFiles(ImportDirectory).Sum(f => new FileInfo(f).Length);

    /// <summary>Empties every cache (downloaded WMS areas too). Imported MBTiles stay.</summary>
    public void ClearCaches()
    {
        foreach (var f in Directory.EnumerateFiles(CacheDirectory, "*.mbtiles"))
        {
            lock (_lock)
                if (_open.TryGetValue(f, out var m))
                {
                    m.Clear();
                    continue;
                }
            Delete(f);
        }
    }

    public static bool IsImage(byte[] d) =>
        d.Length > 8 && (
            (d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47) || // PNG
            (d[0] == 0xFF && d[1] == 0xD8) ||                                 // JPEG
            (d[0] == 0x52 && d[1] == 0x49 && d[2] == 0x46 && d[3] == 0x46) || // RIFF (WebP)
            (d[0] == 0x47 && d[1] == 0x49 && d[2] == 0x46));                  // GIF

    private sealed class MbTilesCache(MbTiles m, TimeSpan maxAge) : IPersistentCache<byte[]>
    {
        public void Add(TileIndex index, byte[] tile)
        {
            // A WMS error comes back as XML with status 200: never keep it as a tile.
            if (!IsImage(tile))
                return;
            try { m.Put(index.Level, index.Col, index.Row, tile); }
            catch (Exception) { } // closed or full: the map still shows the downloaded tile
        }

        public void Remove(TileIndex index)
        {
            try { m.Remove(index.Level, index.Col, index.Row); }
            catch (Exception) { }
        }

        public byte[]? Find(TileIndex index)
        {
            try
            {
                if (m.GetWithAge(index.Level, index.Col, index.Row) is not { } t)
                    return null;
                if (t.Updated is { } u && DateTimeOffset.UtcNow - u > maxAge &&
                    Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
                    return null; // stale and we can refresh it
                return t.Data;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
