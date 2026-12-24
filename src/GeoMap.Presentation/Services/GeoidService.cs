namespace GeoMap.Presentation.Services
{
    using System;
    using System.IO;
    using System.Threading.Tasks;
    using GeoMap.Core.Geoid;
    using GeoMap.Core.Gnss;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// The app's geoid (quasigeoid) model, for every project: when it is on, heights are the ellipsoidal height minus the
    /// model's value instead of the receiver's own mean sea level. The grid file is kept in the app's data folder.
    /// The model may be read from any thread; it is changed on the main thread.
    /// </summary>
    public sealed class GeoidService
    {
        private const string FileKey = "geoid.file";
        private const string EnabledKey = "geoid.enabled";

        private readonly ISettings settings;
        private readonly ILogger<GeoidService> logger;
        private readonly string directory;
        private volatile GeoidGrid? grid;

        /// <summary>Creates the service and loads the stored model, if any.</summary>
        /// <param name="settings">Where the file name and the switch are kept.</param>
        /// <param name="environment">The app's data folder.</param>
        /// <param name="logger">The log.</param>
        public GeoidService(ISettings settings, IAppEnvironment environment, ILogger<GeoidService> logger)
        {
            this.settings = settings;
            this.logger = logger;
            directory = Path.Combine(environment.AppDataDirectory, "geoid");
            IsEnabled = settings.Get(EnabledKey, false);
            Load();
        }

        /// <summary>Raised when the model is loaded, removed, or switched on or off.</summary>
        public event EventHandler? Changed;

        /// <summary>The loaded model, on or off; null when there is none.</summary>
        public GeoidGrid? Grid => grid;

        /// <summary>Whether the user switched the model on.</summary>
        public bool IsEnabled { get; private set; }

        /// <summary>The model in use: loaded and switched on; null otherwise.</summary>
        public GeoidGrid? Active => IsEnabled ? grid : null;

        /// <summary>The model's height above the ellipsoid at a place, when the model is in use and covers it.</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <returns>N in metres, or null.</returns>
        public double? Undulation(double latitude, double longitude)
        {
            return Active?.Undulation(latitude, longitude);
        }

        /// <summary>
        /// The epoch with its height from the model: H = h − N. Unchanged when the model is off, does not cover the place,
        /// or the receiver gives no ellipsoidal height.
        /// </summary>
        /// <param name="s">The receiver's epoch.</param>
        /// <returns>The epoch to use.</returns>
        public GnssSnapshot Apply(GnssSnapshot s)
        {
            if (Active is not GeoidGrid model || s.Latitude is not double lat || s.Longitude is not double lon
                || s.EllipsoidalHeight is not double h || model.Undulation(lat, lon) is not double n)
            {
                return s;
            }

            return s with { AltitudeMsl = h - n, GeoidSeparation = n, HeightModel = model.Name };
        }

        /// <summary>Reads a grid file, keeps a copy and uses it from now on in place of the previous one.</summary>
        /// <param name="file">The file the user chose.</param>
        /// <returns>The model.</returns>
        /// <exception cref="GeoidGridException">The file is not a grid that can be read.</exception>
        public async Task<GeoidGrid> ImportAsync(PickedFile file)
        {
            Directory.CreateDirectory(directory);
            var extension = Path.GetExtension(file.FileName);
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
            try
            {
                await using (var src = await file.OpenReadAsync())
                await using (var dst = File.Create(path))
                {
                    await src.CopyToAsync(dst);
                }

                var model = await Task.Run(() => Read(path, file.FileName));
                var old = settings.Get(FileKey, string.Empty);
                settings.Set(FileKey, Path.GetFileName(path) + "|" + file.FileName);
                DeleteStored(old);
                grid = model;
                SetEnabled(true);
                return model;
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }

        /// <summary>Removes the model and its file.</summary>
        public void Remove()
        {
            DeleteStored(settings.Get(FileKey, string.Empty));
            settings.Remove(FileKey);
            grid = null;
            SetEnabled(false);
        }

        /// <summary>Switches the model on or off.</summary>
        /// <param name="enabled">Whether to use the model.</param>
        public void SetEnabled(bool enabled)
        {
            IsEnabled = enabled;
            settings.Set(EnabledKey, enabled);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Reads a grid from a file.</summary>
        /// <param name="path">The file's path.</param>
        /// <param name="fileName">The name the user gave the file, for the format and the model's name.</param>
        /// <returns>The model.</returns>
        private static GeoidGrid Read(string path, string fileName)
        {
            using var stream = File.OpenRead(path);
            return GeoidGridReader.Read(stream, fileName);
        }

        /// <summary>Loads the stored model; a file that no longer reads is forgotten.</summary>
        private void Load()
        {
            var stored = settings.Get(FileKey, string.Empty);
            if (stored.Length == 0)
            {
                return;
            }

            var parts = stored.Split('|', 2);
            try
            {
                grid = Read(Path.Combine(directory, parts[0]), parts.Length > 1 ? parts[1] : parts[0]);
            }
            catch (Exception ex) when (ex is IOException or GeoidGridException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The geoid model {File} could not be loaded", stored);
                settings.Remove(FileKey);
            }
        }

        /// <summary>Deletes a stored grid file.</summary>
        /// <param name="stored">The setting's value: the file's name in the folder, a bar, the user's name for it.</param>
        private void DeleteStored(string stored)
        {
            if (stored.Length == 0)
            {
                return;
            }

            try
            {
                File.Delete(Path.Combine(directory, stored.Split('|', 2)[0]));
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "The old geoid file could not be deleted");
            }
        }
    }
}
