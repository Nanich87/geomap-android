namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Mapsui.Layers;
    using Microsoft.Maui.Controls;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map page's base map and layers.</summary>
    public partial class MapPage
    {
        /// <summary>Puts the base map and the visible layers on the map, below the project data.</summary>
        private void RebuildLayers()
        {
            var map = mapControl.Map;
            if (baseLayer is not null)
            {
                map.Layers.Remove(baseLayer);
            }

            foreach (var l in overlayLayers)
            {
                map.Layers.Remove(l);
            }

            overlayLayers.Clear();

            baseLayer = MapLayerFactory.CreateBasemap(layers.Basemap, tiles);
            map.BackColor = layers.Basemap == Basemap.None ? MapsuiColor.White : new MapsuiColor(240, 240, 240);
            var at = 0;
            if (baseLayer is not null)
            {
                map.Layers.Insert(at++, baseLayer);
            }

            var keep = new HashSet<string>();
            for (var i = 0; i < layers.Overlays.Count; i++)
            {
                var o = layers.Overlays[i];
                if (!o.Visible)
                {
                    continue;
                }

                ILayer layer;
                if (o.IsMbTiles)
                {
                    try
                    {
                        layer = MapLayerFactory.CreateMbTiles(o, tiles);
                    }
                    catch (Exception ex)
                    {
                        layers.SetStatus(o.Id, Strings.CannotOpenFilePrefix + ex.Message);
                        continue;
                    }
                }
                else if (o.IsWms)
                {
                    layer = MapLayerFactory.CreateWms(o, tiles);
                }
                else
                {
                    // Keep loaded WFS features when only the list around them changed.
                    if (!wfs.TryGetValue(o.Id, out var state))
                    {
                        wfs[o.Id] = state = new WfsState(o, new MemoryLayer { Name = o.Title, Style = null, Tag = o.Id });
                    }

                    state.Overlay = o;
                    state.Layer.Opacity = o.Opacity;
                    layer = state.Layer;
                    keep.Add(o.Id);
                }

                map.Layers.Insert(at++, layer);
                overlayLayers.Add(layer);
            }

            foreach (var id in wfs.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                wfs[id].Loading?.Cancel();
                wfs.Remove(id);
            }

            ScheduleWfsLoad();
        }

        /// <summary>Opens the layers page.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnLayersClicked(object? sender, EventArgs e)
        {
            Shell.Current.GoToAsync("layers");
        }
    }
}
