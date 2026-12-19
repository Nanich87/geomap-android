namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Text.Json;
    using GeoMap.Core.Ogc;

    /// <summary>The base map and the external WMS/WFS layers. All calls on the main thread.</summary>
    public sealed class MapLayersService
    {
        public const string UserAgent = "GeoMap/0.1";
        private const string BasemapKey = "map.basemap";
        private const string OverlaysKey = "map.overlays";

        private readonly List<MapOverlay> overlays = [];
        private readonly Dictionary<string, string> status = [];
        private readonly ISettings settings;

        /// <summary>Loads the chosen base map and the saved layers from the preferences.</summary>
        /// <param name="settings">Keeps the settings between starts.</param>
        public MapLayersService(ISettings settings)
        {
            this.settings = settings;
            Basemap = (Basemap)settings.Get(BasemapKey, (int)Basemap.Osm);
            try
            {
                if (JsonSerializer.Deserialize(settings.Get(OverlaysKey, "[]"), OverlayJson.Default.ListMapOverlay) is List<MapOverlay> saved)
                {
                    overlays.AddRange(saved);
                }
            }
            catch (JsonException)
            {
            }

            Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            Http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GeoMap", "0.1"));
            Client = new OgcClient(Http);
        }

        /// <summary>Layers were added, removed, shown or hidden, or the base map changed: the map rebuilds its layers.</summary>
        public event EventHandler? Changed;

        /// <summary>A WFS layer's status text changed ("120 обекта", an error): the layers list refreshes.</summary>
        public event EventHandler? StatusChanged;

        /// <summary>The HTTP client for services and tiles, with GeoMap's User-Agent.</summary>
        public HttpClient Http { get; }

        /// <summary>The OGC client over <see cref="Http"/>.</summary>
        public OgcClient Client { get; }

        /// <summary>The chosen base map.</summary>
        public Basemap Basemap { get; private set; }

        /// <summary>What the map shows now (set by the map page), for "download the visible area".</summary>
        public (double MinLon, double MinLat, double MaxLon, double MaxLat, double Resolution)? CurrentView { get; set; }

        /// <summary>The added layers; the first is drawn lowest.</summary>
        public IReadOnlyList<MapOverlay> Overlays => overlays;

        /// <summary>A layer's status line (loading, errors, download progress); null when there is none.</summary>
        /// <param name="id">The layer's ID.</param>
        /// <returns>The status, or null.</returns>
        public string? Status(string id)
        {
            return status.GetValueOrDefault(id);
        }

        /// <summary>Sets or clears (null) a layer's status line and raises <see cref="StatusChanged"/>.</summary>
        /// <param name="id">The layer's ID.</param>
        /// <param name="text">The status, or null to clear it.</param>
        public void SetStatus(string id, string? text)
        {
            if (text is null)
            {
                status.Remove(id);
            }
            else
            {
                status[id] = text;
            }

            StatusChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Chooses the base map and remembers it.</summary>
        /// <param name="basemap">The base map.</param>
        public void SetBasemap(Basemap basemap)
        {
            if (basemap == Basemap)
            {
                return;
            }

            Basemap = basemap;
            settings.Set(BasemapKey, (int)basemap);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Adds a layer on top and remembers it.</summary>
        /// <param name="overlay">The layer.</param>
        public void Add(MapOverlay overlay)
        {
            overlays.Add(overlay);
            Save();
        }

        /// <summary>Removes a layer.</summary>
        /// <param name="id">The layer's ID.</param>
        public void Remove(string id)
        {
            overlays.RemoveAll(o => o.Id == id);
            status.Remove(id);
            Save();
        }

        /// <summary>Shows or hides a layer.</summary>
        /// <param name="id">The layer's ID.</param>
        /// <param name="visible">Whether to show it.</param>
        public void SetVisible(string id, bool visible)
        {
            Update(id, o => o with { Visible = visible });
        }

        /// <summary>Sets a layer's opacity (kept within 0.1–1).</summary>
        /// <param name="id">The layer's ID.</param>
        /// <param name="opacity">The opacity, 0.1 to 1.</param>
        public void SetOpacity(string id, double opacity)
        {
            Update(id, o => o with { Opacity = Math.Clamp(opacity, 0.1, 1) });
        }

        /// <summary>Moves a layer one place up (drawn later, on top) or down.</summary>
        /// <param name="id">The layer's ID.</param>
        /// <param name="delta">+1 to move it up, −1 to move it down.</param>
        public void Move(string id, int delta)
        {
            var i = overlays.FindIndex(o => o.Id == id);
            var j = i + delta;
            if (i < 0 || j < 0 || j >= overlays.Count)
            {
                return;
            }

            (overlays[i], overlays[j]) = (overlays[j], overlays[i]);
            Save();
        }

        /// <summary>Replaces a layer with a changed copy and saves.</summary>
        /// <param name="id">The layer's ID.</param>
        /// <param name="change">Makes the changed copy.</param>
        private void Update(string id, Func<MapOverlay, MapOverlay> change)
        {
            var i = overlays.FindIndex(o => o.Id == id);
            if (i < 0)
            {
                return;
            }

            overlays[i] = change(overlays[i]);
            Save();
        }

        /// <summary>Saves the layers in the preferences and raises <see cref="Changed"/>.</summary>
        private void Save()
        {
            settings.Set(OverlaysKey, JsonSerializer.Serialize(overlays, OverlayJson.Default.ListMapOverlay));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
