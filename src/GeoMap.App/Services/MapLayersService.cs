using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using GeoMap.Core.Ogc;

namespace GeoMap.App.Services;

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
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public OgcServiceKind Kind { get; init; }
    /// <summary>The GetMap or GetFeature address from the capabilities (or the address the user gave).</summary>
    public string Url { get; init; } = "";
    public string Version { get; init; } = "";
    public string ServiceTitle { get; init; } = "";
    public string LayerName { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>WMS: the Web Mercator CRS name the service uses. WFS: unused.</summary>
    public string? Crs { get; init; }
    /// <summary>WMS image format, or WFS output format (null = GML).</summary>
    public string? Format { get; init; }
    public string? DefaultCrs { get; init; }
    public IReadOnlyList<string> CrsList { get; init; } = [];
    /// <summary>An imported MBTiles file (in AppData/mbtiles) instead of a service.</summary>
    public string? MbTilesPath { get; init; }
    public bool Visible { get; init; } = true;
    public double Opacity { get; init; } = 1.0;

    [JsonIgnore] public bool IsMbTiles => MbTilesPath is not null;
    [JsonIgnore] public bool IsWms => !IsMbTiles && Kind == OgcServiceKind.Wms;
    [JsonIgnore] public bool IsWfs => !IsMbTiles && Kind == OgcServiceKind.Wfs;

    public OgcLayer AsOgcLayer() => new(LayerName, Title, CrsList, DefaultCrs);
}

/// <summary>The base map and the external WMS/WFS layers. All calls on the main thread.</summary>
public sealed class MapLayersService
{
    private const string BasemapKey = "map.basemap";
    private const string OverlaysKey = "map.overlays";
    public const string UserAgent = "GeoMap/0.1";

    private readonly List<MapOverlay> _overlays = [];
    private readonly Dictionary<string, string> _status = [];

    public MapLayersService()
    {
        Basemap = (Basemap)Preferences.Default.Get(BasemapKey, (int)Basemap.Osm);
        try
        {
            if (JsonSerializer.Deserialize(Preferences.Default.Get(OverlaysKey, "[]"), OverlayJson.Default.ListMapOverlay) is { } saved)
                _overlays.AddRange(saved);
        }
        catch (JsonException)
        {
        }

        Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        Http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GeoMap", "0.1"));
        Client = new OgcClient(Http);
    }

    public HttpClient Http { get; }
    public OgcClient Client { get; }

    public Basemap Basemap { get; private set; }

    /// <summary>What the map shows now (set by the map page), for "download the visible area".</summary>
    public (double MinLon, double MinLat, double MaxLon, double MaxLat, double Resolution)? CurrentView { get; set; }
    public IReadOnlyList<MapOverlay> Overlays => _overlays;

    /// <summary>Layers were added, removed, shown or hidden, or the base map changed: the map rebuilds its layers.</summary>
    public event EventHandler? Changed;

    /// <summary>A WFS layer's status text changed ("120 обекта", an error): the layers list refreshes.</summary>
    public event EventHandler? StatusChanged;

    public string? Status(string id) => _status.GetValueOrDefault(id);

    public void SetStatus(string id, string? text)
    {
        if (text is null)
            _status.Remove(id);
        else
            _status[id] = text;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetBasemap(Basemap basemap)
    {
        if (basemap == Basemap)
            return;
        Basemap = basemap;
        Preferences.Default.Set(BasemapKey, (int)basemap);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Add(MapOverlay overlay)
    {
        _overlays.Add(overlay);
        Save();
    }

    public void Remove(string id)
    {
        _overlays.RemoveAll(o => o.Id == id);
        _status.Remove(id);
        Save();
    }

    public void SetVisible(string id, bool visible) => Update(id, o => o with { Visible = visible });

    public void SetOpacity(string id, double opacity) => Update(id, o => o with { Opacity = Math.Clamp(opacity, 0.1, 1) });

    /// <summary>Moves a layer one place up (drawn later, on top) or down.</summary>
    public void Move(string id, int delta)
    {
        var i = _overlays.FindIndex(o => o.Id == id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _overlays.Count)
            return;
        (_overlays[i], _overlays[j]) = (_overlays[j], _overlays[i]);
        Save();
    }

    private void Update(string id, Func<MapOverlay, MapOverlay> change)
    {
        var i = _overlays.FindIndex(o => o.Id == id);
        if (i < 0)
            return;
        _overlays[i] = change(_overlays[i]);
        Save();
    }

    private void Save()
    {
        Preferences.Default.Set(OverlaysKey, JsonSerializer.Serialize(_overlays, OverlayJson.Default.ListMapOverlay));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Source-generated, so it survives trimming in release builds.</summary>
[JsonSerializable(typeof(List<MapOverlay>))]
internal sealed partial class OverlayJson : JsonSerializerContext;
