using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using GeoMap.Core.Ogc;
using Microsoft.Maui.Storage;

namespace GeoMap.App.Services
{
    /// <summary>The base maps to choose from.</summary>
    public enum Basemap
    {
        Osm,
        Imagery,
        Topo,
        None,
    }

    /// <summary>A layer from an external WMS or WFS service, as saved in preferences.</summary>
    public sealed record MapOverlay
    {
        /// <summary>A unique id, also the key of the layer's tile cache.</summary>
        public string Id { get; init; } = Guid.NewGuid().ToString("N");

        /// <summary>WMS or WFS.</summary>
        public OgcServiceKind Kind { get; init; }

        /// <summary>The GetMap or GetFeature address from the capabilities (or the address the user gave).</summary>
        public string Url { get; init; } = "";

        /// <summary>The service version from the capabilities, e.g. "1.3.0".</summary>
        public string Version { get; init; } = "";

        /// <summary>The service's title, shown under the layer name.</summary>
        public string ServiceTitle { get; init; } = "";

        /// <summary>The layer or feature type name to request.</summary>
        public string LayerName { get; init; } = "";

        /// <summary>The layer's title for the user.</summary>
        public string Title { get; init; } = "";

        /// <summary>WMS: the Web Mercator CRS name the service uses. WFS: unused.</summary>
        public string? Crs { get; init; }

        /// <summary>WMS image format, or WFS output format (null = GML).</summary>
        public string? Format { get; init; }

        /// <summary>WFS: the default CRS of the feature type.</summary>
        public string? DefaultCrs { get; init; }

        /// <summary>The CRS codes the layer offers, as the service wrote them.</summary>
        public IReadOnlyList<string> CrsList { get; init; } = [];

        /// <summary>An imported MBTiles file (in AppData/mbtiles) instead of a service.</summary>
        public string? MbTilesPath { get; init; }

        /// <summary>Whether the layer is shown on the map.</summary>
        public bool Visible { get; init; } = true;

        /// <summary>The layer's opacity, 0.1–1.</summary>
        public double Opacity { get; init; } = 1.0;

        /// <summary>Whether the layer is an imported MBTiles file.</summary>
        [JsonIgnore] public bool IsMbTiles => MbTilesPath is not null;

        /// <summary>Whether the layer is a WMS service.</summary>
        [JsonIgnore] public bool IsWms => !IsMbTiles && Kind == OgcServiceKind.Wms;

        /// <summary>Whether the layer is a WFS service.</summary>
        [JsonIgnore] public bool IsWfs => !IsMbTiles && Kind == OgcServiceKind.Wfs;

        /// <summary>The layer as the OGC classes describe it, for requests.</summary>
        public OgcLayer AsOgcLayer()
        {
            return new(LayerName, Title, CrsList, DefaultCrs);
        }
    }

    /// <summary>The base map and the external WMS/WFS layers. All calls on the main thread.</summary>
    public sealed class MapLayersService
    {
        public const string UserAgent = "GeoMap/0.1";
        private const string BasemapKey = "map.basemap";
        private const string OverlaysKey = "map.overlays";

        private readonly List<MapOverlay> overlays = [];
        private readonly Dictionary<string, string> status = [];

        /// <summary>Loads the chosen base map and the saved layers from the preferences.</summary>
        public MapLayersService()
        {
            Basemap = (Basemap)Preferences.Default.Get(BasemapKey, (int)Basemap.Osm);
            try
            {
                if (JsonSerializer.Deserialize(Preferences.Default.Get(OverlaysKey, "[]"), OverlayJson.Default.ListMapOverlay) is { } saved)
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
        public string? Status(string id)
        {
            return status.GetValueOrDefault(id);
        }

        /// <summary>Sets or clears (null) a layer's status line and raises <see cref="StatusChanged"/>.</summary>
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
        public void SetBasemap(Basemap basemap)
        {
            if (basemap == Basemap)
            {
                return;
            }

            Basemap = basemap;
            Preferences.Default.Set(BasemapKey, (int)basemap);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Adds a layer on top and remembers it.</summary>
        public void Add(MapOverlay overlay)
        {
            overlays.Add(overlay);
            Save();
        }

        /// <summary>Removes a layer.</summary>
        public void Remove(string id)
        {
            overlays.RemoveAll(o => o.Id == id);
            status.Remove(id);
            Save();
        }

        /// <summary>Shows or hides a layer.</summary>
        public void SetVisible(string id, bool visible)
        {
            Update(id, o => o with { Visible = visible });
        }

        /// <summary>Sets a layer's opacity (kept within 0.1–1).</summary>
        public void SetOpacity(string id, double opacity)
        {
            Update(id, o => o with { Opacity = Math.Clamp(opacity, 0.1, 1) });
        }

        /// <summary>Moves a layer one place up (drawn later, on top) or down.</summary>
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
            Preferences.Default.Set(OverlaysKey, JsonSerializer.Serialize(overlays, OverlayJson.Default.ListMapOverlay));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Source-generated, so it survives trimming in release builds.</summary>
    [JsonSerializable(typeof(List<MapOverlay>))]
    internal sealed partial class OverlayJson : JsonSerializerContext;
}
