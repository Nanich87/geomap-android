namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Ogc;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>Base map choice and the list of WMS/WFS layers.</summary>
    public sealed partial class LayersViewModel : ObservableObject
    {
        private const string LastUrlKey = "layers.lastUrl";

        private readonly MapLayersService layers;
        private readonly TileCacheService tiles;
        private readonly TileDownloadService downloads;
        private readonly IDialogService dialogs;
        private readonly ISettings settings;
        private readonly IAppEnvironment environment;
        private readonly IShareService sharing;
        private readonly IFilePickerService filePicker;
        private bool refreshing;

        /// <summary>Creates the view model and follows the layer list.</summary>
        /// <param name="layers">The map layers.</param>
        /// <param name="tiles">The tile caches.</param>
        /// <param name="downloads">The offline downloads.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="environment">Where the app keeps its files.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        /// <param name="filePicker">Lets the user choose a file.</param>
        public LayersViewModel(MapLayersService layers, TileCacheService tiles, TileDownloadService downloads, IDialogService dialogs, ISettings settings, IAppEnvironment environment, IShareService sharing, IFilePickerService filePicker)
        {
            this.sharing = sharing;
            this.filePicker = filePicker;
            this.dialogs = dialogs;
            this.settings = settings;
            this.environment = environment;
            this.layers = layers;
            this.tiles = tiles;
            this.downloads = downloads;
            this.layers.Changed += (_, _) => Refresh();
            this.layers.StatusChanged += (_, _) => Refresh();
            Refresh();
        }

        /// <summary>Whether OpenStreetMap is the base map.</summary>
        [ObservableProperty]
        public partial bool IsOsm { get; set; }

        /// <summary>Whether the MAF orthophoto is the base map.</summary>
        [ObservableProperty]
        public partial bool IsImagery { get; set; }

        /// <summary>Whether OpenTopoMap is the base map.</summary>
        [ObservableProperty]
        public partial bool IsTopo { get; set; }

        /// <summary>Whether the map has no base map.</summary>
        [ObservableProperty]
        public partial bool IsNone { get; set; }

        /// <summary>Whether a service is being read, so the buttons wait.</summary>
        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        /// <summary>What is being done while busy, e.g. reading a service.</summary>
        [ObservableProperty]
        public partial string BusyText { get; set; } = string.Empty;

        /// <summary>Whether there are WMS/WFS or MBTiles layers to list.</summary>
        [ObservableProperty]
        public partial bool HasOverlays { get; set; }

        /// <summary>The sizes of the tile caches and imported files.</summary>
        [ObservableProperty]
        public partial string CacheText { get; set; } = string.Empty;

        /// <summary>The layer rows, top layer first.</summary>
        public ObservableCollection<OverlayItem> Items { get; } = [];

        /// <summary>Sizes of the tile caches and imported files (called when the page opens).</summary>
        public void RefreshCacheInfo()
        {
            CacheText = string.Format(CultureInfo.CurrentCulture, Strings.StorageSummary, FormatMegabytes(tiles.CacheBytes()), FormatMegabytes(tiles.ImportedBytes())) +
                        Strings.BaseMapCachePrefix + FormatMegabytes(TileCacheService.BasemapLimitBytes) + Strings.BaseMapCacheSuffix;
        }

        /// <summary>A size in megabytes with one decimal.</summary>
        /// <param name="bytes">The size in bytes.</param>
        /// <returns>The size as text, e.g. "12.3 MB".</returns>
        private static string FormatMegabytes(long bytes)
        {
            return $"{bytes / 1024.0 / 1024:0.0} MB";
        }

        /// <summary>Deletes every cached tile after asking.</summary>
        [RelayCommand]
        private async Task ClearCacheAsync()
        {
            if (!await dialogs.DisplayAlertAsync(
                Strings.ClearCacheTitle,
                Strings.ClearCacheQuestion,
                Strings.Clear,
                Strings.Cancel))
            {
                return;
            }

            tiles.ClearCaches();
            RefreshCacheInfo();
            layers.SetBasemap(layers.Basemap); // no change; the map keeps its layers and refetches when needed
        }

        /// <summary>Imports a raster MBTiles file chosen by the user as a layer.</summary>
        [RelayCommand]
        private async Task AddMbTilesAsync()
        {
            PickedFile? file;
            try
            {
                file = await filePicker.PickFileAsync(Strings.ChooseMbTilesFile);
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, ex.Message, "OK");
                return;
            }

            if (file is null)
            {
                return;
            }

            var path = Path.Combine(tiles.ImportDirectory, Guid.NewGuid().ToString("N") + ".mbtiles");
            IsBusy = true;
            BusyText = Strings.CopyingFile;
            try
            {
                await using (var src = await file.OpenReadAsync())
                await using (var dst = File.Create(path))
                {
                    await src.CopyToAsync(dst);
                }

                var m = tiles.Imported(path);
                if (!m.IsRaster)
                {
                    tiles.Delete(path);
                    await dialogs.DisplayAlertAsync(
                        Strings.UnsupportedFormat,
                        string.Format(CultureInfo.CurrentCulture, Strings.UnsupportedTileFormat, m.Format),
                        "OK");
                    return;
                }

                var (count, _) = m.Stats();
                var zoom = m.MinZoom is int a && m.MaxZoom is int b ? $"zoom {a}–{b}" : string.Empty;
                layers.Add(new MapOverlay
                {
                    Kind = OgcServiceKind.Wms,
                    MbTilesPath = path,
                    Title = m.Name,
                    ServiceTitle = string.Format(CultureInfo.CurrentCulture, Strings.MbTilesLayerStatus, file.FileName, count, zoom).Trim(),
                    LayerName = file.FileName,
                });
            }
            catch (Exception ex)
            {
                tiles.Delete(path);
                await dialogs.DisplayAlertAsync(Strings.CannotOpenFile, ex.Message, "OK");
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>The layer menu: opacity, offline download, sharing and clearing its cache.</summary>
        /// <param name="item">The layer's row.</param>
        [RelayCommand]
        private async Task MenuAsync(OverlayItem? item)
        {
            if (item is null)
            {
                return;
            }

            var o = item.Overlay;
            string opacity = Strings.OpacityMenu, download = Strings.DownloadVisibleArea, stop = Strings.StopDownload,
                share = Strings.ShareAsMbTiles, clear = Strings.ClearLayerCache;
            var actions = new List<string> { opacity };
            if (o.IsWms)
            {
                actions.Add(downloads.IsRunning(o.Id) ? stop : download);
                actions.Add(share);
                actions.Add(clear);
            }
            else if (o.IsMbTiles)
            {
                actions.Add(share);
            }

            var choice = await dialogs.DisplayActionSheetAsync(o.Title, Strings.Close, null, actions.ToArray());

            // The choices are translated texts, not constants, so they are compared one by one.
            if (choice == opacity)
            {
                await OpacityAsync(item);
            }
            else if (choice == download)
            {
                await DownloadAsync(o);
            }
            else if (choice == stop)
            {
                downloads.Cancel(o.Id);
            }
            else if (choice == share)
            {
                await ShareAsync(o);
            }
            else if (choice == clear)
            {
                tiles.Cache(TileSources.CacheKey(o), o.Title).Clear();
                layers.SetStatus(o.Id, Strings.CacheCleared);
                RefreshCacheInfo();
            }
        }

        /// <summary>Offers zoom ranges for the visible area with their tile counts and starts the download.</summary>
        /// <param name="o">The WMS layer.</param>
        private async Task DownloadAsync(MapOverlay o)
        {
            if (layers.CurrentView is not { } v)
            {
                await dialogs.DisplayAlertAsync(Strings.NoMap, Strings.OpenMapShowArea, "OK");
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
                {
                    break;
                }

                options.Add((string.Format(CultureInfo.CurrentCulture, Strings.ZoomOption, z, n, n * 15 / 1024.0), z));
            }

            if (options.Count == 0)
            {
                await dialogs.DisplayAlertAsync(
                    Strings.AreaTooLarge,
                    string.Format(CultureInfo.CurrentCulture, Strings.AreaTooLargeMessage, TileDownloadService.MaxTiles),
                    "OK");
                return;
            }

            var choice = await dialogs.DisplayActionSheetAsync(
                string.Format(CultureInfo.CurrentCulture, Strings.DownloadTitle, o.Title, minZoom),
                Strings.Cancel,
                null,
                options.Select(x => x.Text).ToArray());
            var picked = options.FindIndex(x => x.Text == choice);
            if (picked < 0)
            {
                return;
            }

            downloads.Start(o, box, minZoom, options[picked].MaxZoom);
        }

        /// <summary>Shares a layer's tiles as an MBTiles file.</summary>
        /// <param name="o">The layer.</param>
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
                    var m = tiles.Cache(TileSources.CacheKey(o), o.Title);
                    m.Checkpoint();
                    source = m.Path;
                }

                var dir = Path.Combine(environment.CacheDirectory, "export");
                Directory.CreateDirectory(dir);
                var name = string.Concat(o.Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
                var target = Path.Combine(dir, (name.Length > 0 ? name : "tiles") + ".mbtiles");
                File.Copy(source, target, overwrite: true);
                await sharing.ShareFileAsync(target, o.Title, "application/vnd.sqlite3");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, ex.Message, "OK");
            }
        }

        /// <summary>Chooses OpenStreetMap when its button is checked.</summary>
        /// <param name="value">Whether the button is checked.</param>
        partial void OnIsOsmChanged(bool value)
        {
            if (value)
            {
                Choose(Basemap.Osm);
            }
        }

        /// <summary>Chooses the orthophoto when its button is checked.</summary>
        /// <param name="value">Whether the button is checked.</param>
        partial void OnIsImageryChanged(bool value)
        {
            if (value)
            {
                Choose(Basemap.Imagery);
            }
        }

        /// <summary>Chooses OpenTopoMap when its button is checked.</summary>
        /// <param name="value">Whether the button is checked.</param>
        partial void OnIsTopoChanged(bool value)
        {
            if (value)
            {
                Choose(Basemap.Topo);
            }
        }

        /// <summary>Chooses no base map when its button is checked.</summary>
        /// <param name="value">Whether the button is checked.</param>
        partial void OnIsNoneChanged(bool value)
        {
            if (value)
            {
                Choose(Basemap.None);
            }
        }

        /// <summary>Sets the base map, unless the page is being filled.</summary>
        /// <param name="b">The base map.</param>
        private void Choose(Basemap b)
        {
            if (!refreshing)
            {
                layers.SetBasemap(b);
            }
        }

        /// <summary>Fills the page from the layer service.</summary>
        private void Refresh()
        {
            refreshing = true;
            IsOsm = layers.Basemap == Basemap.Osm;
            IsImagery = layers.Basemap == Basemap.Imagery;
            IsTopo = layers.Basemap == Basemap.Topo;
            IsNone = layers.Basemap == Basemap.None;
            refreshing = false;

            Items.Clear();

            // Top of the list = drawn on top.
            var list = layers.Overlays;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var item = new OverlayItem(list[i], layers.Status(list[i].Id) ?? string.Empty, i == 0, i == list.Count - 1);
                item.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(OverlayItem.Visible))
                    {
                        layers.SetVisible(item.Overlay.Id, item.Visible);
                    }
                };
                Items.Add(item);
            }

            HasOverlays = Items.Count > 0;
        }

        /// <summary>Adds a WMS layer.</summary>
        [RelayCommand]
        private Task AddWmsAsync()
        {
            return AddAsync(OgcServiceKind.Wms);
        }

        /// <summary>Adds a WFS layer.</summary>
        [RelayCommand]
        private Task AddWfsAsync()
        {
            return AddAsync(OgcServiceKind.Wfs);
        }

        /// <summary>Asks the service address, reads its capabilities, lets the user pick a layer and adds it.</summary>
        /// <param name="kind">WMS or WFS.</param>
        private async Task AddAsync(OgcServiceKind kind)
        {
            var name = kind == OgcServiceKind.Wms ? "WMS" : "WFS";
            var url = await dialogs.DisplayPromptAsync(
                string.Format(CultureInfo.CurrentCulture, Strings.AddService, name),
                Strings.ServiceAddressPrompt,
                Strings.Next,
                Strings.Cancel,
                "https://…",
                initialValue: settings.Get(LastUrlKey, string.Empty),
                keyboard: PromptKeyboard.Url);
            if (string.IsNullOrWhiteSpace(url))
            {
                return;
            }

            OgcCapabilities caps;
            IsBusy = true;
            BusyText = Strings.ReadingService;
            try
            {
                caps = await this.layers.Client.GetCapabilitiesAsync(url, kind);
                settings.Set(LastUrlKey, url.Trim());
            }
            catch (Exception ex) when (ex is OgcException or HttpRequestException or TaskCanceledException)
            {
                await dialogs.DisplayAlertAsync(
                    Strings.CannotReadService,
                    ex is TaskCanceledException ? Strings.NoServiceAnswer : ex.Message,
                    "OK");
                return;
            }
            finally
            {
                IsBusy = false;
            }

            var layers = caps.Layers.ToList();
            var titles = layers.Select((l, i) => $"{i + 1}. {l.Title}").ToArray();
            var choice = await dialogs.DisplayActionSheetAsync(caps.Title, Strings.Cancel, null, titles);
            var index = Array.IndexOf(titles, choice);
            if (index < 0)
            {
                return;
            }

            var layer = layers[index];
            var operationUrl = caps.OperationUrl is { Length: > 0 } op ? op : OgcUrl.Normalize(url);

            MapOverlay overlay;
            if (kind == OgcServiceKind.Wms)
            {
                if (OgcCrs.WmsCrsName(layer) is not string crs)
                {
                    await dialogs.DisplayAlertAsync(
                        Strings.UnsupportedProjection,
                        string.Format(CultureInfo.CurrentCulture, Strings.WmsNoKnownCrs, layer.Title, string.Join(", ", layer.Crs.Take(8))),
                        "OK");
                    return;
                }

                overlay = new MapOverlay
                {
                    Kind = kind,
                    Url = operationUrl,
                    Version = caps.Version,
                    ServiceTitle = caps.Title,
                    LayerName = layer.Name,
                    Title = layer.Title,
                    Crs = crs,
                    Format = WmsRequest.ChooseFormat(caps.Formats),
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
                    await dialogs.DisplayAlertAsync(Strings.UnsupportedProjection, ex.Message, "OK");
                    return;
                }

                overlay = new MapOverlay
                {
                    Kind = kind,
                    Url = operationUrl,
                    Version = caps.Version,
                    ServiceTitle = caps.Title,
                    LayerName = layer.Name,
                    Title = layer.Title,
                    Format = WfsRequest.JsonFormat(caps.Formats),
                    DefaultCrs = layer.DefaultCrs,
                    CrsList = layer.Crs,
                };
            }

            this.layers.Add(overlay);
        }

        /// <summary>Removes a layer after asking, with its cache or imported file.</summary>
        /// <param name="item">The layer's row.</param>
        [RelayCommand]
        private async Task RemoveAsync(OverlayItem? item)
        {
            if (item is null)
            {
                return;
            }

            var o = item.Overlay;
            var extra = o.IsMbTiles ? Strings.FileWillBeDeletedSuffix : o.IsWms ? Strings.TilesWillBeDeletedSuffix : string.Empty;
            if (!await dialogs.DisplayAlertAsync(Strings.Removing, string.Format(CultureInfo.CurrentCulture, Strings.RemoveLayerQuestion, item.Title, extra), Strings.Remove, Strings.Cancel))
            {
                return;
            }

            downloads.Cancel(o.Id);
            layers.Remove(o.Id); // the map drops the layer first
            if (o.IsMbTiles)
            {
                tiles.Delete(o.MbTilesPath!);
            }
            else if (o.IsWms)
            {
                tiles.Delete(tiles.CachePath(TileSources.CacheKey(o)));
            }

            RefreshCacheInfo();
        }

        /// <summary>Moves a layer one place up.</summary>
        /// <param name="item">The layer's row.</param>
        [RelayCommand]
        private void MoveUp(OverlayItem? item)
        {
            if (item is not null)
            {
                layers.Move(item.Overlay.Id, +1);
            }
        }

        /// <summary>Moves a layer one place down.</summary>
        /// <param name="item">The layer's row.</param>
        [RelayCommand]
        private void MoveDown(OverlayItem? item)
        {
            if (item is not null)
            {
                layers.Move(item.Overlay.Id, -1);
            }
        }

        /// <summary>Asks a layer's opacity.</summary>
        /// <param name="item">The layer's row.</param>
        private async Task OpacityAsync(OverlayItem? item)
        {
            if (item is null)
            {
                return;
            }

            string[] options = ["100 %", "75 %", "50 %", "25 %"];
            var choice = await dialogs.DisplayActionSheetAsync(string.Format(CultureInfo.CurrentCulture, Strings.OpacityTitle, item.Title), Strings.Cancel, null, options);
            var i = Array.IndexOf(options, choice);
            if (i >= 0)
            {
                layers.SetOpacity(item.Overlay.Id, 1 - (i * 0.25));
            }
        }
    }
}
