using System.Globalization;
using Microsoft.Data.Sqlite;

namespace GeoMap.Data;

/// <summary>
/// An MBTiles 1.3 file (SQLite): raster tiles in Web Mercator, rows in TMS order (0 at the bottom). All methods take
/// and return XYZ rows (0 at the top), as map tile URLs do. Used for imported offline maps and as the tile cache, which
/// adds an "updated" column (Unix seconds) to know a tile's age; other readers (QGIS, GDAL) ignore it.
/// One open connection, guarded by a lock: map tiles are read from several threads.
/// </summary>
public sealed class MbTiles : IDisposable
{
    private static readonly string[] RasterFormats = ["png", "jpg", "jpeg", "webp"];

    private readonly SqliteConnection _c;
    private readonly object _lock = new();
    private readonly bool _hasUpdated;

    private MbTiles(SqliteConnection c)
    {
        _c = c;
        Metadata = ReadMetadata();
        _hasUpdated = Scalar<long>("SELECT COUNT(*) FROM pragma_table_info('tiles') WHERE name = 'updated'") > 0;
    }

    public string Path => _c.DataSource;
    public IReadOnlyDictionary<string, string> Metadata { get; private set; }

    public string Name => Metadata.GetValueOrDefault("name") ?? System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Format => (Metadata.GetValueOrDefault("format") ?? "png").ToLowerInvariant();
    public bool IsRaster => RasterFormats.Contains(Format);
    public int? MinZoom => Int(Metadata.GetValueOrDefault("minzoom"));
    public int? MaxZoom => Int(Metadata.GetValueOrDefault("maxzoom"));
    public string? Attribution => Metadata.GetValueOrDefault("attribution");

    /// <summary>"left,bottom,right,top" in degrees, if the file says.</summary>
    public (double MinLon, double MinLat, double MaxLon, double MaxLat)? Bounds
    {
        get
        {
            var b = Metadata.GetValueOrDefault("bounds")?.Split(',');
            if (b is not { Length: 4 })
                return null;
            var v = b.Select(s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            return v.Any(double.IsNaN) ? null : (v[0], v[1], v[2], v[3]);
        }
    }

    /// <summary>Opens an existing file. Throws <see cref="InvalidDataException"/> if it is not MBTiles.</summary>
    public static MbTiles Open(string path, bool readOnly = false)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());
        try
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('tiles', 'metadata')";
            if ((long)cmd.ExecuteScalar()! < 2)
                throw new InvalidDataException("Файлът не е MBTiles (няма таблици tiles и metadata).");
            return new MbTiles(c);
        }
        catch (SqliteException ex)
        {
            c.Dispose();
            throw new InvalidDataException("Файлът не е SQLite/MBTiles: " + ex.Message, ex);
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    /// <summary>Opens the file, creating an empty raster MBTiles (with the "updated" column) if it is not there.</summary>
    public static MbTiles OpenOrCreate(string path, string name, string format = "png")
    {
        var exists = File.Exists(path);
        var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        c.Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                CREATE TABLE IF NOT EXISTS metadata (name TEXT PRIMARY KEY, value TEXT);
                CREATE TABLE IF NOT EXISTS tiles (zoom_level INTEGER, tile_column INTEGER, tile_row INTEGER, tile_data BLOB, updated INTEGER);
                CREATE UNIQUE INDEX IF NOT EXISTS tile_index ON tiles (zoom_level, tile_column, tile_row);
                """;
            cmd.ExecuteNonQuery();
        }
        var m = new MbTiles(c);
        if (!exists)
        {
            m.SetMetadata("name", name);
            m.SetMetadata("format", format);
            m.SetMetadata("type", "baselayer");
            m.SetMetadata("version", "1.0");
            m.SetMetadata("description", "GeoMap tile cache");
        }
        return m;
    }

    public void SetMetadata(string key, string value)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO metadata (name, value) VALUES ($n, $v)";
            cmd.Parameters.AddWithValue("$n", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
            Metadata = ReadMetadata();
        }
    }

    public static int TmsRow(int z, int y) => (1 << z) - 1 - y;

    public byte[]? Get(int z, int x, int y) => GetWithAge(z, x, y)?.Data;

    /// <summary>The tile and when it was stored (null for files without the "updated" column).</summary>
    public (byte[] Data, DateTimeOffset? Updated)? GetWithAge(int z, int x, int y)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = _hasUpdated
                ? "SELECT tile_data, updated FROM tiles WHERE zoom_level = $z AND tile_column = $x AND tile_row = $y"
                : "SELECT tile_data, NULL FROM tiles WHERE zoom_level = $z AND tile_column = $x AND tile_row = $y";
            cmd.Parameters.AddWithValue("$z", z);
            cmd.Parameters.AddWithValue("$x", x);
            cmd.Parameters.AddWithValue("$y", TmsRow(z, y));
            using var r = cmd.ExecuteReader();
            if (!r.Read() || r.IsDBNull(0))
                return null;
            var data = (byte[])r.GetValue(0);
            DateTimeOffset? updated = r.IsDBNull(1) ? null : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1));
            return (data, updated);
        }
    }

    public bool Has(int z, int x, int y)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM tiles WHERE zoom_level = $z AND tile_column = $x AND tile_row = $y";
            cmd.Parameters.AddWithValue("$z", z);
            cmd.Parameters.AddWithValue("$x", x);
            cmd.Parameters.AddWithValue("$y", TmsRow(z, y));
            return cmd.ExecuteScalar() is not null;
        }
    }

    public void Put(int z, int x, int y, byte[] data, DateTimeOffset? now = null)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = _hasUpdated
                ? "INSERT OR REPLACE INTO tiles (zoom_level, tile_column, tile_row, tile_data, updated) VALUES ($z, $x, $y, $d, $u)"
                : "INSERT OR REPLACE INTO tiles (zoom_level, tile_column, tile_row, tile_data) VALUES ($z, $x, $y, $d)";
            cmd.Parameters.AddWithValue("$z", z);
            cmd.Parameters.AddWithValue("$x", x);
            cmd.Parameters.AddWithValue("$y", TmsRow(z, y));
            cmd.Parameters.AddWithValue("$d", data);
            if (_hasUpdated)
                cmd.Parameters.AddWithValue("$u", (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
        UpdateZoomRange(z);
    }

    public void Remove(int z, int x, int y)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "DELETE FROM tiles WHERE zoom_level = $z AND tile_column = $x AND tile_row = $y";
            cmd.Parameters.AddWithValue("$z", z);
            cmd.Parameters.AddWithValue("$x", x);
            cmd.Parameters.AddWithValue("$y", TmsRow(z, y));
            cmd.ExecuteNonQuery();
        }
    }

    public (long Tiles, long Bytes) Stats()
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*), COALESCE(SUM(LENGTH(tile_data)), 0) FROM tiles";
            using var r = cmd.ExecuteReader();
            r.Read();
            return (r.GetInt64(0), r.GetInt64(1));
        }
    }

    /// <summary>Deletes the oldest tiles until at most <paramref name="maxBytes"/> remain. Needs the "updated" column.</summary>
    public long Prune(long maxBytes)
    {
        if (!_hasUpdated)
            return 0;
        var (_, bytes) = Stats();
        if (bytes <= maxBytes)
            return 0;
        lock (_lock)
        {
            // Oldest first, until enough is freed.
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "SELECT rowid, LENGTH(tile_data) FROM tiles ORDER BY updated, rowid";
            long freed = 0, deleted = 0;
            var rows = new List<long>();
            using (var r = cmd.ExecuteReader())
                while (bytes - freed > maxBytes && r.Read())
                {
                    rows.Add(r.GetInt64(0));
                    freed += r.GetInt64(1);
                }
            using var tx = _c.BeginTransaction();
            using var del = _c.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM tiles WHERE rowid = $r";
            var p = del.Parameters.Add("$r", SqliteType.Integer);
            foreach (var row in rows)
            {
                p.Value = row;
                deleted += del.ExecuteNonQuery();
            }
            tx.Commit();
            return deleted;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "DELETE FROM tiles; DELETE FROM metadata WHERE name IN ('minzoom', 'maxzoom');";
            cmd.ExecuteNonQuery();
            Metadata = ReadMetadata();
        }
        Vacuum();
    }

    public void Vacuum()
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Writes the WAL into the main file, so the .mbtiles can be copied or shared as one file.</summary>
    public void Checkpoint()
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_lock)
            _c.Dispose();
    }

    private void UpdateZoomRange(int z)
    {
        var min = MinZoom;
        var max = MaxZoom;
        if (min is null || z < min)
            SetMetadata("minzoom", z.ToString(CultureInfo.InvariantCulture));
        if (max is null || z > max)
            SetMetadata("maxzoom", z.ToString(CultureInfo.InvariantCulture));
    }

    private Dictionary<string, string> ReadMetadata()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = _c.CreateCommand();
        cmd.CommandText = "SELECT name, value FROM metadata";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (!r.IsDBNull(0) && !r.IsDBNull(1))
                d[r.GetString(0)] = r.GetString(1);
        return d;
    }

    private T Scalar<T>(string sql)
    {
        using var cmd = _c.CreateCommand();
        cmd.CommandText = sql;
        return (T)Convert.ChangeType(cmd.ExecuteScalar()!, typeof(T), CultureInfo.InvariantCulture);
    }

    private static int? Int(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}
