namespace GeoMap.Data
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using GeoMap.Core.Calibration;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Resources;
    using GeoMap.Core.Survey;
    using Microsoft.Data.Sqlite;

    /// <summary>
    /// A survey project stored as one GeoPackage file (OGC GeoPackage 1.4). It opens directly in QGIS, ArcGIS and GDAL.
    ///
    /// Tables:
    ///  - <c>points</c>: feature table, POINT Z in EPSG:7801 (CCS2005). As in any GIS, geometry x is easting (CCS2005 Y)
    ///    and y is northing (CCS2005 X). The attribute columns <c>x</c> and <c>y</c> keep the geodetic naming.
    ///  - <c>geomap_settings</c>: key/value project settings (attributes table).
    ///  - <c>geomap_control_points</c>: site calibration control points (attributes table).
    ///  - <c>geomap_checks</c>: control measurements on known points (attributes table).
    ///
    /// Every call opens and closes its own connection, so the object is cheap and safe to share.
    /// </summary>
    public sealed class GeoPackageProject
    {
        public const int SrsCcs2005 = 7801;
        public const string PointsTable = "points";
        public const string SettingsTable = "geomap_settings";
        public const string ControlPointsTable = "geomap_control_points";
        public const string ChecksTable = "geomap_checks";
        public const string LinesTable = "lines";
        public const string PolygonsTable = "polygons";

        private const int ApplicationId = 0x47504B47; // "GPKG"
        private const int UserVersion = 10400;        // 1.4.0

        private const string Ccs2005Wkt =
            "PROJCS[\"BGS2005 / CCS2005\",GEOGCS[\"BGS2005\",DATUM[\"Bulgaria_Geodetic_System_2005\",SPHEROID[\"GRS 1980\",6378137,298.257222101,AUTHORITY[\"EPSG\",\"7019\"]],AUTHORITY[\"EPSG\",\"1167\"]],PRIMEM[\"Greenwich\",0,AUTHORITY[\"EPSG\",\"8901\"]],UNIT[\"degree\",0.0174532925199433,AUTHORITY[\"EPSG\",\"9122\"]],AUTHORITY[\"EPSG\",\"7798\"]],PROJECTION[\"Lambert_Conformal_Conic_2SP\"],PARAMETER[\"latitude_of_origin\",42.6678756833333],PARAMETER[\"central_meridian\",25.5],PARAMETER[\"standard_parallel_1\",42],PARAMETER[\"standard_parallel_2\",43.3333333333333],PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",4725824.3591],UNIT[\"metre\",1,AUTHORITY[\"EPSG\",\"9001\"]],AUTHORITY[\"EPSG\",\"7801\"]]";

        private const string Wgs84Wkt =
            "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563,AUTHORITY[\"EPSG\",\"7030\"]],AUTHORITY[\"EPSG\",\"6326\"]],PRIMEM[\"Greenwich\",0,AUTHORITY[\"EPSG\",\"8901\"]],UNIT[\"degree\",0.0174532925199433,AUTHORITY[\"EPSG\",\"9122\"]],AUTHORITY[\"EPSG\",\"4326\"]]";

        private readonly string connectionString;

        /// <summary>Wraps an existing file; use <see cref="Create"/> or <see cref="Open"/>.</summary>
        /// <param name="path">The project file.</param>
        private GeoPackageProject(string path)
        {
            FilePath = path;
            connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false, // the file must be closed when shared or deleted
            }.ToString();
        }

        /// <summary>The project's .gpkg file.</summary>
        public string FilePath { get; }

        /// <summary>The project name, from the settings or the file name.</summary>
        public string Name => GetSetting("name") ?? Path.GetFileNameWithoutExtension(FilePath);

        /// <summary>Creates a new project file. Fails if the file exists.</summary>
        /// <param name="path">The file to create.</param>
        /// <param name="name">The project's name.</param>
        /// <returns>The new project.</returns>
        public static GeoPackageProject Create(string path, string name)
        {
            if (File.Exists(path))
            {
                throw new IOException($"File already exists: {path}");
            }

            var create = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
            using (var c = new SqliteConnection(create))
            {
                c.Open();
                using var tx = c.BeginTransaction();
                Exec(c, $"PRAGMA application_id = {ApplicationId}");
                Exec(c, $"PRAGMA user_version = {UserVersion}");
                CreateSchema(c);
                tx.Commit();
            }

            var project = new GeoPackageProject(path);
            project.SetSetting("name", name);
            project.SetSetting("created", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            project.SetSetting("crs", $"EPSG:{SrsCcs2005}");
            return project;
        }

        /// <summary>Opens an existing project and checks that it is a GeoMap GeoPackage.</summary>
        /// <param name="path">The project file.</param>
        /// <returns>The project.</returns>
        public static GeoPackageProject Open(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Project not found.", path);
            }

            var project = new GeoPackageProject(path);
            using var c = project.Connect();
            var appId = Convert.ToInt32(Scalar(c, "PRAGMA application_id"), CultureInfo.InvariantCulture);
            if (appId != ApplicationId)
            {
                throw new InvalidDataException("Not a GeoPackage file.");
            }

            if (Convert.ToInt64(Scalar(c, $"SELECT count(*) FROM sqlite_master WHERE type='table' AND name='{PointsTable}'"), CultureInfo.InvariantCulture) == 0)
            {
                throw new InvalidDataException("Not a GeoMap project (no points table).");
            }

            Migrate(c);
            return project;
        }

        /// <summary>A project setting; null when not set.</summary>
        /// <param name="key">The setting's name.</param>
        /// <returns>The value, or null.</returns>
        public string? GetSetting(string key)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT value FROM {SettingsTable} WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }

        /// <summary>Sets a project setting; null removes it.</summary>
        /// <param name="key">The setting's name.</param>
        /// <param name="value">The value, or null to remove it.</param>
        public void SetSetting(string key, string? value)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"INSERT INTO {SettingsTable}(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        /// <summary>The number of recorded points.</summary>
        /// <returns>The number of points.</returns>
        public int CountPoints()
        {
            using var c = Connect();
            return Convert.ToInt32(Scalar(c, $"SELECT count(*) FROM {PointsTable}"), CultureInfo.InvariantCulture);
        }

        /// <summary>Whether a point with this name exists (names are unique in a project).</summary>
        /// <param name="name">The name.</param>
        /// <returns>True when it is taken.</returns>
        public bool PointNameExists(string name)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT count(*) FROM {PointsTable} WHERE name = $n";
            cmd.Parameters.AddWithValue("$n", name);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }

        /// <summary>Name of the most recently added point, for automatic numbering.</summary>
        /// <returns>The name, or null when there are no points.</returns>
        public string? LastPointName()
        {
            using var c = Connect();
            return Scalar(c, $"SELECT name FROM {PointsTable} WHERE epochs > 0 ORDER BY fid DESC LIMIT 1") as string;
        }

        /// <summary>Adds a point and returns it with its id.</summary>
        /// <param name="p">The point; its ID is ignored.</param>
        /// <returns>The point with its new ID.</returns>
        public SurveyPoint AddPoint(SurveyPoint p)
        {
            return AddPoints([p])[0];
        }

        /// <summary>Adds points, all or none, and returns them with their ids.</summary>
        /// <param name="points">The points; their IDs are ignored.</param>
        /// <returns>The points with their new IDs, in the same order.</returns>
        public IReadOnlyList<SurveyPoint> AddPoints(IReadOnlyList<SurveyPoint> points)
        {
            using var c = Connect();
            using var tx = c.BeginTransaction();
            var saved = points.Select(p => p with { Id = Insert(c, tx, p) }).ToList();
            UpdateExtent(c, tx);
            tx.Commit();
            return saved;
        }

        /// <summary>Deletes a point. Throws if a line or polygon uses it: delete those first.</summary>
        /// <param name="id">The point's ID.</param>
        /// <returns>True when it was deleted; false when it does not exist.</returns>
        public bool DeletePoint(long id)
        {
            if (FeaturesUsingPoint(id) is { Count: > 0 } users)
            {
                throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, CoreStrings.PointIsVertexOf, string.Join(", ", users)));
            }

            using var c = Connect();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM {PointsTable} WHERE fid = $id";
            cmd.Parameters.AddWithValue("$id", id);
            var deleted = cmd.ExecuteNonQuery() > 0;
            UpdateExtent(c, tx);
            tx.Commit();
            return deleted;
        }

        /// <summary>All points, in recording order.</summary>
        /// <returns>The points.</returns>
        public IReadOnlyList<SurveyPoint> GetPoints()
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"""
            SELECT fid, name, code, description, x, y, h, lat, lon, ell_h, antenna_height,
                   fix_quality, satellites, hdop, pdop, h_acc, v_acc, sd_x, sd_y, sd_h,
                   epochs, started_utc, ended_utc, receiver, corr_age, ref_station, mountpoint, baseline
            FROM {PointsTable} ORDER BY fid
            """;
            using var r = cmd.ExecuteReader();
            var list = new List<SurveyPoint>();
            while (r.Read())
            {
                list.Add(new SurveyPoint
                {
                    Id = r.GetInt64(0),
                    Name = r.GetString(1),
                    Code = r.IsDBNull(2) ? null : r.GetString(2),
                    Description = r.IsDBNull(3) ? null : r.GetString(3),
                    X = r.GetDouble(4),
                    Y = r.GetDouble(5),
                    H = NullableDouble(r, 6),
                    Latitude = r.GetDouble(7),
                    Longitude = r.GetDouble(8),
                    EllipsoidalHeight = NullableDouble(r, 9),
                    AntennaHeight = r.GetDouble(10),
                    Quality = (FixQuality)r.GetInt32(11),
                    Satellites = r.IsDBNull(12) ? null : r.GetInt32(12),
                    Hdop = NullableDouble(r, 13),
                    Pdop = NullableDouble(r, 14),
                    HorizontalAccuracy = NullableDouble(r, 15),
                    VerticalAccuracy = NullableDouble(r, 16),
                    StdDevX = NullableDouble(r, 17),
                    StdDevY = NullableDouble(r, 18),
                    StdDevH = NullableDouble(r, 19),
                    Epochs = r.GetInt32(20),
                    StartedAt = DateTimeOffset.Parse(r.GetString(21), CultureInfo.InvariantCulture),
                    EndedAt = DateTimeOffset.Parse(r.GetString(22), CultureInfo.InvariantCulture),
                    Receiver = r.IsDBNull(23) ? null : r.GetString(23),
                    Corrections = ReadCorrections(r, 24),
                });
            }

            return list;
        }

        /// <summary>
        /// Adds a line or polygon. <paramref name="vertices"/> are the points named in <see cref="SurveyFeature.PointIds"/>,
        /// in the same order; the geometry and the plane lengths and area are computed from them in CCS2005.
        /// </summary>
        /// <param name="f">The line or polygon; its ID is ignored.</param>
        /// <param name="vertices">The vertex points in order.</param>
        /// <returns>The feature with its new ID.</returns>
        public SurveyFeature AddFeature(SurveyFeature f, IReadOnlyList<SurveyPoint> vertices)
        {
            if (!f.IsComplete)
            {
                throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, CoreStrings.NeedsVertices, SurveyFeature.MinimumVertices(f.Kind)), nameof(f));
            }

            if (vertices.Count != f.PointIds.Count || vertices.Where((v, i) => v.Id != f.PointIds[i]).Any())
            {
                throw new ArgumentException(CoreStrings.VerticesDoNotMatch, nameof(vertices));
            }

            var polygon = f.Kind == FeatureKind.Polygon;

            // Geometry x = easting (Y), y = northing (X).
            var geomVertices = vertices.Select(v => (v.Y, v.X, v.H)).ToList();
            var plane = vertices.Select(v => (v.X, v.Y)).ToList();
            var length2d = FeatureGeometry.Length(plane, polygon);
            var length3d = FeatureGeometry.Length3D(vertices.Select(v => (v.X, v.Y, v.H)).ToList(), polygon);
            var created = f.CreatedAt == default ? DateTimeOffset.UtcNow : f.CreatedAt;

            using var c = Connect();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            var table = TableFor(f.Kind);
            cmd.CommandText = polygon
                ? $"""
              INSERT INTO {table} (geom, name, code, description, point_ids, vertices, perimeter, perimeter_3d, area, created_utc)
              VALUES ($geom, $name, $code, $description, $ids, $n, $len, $len3d, $area, $created);
              SELECT last_insert_rowid();
              """
                : $"""
              INSERT INTO {table} (geom, name, code, description, point_ids, vertices, length, length_3d, created_utc)
              VALUES ($geom, $name, $code, $description, $ids, $n, $len, $len3d, $created);
              SELECT last_insert_rowid();
              """;
            var geometry = polygon
                ? GeoPackageGeometry.Polygon(SrsCcs2005, geomVertices)
                : GeoPackageGeometry.LineString(SrsCcs2005, geomVertices);
            cmd.Parameters.AddWithValue("$geom", geometry);
            cmd.Parameters.AddWithValue("$name", f.Name);
            Add(cmd, "$code", f.Code);
            Add(cmd, "$description", f.Description);
            cmd.Parameters.AddWithValue("$ids", string.Join(",", f.PointIds.Select(i => i.ToString(CultureInfo.InvariantCulture))));
            cmd.Parameters.AddWithValue("$n", f.PointIds.Count);
            cmd.Parameters.AddWithValue("$len", length2d);
            cmd.Parameters.AddWithValue("$len3d", length3d);
            if (polygon)
            {
                cmd.Parameters.AddWithValue("$area", FeatureGeometry.Area(plane));
            }

            cmd.Parameters.AddWithValue("$created", FormatTime(created));
            var id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            UpdateFeatureExtent(c, tx, table);
            tx.Commit();
            return f with { Id = id, CreatedAt = created };
        }

        /// <summary>Changes a line's or polygon's name, code and description.</summary>
        /// <param name="kind">Line or polygon.</param>
        /// <param name="id">The feature's ID.</param>
        /// <param name="name">The new name.</param>
        /// <param name="code">The new code, if any.</param>
        /// <param name="description">The new description, if any.</param>
        public void UpdateFeatureAttributes(FeatureKind kind, long id, string name, string? code, string? description)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"UPDATE {TableFor(kind)} SET name = $name, code = $code, description = $d WHERE fid = $id";
            cmd.Parameters.AddWithValue("$name", name);
            Add(cmd, "$code", code);
            Add(cmd, "$d", description);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Deletes a line or polygon and its vertex list; false when it does not exist.</summary>
        /// <param name="kind">Line or polygon.</param>
        /// <param name="id">The feature's ID.</param>
        /// <returns>True when it was deleted.</returns>
        public bool DeleteFeature(FeatureKind kind, long id)
        {
            using var c = Connect();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            var table = TableFor(kind);
            cmd.CommandText = $"DELETE FROM {table} WHERE fid = $id";
            cmd.Parameters.AddWithValue("$id", id);
            var deleted = cmd.ExecuteNonQuery() > 0;
            UpdateFeatureExtent(c, tx, table);
            tx.Commit();
            return deleted;
        }

        /// <summary>All lines and polygons with their vertex ids.</summary>
        /// <returns>The lines and polygons.</returns>
        public IReadOnlyList<SurveyFeature> GetFeatures()
        {
            using var c = Connect();
            var list = new List<SurveyFeature>();
            foreach (var kind in new[] { FeatureKind.Line, FeatureKind.Polygon })
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT fid, name, code, description, point_ids, created_utc FROM {TableFor(kind)} ORDER BY fid";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    list.Add(new SurveyFeature
                    {
                        Id = r.GetInt64(0),
                        Kind = kind,
                        Name = r.GetString(1),
                        Code = r.IsDBNull(2) ? null : r.GetString(2),
                        Description = r.IsDBNull(3) ? null : r.GetString(3),
                        PointIds = r.GetString(4).Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => long.Parse(x, CultureInfo.InvariantCulture)).ToList(),
                        CreatedAt = DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture),
                    });
                }
            }

            return list;
        }

        /// <summary>Names of the lines and polygons that use a point as a vertex.</summary>
        /// <param name="pointId">The point's ID.</param>
        /// <returns>The names; empty when none uses it.</returns>
        public IReadOnlyList<string> FeaturesUsingPoint(long pointId)
        {
            using var c = Connect();
            var names = new List<string>();
            foreach (var table in new[] { LinesTable, PolygonsTable })
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT name FROM {table} WHERE ',' || point_ids || ',' LIKE $pattern ORDER BY fid";
                cmd.Parameters.AddWithValue("$pattern", $"%,{pointId.ToString(CultureInfo.InvariantCulture)},%");
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    names.Add(r.GetString(0));
                }
            }

            return names;
        }

        /// <summary>Name of the most recent line or polygon, for naming the next one.</summary>
        /// <param name="kind">Line or polygon.</param>
        /// <returns>The name, or null when there are none.</returns>
        public string? LastFeatureName(FeatureKind kind)
        {
            using var c = Connect();
            return Scalar(c, $"SELECT name FROM {TableFor(kind)} ORDER BY fid DESC LIMIT 1") as string;
        }

        /// <summary>All calibration control points.</summary>
        /// <returns>The control points.</returns>
        public IReadOnlyList<ControlPoint> GetControlPoints()
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"""
            SELECT id, name, src_x, src_y, src_h, known_x, known_y, known_h, use_h, use_v
            FROM {ControlPointsTable} ORDER BY id
            """;
            using var r = cmd.ExecuteReader();
            var list = new List<ControlPoint>();
            while (r.Read())
            {
                list.Add(new ControlPoint
                {
                    Id = r.GetInt64(0),
                    Name = r.GetString(1),
                    SourceX = r.GetDouble(2),
                    SourceY = r.GetDouble(3),
                    SourceH = NullableDouble(r, 4),
                    TargetX = NullableDouble(r, 5),
                    TargetY = NullableDouble(r, 6),
                    TargetH = NullableDouble(r, 7),
                    UseHorizontal = r.GetInt32(8) != 0,
                    UseVertical = r.GetInt32(9) != 0,
                });
            }

            return list;
        }

        /// <summary>Adds (Id 0) or updates a control point; returns it with its id.</summary>
        /// <param name="p">The control point.</param>
        /// <returns>The control point with its ID.</returns>
        public ControlPoint SaveControlPoint(ControlPoint p)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            if (p.Id == 0)
            {
                cmd.CommandText = $"""
                INSERT INTO {ControlPointsTable} (name, src_x, src_y, src_h, known_x, known_y, known_h, use_h, use_v)
                VALUES ($name, $sx, $sy, $sh, $kx, $ky, $kh, $uh, $uv);
                SELECT last_insert_rowid();
                """;
            }
            else
            {
                cmd.CommandText = $"""
                UPDATE {ControlPointsTable} SET name = $name, src_x = $sx, src_y = $sy, src_h = $sh,
                    known_x = $kx, known_y = $ky, known_h = $kh, use_h = $uh, use_v = $uv
                WHERE id = $id;
                SELECT $id;
                """;
                cmd.Parameters.AddWithValue("$id", p.Id);
            }

            cmd.Parameters.AddWithValue("$name", p.Name);
            cmd.Parameters.AddWithValue("$sx", p.SourceX);
            cmd.Parameters.AddWithValue("$sy", p.SourceY);
            Add(cmd, "$sh", p.SourceH);
            Add(cmd, "$kx", p.TargetX);
            Add(cmd, "$ky", p.TargetY);
            Add(cmd, "$kh", p.TargetH);
            cmd.Parameters.AddWithValue("$uh", p.UseHorizontal ? 1 : 0);
            cmd.Parameters.AddWithValue("$uv", p.UseVertical ? 1 : 0);
            var id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            return p with { Id = id };
        }

        /// <summary>Deletes a control point; false when it does not exist.</summary>
        /// <param name="id">The control point's ID.</param>
        /// <returns>True when it was deleted.</returns>
        public bool DeleteControlPoint(long id)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"DELETE FROM {ControlPointsTable} WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }

        /// <summary>All control measurements, in measuring order.</summary>
        /// <returns>The control measurements.</returns>
        public IReadOnlyList<PointCheck> GetChecks()
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"""
            SELECT id, name, system, known_x, known_y, known_h, x, y, h, tol_h, tol_v, antenna_height, fix_quality, epochs, measured_utc,
                   corr_age, ref_station, mountpoint, baseline
            FROM {ChecksTable} ORDER BY id
            """;
            using var r = cmd.ExecuteReader();
            var list = new List<PointCheck>();
            while (r.Read())
            {
                list.Add(new PointCheck
                {
                    Id = r.GetInt64(0),
                    PointName = r.GetString(1),
                    System = r.GetString(2),
                    KnownX = r.GetDouble(3),
                    KnownY = r.GetDouble(4),
                    KnownH = NullableDouble(r, 5),
                    MeasuredX = r.GetDouble(6),
                    MeasuredY = r.GetDouble(7),
                    MeasuredH = NullableDouble(r, 8),
                    HorizontalTolerance = r.GetDouble(9),
                    VerticalTolerance = r.GetDouble(10),
                    AntennaHeight = r.GetDouble(11),
                    Quality = (FixQuality)r.GetInt32(12),
                    Epochs = r.GetInt32(13),
                    MeasuredAt = DateTimeOffset.Parse(r.GetString(14), CultureInfo.InvariantCulture),
                    Corrections = ReadCorrections(r, 15),
                });
            }

            return list;
        }

        /// <summary>Saves a control measurement; its differences are stored too, for reading in a GIS.</summary>
        /// <param name="p">The control measurement; its ID is ignored.</param>
        /// <returns>The control measurement with its ID.</returns>
        public PointCheck AddCheck(PointCheck p)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"""
            INSERT INTO {ChecksTable} (
                name, system, known_x, known_y, known_h, x, y, h, dx, dy, dh,
                tol_h, tol_v, within, antenna_height, fix_quality, fix, epochs, measured_utc,
                corr_age, ref_station, mountpoint, baseline)
            VALUES (
                $name, $system, $kx, $ky, $kh, $x, $y, $h, $dx, $dy, $dh,
                $tol_h, $tol_v, $within, $antenna_height, $fix_quality, $fix, $epochs, $measured,
                $corr_age, $ref_station, $mountpoint, $baseline);
            SELECT last_insert_rowid();
            """;
            cmd.Parameters.AddWithValue("$name", p.PointName);
            cmd.Parameters.AddWithValue("$system", p.System);
            cmd.Parameters.AddWithValue("$kx", p.KnownX);
            cmd.Parameters.AddWithValue("$ky", p.KnownY);
            Add(cmd, "$kh", p.KnownH);
            cmd.Parameters.AddWithValue("$x", p.MeasuredX);
            cmd.Parameters.AddWithValue("$y", p.MeasuredY);
            Add(cmd, "$h", p.MeasuredH);
            cmd.Parameters.AddWithValue("$dx", p.DeltaX);
            cmd.Parameters.AddWithValue("$dy", p.DeltaY);
            Add(cmd, "$dh", p.DeltaH);
            cmd.Parameters.AddWithValue("$tol_h", p.HorizontalTolerance);
            cmd.Parameters.AddWithValue("$tol_v", p.VerticalTolerance);
            cmd.Parameters.AddWithValue("$within", p.IsWithin ? 1 : 0);
            cmd.Parameters.AddWithValue("$antenna_height", p.AntennaHeight);
            cmd.Parameters.AddWithValue("$fix_quality", (int)p.Quality);
            cmd.Parameters.AddWithValue("$fix", p.Quality.ToString());
            cmd.Parameters.AddWithValue("$epochs", p.Epochs);
            cmd.Parameters.AddWithValue("$measured", FormatTime(p.MeasuredAt));
            AddCorrections(cmd, p.Corrections);
            return p with { Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) };
        }

        /// <summary>Deletes a control measurement; false when it does not exist.</summary>
        /// <param name="id">The control measurement's ID.</param>
        /// <returns>True when it was deleted.</returns>
        public bool DeleteCheck(long id)
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"DELETE FROM {ChecksTable} WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }

        /// <summary>Writes one point.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="tx">Its transaction.</param>
        /// <param name="p">The point; its ID is ignored.</param>
        /// <returns>The point's new ID.</returns>
        private static long Insert(SqliteConnection c, SqliteTransaction tx, SurveyPoint p)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"""
            INSERT INTO {PointsTable} (
                geom, name, code, description, x, y, h, lat, lon, ell_h, antenna_height,
                fix_quality, fix, satellites, hdop, pdop, h_acc, v_acc, sd_x, sd_y, sd_h,
                epochs, started_utc, ended_utc, receiver, corr_age, ref_station, mountpoint, baseline)
            VALUES (
                $geom, $name, $code, $description, $x, $y, $h, $lat, $lon, $ell_h, $antenna_height,
                $fix_quality, $fix, $satellites, $hdop, $pdop, $h_acc, $v_acc, $sd_x, $sd_y, $sd_h,
                $epochs, $started, $ended, $receiver, $corr_age, $ref_station, $mountpoint, $baseline);
            SELECT last_insert_rowid();
            """;
            cmd.Parameters.AddWithValue("$geom", GeoPackageGeometry.Point(SrsCcs2005, p.Y, p.X, p.H));
            cmd.Parameters.AddWithValue("$name", p.Name);
            Add(cmd, "$code", p.Code);
            Add(cmd, "$description", p.Description);
            cmd.Parameters.AddWithValue("$x", p.X);
            cmd.Parameters.AddWithValue("$y", p.Y);
            Add(cmd, "$h", p.H);
            cmd.Parameters.AddWithValue("$lat", p.Latitude);
            cmd.Parameters.AddWithValue("$lon", p.Longitude);
            Add(cmd, "$ell_h", p.EllipsoidalHeight);
            cmd.Parameters.AddWithValue("$antenna_height", p.AntennaHeight);
            cmd.Parameters.AddWithValue("$fix_quality", (int)p.Quality);
            cmd.Parameters.AddWithValue("$fix", p.Quality.ToString());
            Add(cmd, "$satellites", p.Satellites);
            Add(cmd, "$hdop", p.Hdop);
            Add(cmd, "$pdop", p.Pdop);
            Add(cmd, "$h_acc", p.HorizontalAccuracy);
            Add(cmd, "$v_acc", p.VerticalAccuracy);
            Add(cmd, "$sd_x", p.StdDevX);
            Add(cmd, "$sd_y", p.StdDevY);
            Add(cmd, "$sd_h", p.StdDevH);
            cmd.Parameters.AddWithValue("$epochs", p.Epochs);
            cmd.Parameters.AddWithValue("$started", FormatTime(p.StartedAt));
            cmd.Parameters.AddWithValue("$ended", FormatTime(p.EndedAt));
            Add(cmd, "$receiver", p.Receiver);
            AddCorrections(cmd, p.Corrections);

            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        /// <summary>The feature table of a kind.</summary>
        /// <param name="kind">Line or polygon.</param>
        /// <returns>The table's name.</returns>
        private static string TableFor(FeatureKind kind)
        {
            return kind == FeatureKind.Polygon ? PolygonsTable : LinesTable;
        }

        /// <summary>Updates a feature table's extent in gpkg_contents.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="tx">The transaction to run in.</param>
        /// <param name="table">The feature table.</param>
        private static void UpdateFeatureExtent(SqliteConnection c, SqliteTransaction tx, string table)
        {
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            var any = false;
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"SELECT geom FROM {table}";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    foreach (var (x, y, _) in GeoPackageGeometry.ReadVertices((byte[])r[0]))
                    {
                        minX = Math.Min(minX, x);
                        maxX = Math.Max(maxX, x);
                        minY = Math.Min(minY, y);
                        maxY = Math.Max(maxY, y);
                        any = true;
                    }
                }
            }

            using var up = c.CreateCommand();
            up.Transaction = tx;
            up.CommandText = """
            UPDATE gpkg_contents SET min_x = $a, max_x = $b, min_y = $c, max_y = $d,
                last_change = strftime('%Y-%m-%dT%H:%M:%fZ','now')
            WHERE table_name = $t
            """;
            Add(up, "$a", any ? minX : null);
            Add(up, "$b", any ? maxX : null);
            Add(up, "$c", any ? minY : null);
            Add(up, "$d", any ? maxY : null);
            up.Parameters.AddWithValue("$t", table);
            up.ExecuteNonQuery();
        }

        /// <summary>Creates the GeoPackage system tables, the CCS2005 SRS and the points table.</summary>
        /// <param name="c">The open connection to the new file.</param>
        private static void CreateSchema(SqliteConnection c)
        {
            string[] systemTables =
            [
                """
                    CREATE TABLE gpkg_spatial_ref_sys (
                        srs_name TEXT NOT NULL,
                        srs_id INTEGER PRIMARY KEY,
                        organization TEXT NOT NULL,
                        organization_coordsys_id INTEGER NOT NULL,
                        definition TEXT NOT NULL,
                        description TEXT)
                    """,
                """
                    CREATE TABLE gpkg_contents (
                        table_name TEXT NOT NULL PRIMARY KEY,
                        data_type TEXT NOT NULL,
                        identifier TEXT UNIQUE,
                        description TEXT DEFAULT '',
                        last_change DATETIME NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                        min_x DOUBLE, min_y DOUBLE, max_x DOUBLE, max_y DOUBLE,
                        srs_id INTEGER,
                        CONSTRAINT fk_gc_r_srs_id FOREIGN KEY (srs_id) REFERENCES gpkg_spatial_ref_sys(srs_id))
                    """,
                """
                    CREATE TABLE gpkg_geometry_columns (
                        table_name TEXT NOT NULL,
                        column_name TEXT NOT NULL,
                        geometry_type_name TEXT NOT NULL,
                        srs_id INTEGER NOT NULL,
                        z TINYINT NOT NULL,
                        m TINYINT NOT NULL,
                        CONSTRAINT pk_geom_cols PRIMARY KEY (table_name, column_name),
                        CONSTRAINT fk_gc_tn FOREIGN KEY (table_name) REFERENCES gpkg_contents(table_name),
                        CONSTRAINT fk_gc_srs FOREIGN KEY (srs_id) REFERENCES gpkg_spatial_ref_sys(srs_id))
                    """,
            ];
            foreach (var sql in systemTables)
            {
                Exec(c, sql);
            }

            // Rows the specification requires, plus CCS2005.
            InsertSrs(c, "Undefined cartesian SRS", -1, "NONE", -1, "undefined", "undefined cartesian coordinate reference system");
            InsertSrs(c, "Undefined geographic SRS", 0, "NONE", 0, "undefined", "undefined geographic coordinate reference system");
            InsertSrs(c, "WGS 84 geodetic", 4326, "EPSG", 4326, Wgs84Wkt, "longitude/latitude coordinates in decimal degrees on the WGS 84 spheroid");
            InsertSrs(c, "BGS2005 / CCS2005", SrsCcs2005, "EPSG", SrsCcs2005, Ccs2005Wkt, "Bulgarian Coordinate System 2005");

            string[] projectTables =
            [
                $"""
                    CREATE TABLE {PointsTable} (
                        fid INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                        geom POINT,
                        name TEXT NOT NULL,
                        code TEXT,
                        description TEXT,
                        x DOUBLE NOT NULL,
                        y DOUBLE NOT NULL,
                        h DOUBLE,
                        lat DOUBLE NOT NULL,
                        lon DOUBLE NOT NULL,
                        ell_h DOUBLE,
                        antenna_height DOUBLE NOT NULL,
                        fix_quality INTEGER NOT NULL,
                        fix TEXT NOT NULL,
                        satellites INTEGER,
                        hdop DOUBLE,
                        pdop DOUBLE,
                        h_acc DOUBLE,
                        v_acc DOUBLE,
                        sd_x DOUBLE,
                        sd_y DOUBLE,
                        sd_h DOUBLE,
                        epochs INTEGER NOT NULL,
                        started_utc TEXT NOT NULL,
                        ended_utc TEXT NOT NULL,
                        receiver TEXT)
                    """,
                $"""
                    INSERT INTO gpkg_contents (table_name, data_type, identifier, description, srs_id)
                    VALUES ('{PointsTable}', 'features', 'Точки', 'Измерени точки (GeoMap)', {SrsCcs2005})
                    """,
                $"""
                    INSERT INTO gpkg_geometry_columns (table_name, column_name, geometry_type_name, srs_id, z, m)
                    VALUES ('{PointsTable}', 'geom', 'POINT', {SrsCcs2005}, 1, 0)
                    """,
                $"""
                    CREATE TABLE {SettingsTable} (
                        key TEXT PRIMARY KEY NOT NULL,
                        value TEXT)
                    """,
                $"""
                    INSERT INTO gpkg_contents (table_name, data_type, identifier, description)
                    VALUES ('{SettingsTable}', 'attributes', 'Настройки', 'Настройки на проекта (GeoMap)')
                    """,
            ];
            foreach (var sql in projectTables)
            {
                Exec(c, sql);
            }

            CreateControlPointsTable(c, null);
            CreateFeatureTables(c, null);
            CreateChecksTable(c, null);
            AddCorrectionColumns(c, PointsTable);
            AddCorrectionColumns(c, ChecksTable);
        }

        /// <summary>Brings files made by earlier versions up to date. Each step must be safe to run again.</summary>
        /// <param name="c">The open connection.</param>
        private static void Migrate(SqliteConnection c)
        {
            if (!TableExists(c, ControlPointsTable))
            {
                using var tx = c.BeginTransaction();
                CreateControlPointsTable(c, tx);
                tx.Commit();
            }

            if (!TableExists(c, LinesTable))
            {
                using var tx = c.BeginTransaction();
                CreateFeatureTables(c, tx);
                tx.Commit();
            }

            if (!TableExists(c, ChecksTable))
            {
                using var tx = c.BeginTransaction();
                CreateChecksTable(c, tx);
                tx.Commit();
            }

            AddCorrectionColumns(c, PointsTable);
            AddCorrectionColumns(c, ChecksTable);
        }

        /// <summary>Adds the columns for the corrections that a table does not have yet (since version 0.3).</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="table">The table.</param>
        private static void AddCorrectionColumns(SqliteConnection c, string table)
        {
            (string Name, string Type)[] columns = [("corr_age", "DOUBLE"), ("ref_station", "TEXT"), ("mountpoint", "TEXT"), ("baseline", "DOUBLE")];
            foreach (var (name, type) in columns)
            {
                var count = Scalar(c, $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = '{name}'");
                if (Convert.ToInt64(count, CultureInfo.InvariantCulture) == 0)
                {
                    Exec(c, $"ALTER TABLE {table} ADD COLUMN {name} {type}");
                }
            }
        }

        /// <summary>Adds the parameters of the corrections.</summary>
        /// <param name="cmd">The command.</param>
        /// <param name="i">The corrections, if any.</param>
        private static void AddCorrections(SqliteCommand cmd, CorrectionInfo? i)
        {
            Add(cmd, "$corr_age", i?.Age);
            Add(cmd, "$ref_station", i?.StationId);
            Add(cmd, "$mountpoint", i?.Mountpoint);
            Add(cmd, "$baseline", i?.Baseline);
        }

        /// <summary>Reads the four columns of the corrections.</summary>
        /// <param name="r">The reader.</param>
        /// <param name="first">The first column's index.</param>
        /// <returns>The corrections; null when nothing is known.</returns>
        private static CorrectionInfo? ReadCorrections(SqliteDataReader r, int first)
        {
            var info = new CorrectionInfo
            {
                Age = NullableDouble(r, first),
                StationId = r.IsDBNull(first + 1) ? null : r.GetString(first + 1),
                Mountpoint = r.IsDBNull(first + 2) ? null : r.GetString(first + 2),
                Baseline = NullableDouble(r, first + 3),
            };
            return info.IsEmpty ? null : info;
        }

        /// <summary>Whether the file has a table with this name.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="table">The table name.</param>
        /// <returns>True when the table exists.</returns>
        private static bool TableExists(SqliteConnection c, string table)
        {
            var count = Scalar(c, $"SELECT count(*) FROM sqlite_master WHERE type='table' AND name='{table}'");
            return Convert.ToInt64(count, CultureInfo.InvariantCulture) > 0;
        }

        /// <summary>Creates the line and polygon tables (also when an older project is opened).</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="tx">The transaction to run in, if any.</param>
        private static void CreateFeatureTables(SqliteConnection c, SqliteTransaction? tx)
        {
            string[] statements =
            [
                $"""
            CREATE TABLE {LinesTable} (
                fid INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                geom LINESTRING,
                name TEXT NOT NULL,
                code TEXT,
                description TEXT,
                point_ids TEXT NOT NULL,
                vertices INTEGER NOT NULL,
                length DOUBLE,
                length_3d DOUBLE,
                created_utc TEXT NOT NULL)
            """,
                $"""
            INSERT INTO gpkg_contents (table_name, data_type, identifier, description, srs_id)
            VALUES ('{LinesTable}', 'features', 'Линии', 'Линии (GeoMap): върхове = точки (point_ids), дължини в КС 2005, m', {SrsCcs2005})
            """,

                // z = 2: Z optional (a vertex without a height makes the geometry 2D).
                $"""
            INSERT INTO gpkg_geometry_columns (table_name, column_name, geometry_type_name, srs_id, z, m)
            VALUES ('{LinesTable}', 'geom', 'LINESTRING', {SrsCcs2005}, 2, 0)
            """,
                $"""
            CREATE TABLE {PolygonsTable} (
                fid INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                geom POLYGON,
                name TEXT NOT NULL,
                code TEXT,
                description TEXT,
                point_ids TEXT NOT NULL,
                vertices INTEGER NOT NULL,
                area DOUBLE,
                perimeter DOUBLE,
                perimeter_3d DOUBLE,
                created_utc TEXT NOT NULL)
            """,
                $"""
            INSERT INTO gpkg_contents (table_name, data_type, identifier, description, srs_id)
            VALUES ('{PolygonsTable}', 'features', 'Полигони', 'Полигони (GeoMap): върхове = точки (point_ids), площ m² и периметър m в КС 2005', {SrsCcs2005})
            """,
                $"""
            INSERT INTO gpkg_geometry_columns (table_name, column_name, geometry_type_name, srs_id, z, m)
            VALUES ('{PolygonsTable}', 'geom', 'POLYGON', {SrsCcs2005}, 2, 0)
            """,
            ];
            foreach (var sql in statements)
            {
                using var cmd = c.CreateCommand();
                if (tx is not null)
                {
                    cmd.Transaction = tx;
                }

                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Creates the control points table (also when an older project is opened).</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="tx">The transaction to run in, if any.</param>
        private static void CreateControlPointsTable(SqliteConnection c, SqliteTransaction? tx)
        {
            string[] statements =
            [
                $"""
            CREATE TABLE {ControlPointsTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                name TEXT NOT NULL,
                src_x DOUBLE NOT NULL,
                src_y DOUBLE NOT NULL,
                src_h DOUBLE,
                known_x DOUBLE,
                known_y DOUBLE,
                known_h DOUBLE,
                use_h INTEGER NOT NULL DEFAULT 1,
                use_v INTEGER NOT NULL DEFAULT 1)
            """,
                $"""
            INSERT INTO gpkg_contents (table_name, data_type, identifier, description)
            VALUES ('{ControlPointsTable}', 'attributes', 'Калибрация',
                    'Контролни точки (GeoMap): src = CCS2005 + елипсоидна височина, known = локална система')
            """,
            ];
            foreach (var sql in statements)
            {
                using var cmd = c.CreateCommand();

                // Leave it unset when null: the command then joins the connection's open transaction (Create).
                if (tx is not null)
                {
                    cmd.Transaction = tx;
                }

                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Creates the control measurements table (also when an older project is opened).</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="tx">The transaction to run in, if any.</param>
        private static void CreateChecksTable(SqliteConnection c, SqliteTransaction? tx)
        {
            string[] statements =
            [
                $"""
            CREATE TABLE {ChecksTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                name TEXT NOT NULL,
                system TEXT NOT NULL,
                known_x DOUBLE NOT NULL,
                known_y DOUBLE NOT NULL,
                known_h DOUBLE,
                x DOUBLE NOT NULL,
                y DOUBLE NOT NULL,
                h DOUBLE,
                dx DOUBLE NOT NULL,
                dy DOUBLE NOT NULL,
                dh DOUBLE,
                tol_h DOUBLE NOT NULL,
                tol_v DOUBLE NOT NULL,
                within INTEGER NOT NULL,
                antenna_height DOUBLE NOT NULL,
                fix_quality INTEGER NOT NULL,
                fix TEXT NOT NULL,
                epochs INTEGER NOT NULL,
                measured_utc TEXT NOT NULL)
            """,
                $"""
            INSERT INTO gpkg_contents (table_name, data_type, identifier, description)
            VALUES ('{ChecksTable}', 'attributes', 'Контролни измервания',
                    'Контролни измервания (GeoMap): dx, dy, dh = измерено - известно')
            """,
            ];
            foreach (var sql in statements)
            {
                using var cmd = c.CreateCommand();

                // Leave it unset when null: the command then joins the connection's open transaction (Create).
                if (tx is not null)
                {
                    cmd.Transaction = tx;
                }

                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Updates the points table's extent in gpkg_contents.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="tx">The transaction to run in.</param>
        private static void UpdateExtent(SqliteConnection c, SqliteTransaction tx)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;

            // Geometry x = easting = column y; geometry y = northing = column x.
            cmd.CommandText = $"""
            UPDATE gpkg_contents SET
                min_x = (SELECT min(y) FROM {PointsTable}),
                max_x = (SELECT max(y) FROM {PointsTable}),
                min_y = (SELECT min(x) FROM {PointsTable}),
                max_y = (SELECT max(x) FROM {PointsTable}),
                last_change = strftime('%Y-%m-%dT%H:%M:%fZ','now')
            WHERE table_name = '{PointsTable}'
            """;
            cmd.ExecuteNonQuery();
        }

        /// <summary>Adds a spatial reference system to gpkg_spatial_ref_sys.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="name">The SRS name.</param>
        /// <param name="id">The SRS ID in the file.</param>
        /// <param name="org">The authority, e.g. "EPSG".</param>
        /// <param name="orgId">The authority's code.</param>
        /// <param name="definition">The WKT definition.</param>
        /// <param name="description">A description.</param>
        private static void InsertSrs(SqliteConnection c, string name, int id, string org, int orgId, string definition, string description)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
            INSERT INTO gpkg_spatial_ref_sys (srs_name, srs_id, organization, organization_coordsys_id, definition, description)
            VALUES ($n, $id, $o, $oid, $d, $desc)
            """;
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$o", org);
            cmd.Parameters.AddWithValue("$oid", orgId);
            cmd.Parameters.AddWithValue("$d", definition);
            cmd.Parameters.AddWithValue("$desc", description);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Runs SQL without a result.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="sql">The SQL.</param>
        private static void Exec(SqliteConnection c, string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        /// <summary>Runs SQL that returns one value.</summary>
        /// <param name="c">The open connection.</param>
        /// <param name="sql">The SQL.</param>
        /// <returns>The value, or null.</returns>
        private static object? Scalar(SqliteConnection c, string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteScalar();
        }

        /// <summary>Adds a parameter; null becomes SQL NULL.</summary>
        /// <param name="cmd">The command.</param>
        /// <param name="name">The parameter's name, e.g. "$code".</param>
        /// <param name="value">The value, or null.</param>
        private static void Add(SqliteCommand cmd, string name, object? value)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        /// <summary>A nullable REAL column.</summary>
        /// <param name="r">The reader.</param>
        /// <param name="i">The column's index.</param>
        /// <returns>The value, or null.</returns>
        private static double? NullableDouble(SqliteDataReader r, int i)
        {
            return r.IsDBNull(i) ? null : r.GetDouble(i);
        }

        /// <summary>A time as ISO 8601 UTC with milliseconds, the GeoPackage format.</summary>
        /// <param name="t">The time.</param>
        /// <returns>The text, e.g. "2026-12-19T10:15:30.123Z".</returns>
        private static string FormatTime(DateTimeOffset t)
        {
            return t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        /// <summary>Opens a new connection to the file.</summary>
        /// <returns>The open connection.</returns>
        private SqliteConnection Connect()
        {
            var c = new SqliteConnection(connectionString);
            c.Open();
            return c;
        }
    }
}
