using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Ogc;

namespace GeoMap.App.ViewModels;

public sealed partial class OverlayItem(MapOverlay overlay, string status, bool isFirst, bool isLast) : ObservableObject
{
    public MapOverlay Overlay { get; } = overlay;
    public string Title => Overlay.Title;
    public string Details => (Overlay.IsMbTiles ? $"MBTiles · {Overlay.ServiceTitle}" : $"{(Overlay.IsWms ? "WMS" : "WFS")} · {Overlay.ServiceTitle}") +
                             (status.Length > 0 ? $"\n{status}" : "");
    public bool CanMoveUp => !isLast;
    public bool CanMoveDown => !isFirst;

    [ObservableProperty] private bool visible = overlay.Visible;
}

/// <summary>Base map choice and the list of WMS/WFS layers.</summary>
public sealed partial class LayersViewModel : ObservableObject
{
    private const string LastUrlKey = "layers.lastUrl";

    private readonly MapLayersService _layers;
    private readonly TileCacheService _tiles;
    private readonly TileDownloadService _downloads;
    private bool _refreshing;

    public LayersViewModel(MapLayersService layers, TileCacheService tiles, TileDownloadService downloads)
    {
        _layers = layers;
        _tiles = tiles;
        _downloads = downloads;
        _layers.Changed += (_, _) => Refresh();
        _layers.StatusChanged += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<OverlayItem> Items { get; } = [];

    [ObservableProperty] private bool isOsm;
    [ObservableProperty] private bool isImagery;
    [ObservableProperty] private bool isTopo;
    [ObservableProperty] private bool isNone;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string busyText = "";
    [ObservableProperty] private bool hasOverlays;
    [ObservableProperty] private string cacheText = "";

    /// <summary>Sizes of the tile caches and imported files (called when the page opens).</summary>
    public void RefreshCacheInfo()
    {
        static string Mb(long b) => $"{b / 1024.0 / 1024:0.0} MB";
        CacheText = $"На устройството: кеш {Mb(_tiles.CacheBytes())}, MBTiles {Mb(_tiles.ImportedBytes())}. " +
                    "Подложките пазят разгледаните плочки, до " + Mb(TileCacheService.BasemapLimitBytes) + " всяка.";
    }

    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        if (!await Shell.Current.DisplayAlertAsync("Изчистване на кеша",
                "Да изтрия ли всички запазени плочки, включително изтеглените райони на WMS слоевете? Внесените MBTiles файлове остават.",
                "Изчисти", "Отказ"))
            return;
        _tiles.ClearCaches();
        RefreshCacheInfo();
        _layers.SetBasemap(_layers.Basemap); // no change; the map keeps its layers and refetches when needed
    }

    [RelayCommand]
    private async Task AddMbTilesAsync()
    {
        FileResult? file;
        try
        {
            file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Изберете .mbtiles файл" });
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка", ex.Message, "OK");
            return;
        }
        if (file is null)
            return;

        var path = Path.Combine(_tiles.ImportDirectory, Guid.NewGuid().ToString("N") + ".mbtiles");
        IsBusy = true;
        BusyText = "Копиране на файла…";
        try
        {
            await using (var src = await file.OpenReadAsync())
            await using (var dst = File.Create(path))
                await src.CopyToAsync(dst);

            var m = _tiles.Imported(path);
            if (!m.IsRaster)
            {
                _tiles.Delete(path);
                await Shell.Current.DisplayAlertAsync("Неподдържан формат",
                    $"Файлът е с плочки „{m.Format}“. Поддържат се растерни MBTiles (png, jpg, webp); векторните (pbf) още не.", "OK");
                return;
            }
            var (count, _) = m.Stats();
            var zoom = m.MinZoom is { } a && m.MaxZoom is { } b ? $"zoom {a}–{b}" : "";
            _layers.Add(new MapOverlay
            {
                Kind = OgcServiceKind.Wms,
                MbTilesPath = path,
                Title = m.Name,
                ServiceTitle = $"{file.FileName}, {count} плочки {zoom}".Trim(),
                LayerName = file.FileName,
            });
        }
        catch (Exception ex)
        {
            _tiles.Delete(path);
            await Shell.Current.DisplayAlertAsync("Файлът не може да се отвори", ex.Message, "OK");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task MenuAsync(OverlayItem? item)
    {
        if (item is null)
            return;
        var o = item.Overlay;
        const string opacity = "Плътност…", download = "Изтегли видимия район…", stop = "Спри изтеглянето",
            share = "Сподели като MBTiles", clear = "Изчисти кеша на слоя";
        var actions = new List<string> { opacity };
        if (o.IsWms)
        {
            actions.Add(_downloads.IsRunning(o.Id) ? stop : download);
            actions.Add(share);
            actions.Add(clear);
        }
        else if (o.IsMbTiles)
        {
            actions.Add(share);
        }

        var choice = await Shell.Current.DisplayActionSheetAsync(o.Title, "Затвори", null, actions.ToArray());
        switch (choice)
        {
            case opacity:
                await OpacityAsync(item);
                break;
            case download:
                await DownloadAsync(o);
                break;
            case stop:
                _downloads.Cancel(o.Id);
                break;
            case share:
                await ShareAsync(o);
                break;
            case clear:
                _tiles.Cache(Views.MapLayerFactory.CacheKey(o), o.Title).Clear();
                _layers.SetStatus(o.Id, "Кешът е изчистен.");
                RefreshCacheInfo();
                break;
        }
    }

    private async Task DownloadAsync(MapOverlay o)
    {
        if (_layers.CurrentView is not { } v)
        {
            await Shell.Current.DisplayAlertAsync("Няма карта", "Отворете картата и покажете района, който искате.", "OK");
            return;
        }
        var box = (v.MinLon, v.MinLat, v.MaxLon, v.MaxLat);
        var current = Core.Tiles.TileMath.ZoomFor(v.Resolution);
        var minZoom = Math.Max(0, current - 4); // a few overview levels cost almost nothing

        var options = new List<(string Text, int MaxZoom)>();
        for (var z = Math.Max(current, 12); z <= 20; z++)
        {
            var n = Core.Tiles.TileMath.Count(box, minZoom, z);
            if (n > TileDownloadService.MaxTiles)
                break;
            options.Add(($"до zoom {z}: {n} плочки, ~{n * 15 / 1024.0:0} MB", z));
        }
        if (options.Count == 0)
        {
            await Shell.Current.DisplayAlertAsync("Твърде голям район",
                $"Видимият район е повече от {TileDownloadService.MaxTiles} плочки. Приближете картата.", "OK");
            return;
        }
        var choice = await Shell.Current.DisplayActionSheetAsync($"Изтегляне на „{o.Title}“ за видимия район (от zoom {minZoom})",
            "Отказ", null, options.Select(x => x.Text).ToArray());
        var picked = options.FindIndex(x => x.Text == choice);
        if (picked < 0)
            return;
        _downloads.Start(o, box, minZoom, options[picked].MaxZoom);
    }

    private async Task ShareAsync(MapOverlay o)
    {
        try
        {
            string source;
            if (o.IsMbTiles)
            {
                source = o.MbTilesPath!;
            }
            else
            {
                var m = _tiles.Cache(Views.MapLayerFactory.CacheKey(o), o.Title);
                m.Checkpoint();
                source = m.Path;
            }
            var dir = Path.Combine(FileSystem.CacheDirectory, "export");
            Directory.CreateDirectory(dir);
            var name = string.Concat(o.Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
            var target = Path.Combine(dir, (name.Length > 0 ? name : "tiles") + ".mbtiles");
            File.Copy(source, target, overwrite: true);
            await Share.Default.RequestAsync(new ShareFileRequest(o.Title, new ShareFile(target, "application/vnd.sqlite3")));
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка", ex.Message, "OK");
        }
    }

    partial void OnIsOsmChanged(bool value) { if (value) Choose(Basemap.Osm); }
    partial void OnIsImageryChanged(bool value) { if (value) Choose(Basemap.Imagery); }
    partial void OnIsTopoChanged(bool value) { if (value) Choose(Basemap.Topo); }
    partial void OnIsNoneChanged(bool value) { if (value) Choose(Basemap.None); }

    private void Choose(Basemap b)
    {
        if (!_refreshing)
            _layers.SetBasemap(b);
    }

    private void Refresh()
    {
        _refreshing = true;
        IsOsm = _layers.Basemap == Basemap.Osm;
        IsImagery = _layers.Basemap == Basemap.Imagery;
        IsTopo = _layers.Basemap == Basemap.Topo;
        IsNone = _layers.Basemap == Basemap.None;
        _refreshing = false;

        Items.Clear();
        // Top of the list = drawn on top.
        var list = _layers.Overlays;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            var item = new OverlayItem(list[i], _layers.Status(list[i].Id) ?? "", i == 0, i == list.Count - 1);
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OverlayItem.Visible))
                    _layers.SetVisible(item.Overlay.Id, item.Visible);
            };
            Items.Add(item);
        }
        HasOverlays = Items.Count > 0;
    }

    [RelayCommand]
    private Task AddWmsAsync() => AddAsync(OgcServiceKind.Wms);

    [RelayCommand]
    private Task AddWfsAsync() => AddAsync(OgcServiceKind.Wfs);

    private async Task AddAsync(OgcServiceKind kind)
    {
        var name = kind == OgcServiceKind.Wms ? "WMS" : "WFS";
        var url = await Shell.Current.DisplayPromptAsync($"Добави {name}", "Адрес на услугата (може и целият GetCapabilities адрес):",
            "Напред", "Отказ", "https://…", initialValue: Preferences.Default.Get(LastUrlKey, ""), keyboard: Keyboard.Url);
        if (string.IsNullOrWhiteSpace(url))
            return;

        OgcCapabilities caps;
        IsBusy = true;
        BusyText = "Четене на услугата…";
        try
        {
            caps = await _layers.Client.GetCapabilitiesAsync(url, kind);
            Preferences.Default.Set(LastUrlKey, url.Trim());
        }
        catch (Exception ex) when (ex is OgcException or HttpRequestException or TaskCanceledException)
        {
            await Shell.Current.DisplayAlertAsync("Услугата не може да се прочете",
                ex is TaskCanceledException ? "Няма отговор от услугата." : ex.Message, "OK");
            return;
        }
        finally
        {
            IsBusy = false;
        }

        var layers = caps.Layers.ToList();
        var titles = layers.Select((l, i) => $"{i + 1}. {l.Title}").ToArray();
        var choice = await Shell.Current.DisplayActionSheetAsync(caps.Title, "Отказ", null, titles);
        var index = Array.IndexOf(titles, choice);
        if (index < 0)
            return;
        var layer = layers[index];
        var operationUrl = caps.OperationUrl is { Length: > 0 } op ? op : OgcUrl.Normalize(url);

        MapOverlay overlay;
        if (kind == OgcServiceKind.Wms)
        {
            if (OgcCrs.WmsCrsName(layer) is not { } crs)
            {
                await Shell.Current.DisplayAlertAsync("Неподдържана проекция",
                    $"Слоят „{layer.Title}“ не се предлага в EPSG:3857, CRS:84, EPSG:4258 или EPSG:4326. Предлага: {string.Join(", ", layer.Crs.Take(8))}.", "OK");
                return;
            }
            overlay = new MapOverlay
            {
                Kind = kind, Url = operationUrl, Version = caps.Version, ServiceTitle = caps.Title,
                LayerName = layer.Name, Title = layer.Title, Crs = crs, Format = WmsRequest.ChooseFormat(caps.Formats),
                CrsList = layer.Crs,
            };
        }
        else
        {
            try
            {
                _ = WfsRequest.Candidates(operationUrl, caps.Version, layer, null, (0, 0, 1, 1), 1);
            }
            catch (OgcException ex)
            {
                await Shell.Current.DisplayAlertAsync("Неподдържана проекция", ex.Message, "OK");
                return;
            }
            overlay = new MapOverlay
            {
                Kind = kind, Url = operationUrl, Version = caps.Version, ServiceTitle = caps.Title,
                LayerName = layer.Name, Title = layer.Title, Format = WfsRequest.JsonFormat(caps.Formats),
                DefaultCrs = layer.DefaultCrs, CrsList = layer.Crs,
            };
        }
        _layers.Add(overlay);
    }

    [RelayCommand]
    private async Task RemoveAsync(OverlayItem? item)
    {
        if (item is null)
            return;
        var o = item.Overlay;
        var extra = o.IsMbTiles ? " Файлът ще бъде изтрит от приложението." : o.IsWms ? " Изтеглените плочки също се изтриват." : "";
        if (!await Shell.Current.DisplayAlertAsync("Премахване", $"Да премахна ли слоя „{item.Title}“?{extra}", "Премахни", "Отказ"))
            return;
        _downloads.Cancel(o.Id);
        _layers.Remove(o.Id); // the map drops the layer first
        if (o.IsMbTiles)
            _tiles.Delete(o.MbTilesPath!);
        else if (o.IsWms)
            _tiles.Delete(_tiles.CachePath(Views.MapLayerFactory.CacheKey(o)));
        RefreshCacheInfo();
    }

    [RelayCommand]
    private void MoveUp(OverlayItem? item)
    {
        if (item is not null)
            _layers.Move(item.Overlay.Id, +1);
    }

    [RelayCommand]
    private void MoveDown(OverlayItem? item)
    {
        if (item is not null)
            _layers.Move(item.Overlay.Id, -1);
    }

    private async Task OpacityAsync(OverlayItem? item)
    {
        if (item is null)
            return;
        string[] options = ["100 %", "75 %", "50 %", "25 %"];
        var choice = await Shell.Current.DisplayActionSheetAsync($"Плътност: {item.Title}", "Отказ", null, options);
        var i = Array.IndexOf(options, choice);
        if (i >= 0)
            _layers.SetOpacity(item.Overlay.Id, 1 - i * 0.25);
    }
}
