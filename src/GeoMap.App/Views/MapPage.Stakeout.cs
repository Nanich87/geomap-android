namespace GeoMap.App.Views
{
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Stakeout;
    using GeoMap.Presentation.Services;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>
    /// The map page's stakeout: the line being staked out, the target as a ring with its name, and a dashed guide
    /// from the position to the target (or to the nearest point on the line).
    /// </summary>
    public partial class MapPage
    {
        private static readonly MapsuiColor StakeoutColour = new(216, 27, 96);

        /// <summary>A grid (CCS2005) point in Web Mercator.</summary>
        /// <param name="x">The CCS2005 X.</param>
        /// <param name="y">The CCS2005 Y.</param>
        /// <returns>The coordinate in Web Mercator metres.</returns>
        private static Coordinate MercatorFromGrid(double x, double y)
        {
            var (lat, lon) = Ccs2005.ToGeographic(x, y);
            var (mx, my) = SphericalMercator.FromLonLat(lon, lat);
            return new Coordinate(mx, my);
        }

        /// <summary>Draws the stakeout line, target and guide; nothing without a target.</summary>
        private void UpdateStakeout()
        {
            var features = new List<IFeature>();
            var line = stakeout.Line;
            var target = stakeout.Target;
            if (line is not null)
            {
                AddStakeoutLine(features, line);
            }

            if (stakeout.State is StakeoutState state && GuideEnd(line, target, state) is Coordinate end)
            {
                var here = MercatorFromGrid(state.CurrentGridX, state.CurrentGridY);
                var guide = new VectorStyle { Line = new Mapsui.Styles.Pen(StakeoutColour, 2) { PenStyle = PenStyle.Dash } };
                features.Add(Styled(new GeometryFeature(new LineString([here, end])), guide));
            }

            if (target is not null)
            {
                AddStakeoutTarget(features, target);
            }

            stakeoutLayer.Features = features;
            stakeoutLayer.DataHasChanged();
        }

        /// <summary>The line in the stakeout colour on a white halo, so it stands out from the project's lines.</summary>
        /// <param name="features">Where to add it.</param>
        /// <param name="line">The line.</param>
        private void AddStakeoutLine(List<IFeature> features, StakeLine line)
        {
            var coords = line.Vertices.Select(v => MercatorFromGrid(v.GridX, v.GridY)).ToList();
            if (coords.Count < 2)
            {
                return;
            }

            if (line.Closed && coords.Count > 2)
            {
                coords.Add(coords[0]);
            }

            var feature = new GeometryFeature(new LineString([.. coords]));
            feature.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(MapsuiColor.White, 8) });
            feature.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(StakeoutColour, 4) });
            features.Add(feature);

            var start = Styled(new PointFeature(coords[0].X, coords[0].Y), new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.4,
                Fill = new Mapsui.Styles.Brush(StakeoutColour),
                Outline = new Mapsui.Styles.Pen(MapsuiColor.White, 2),
            });
            features.Add(start);
        }

        /// <summary>The target as a ring with a dot and its name.</summary>
        /// <param name="features">Where to add it.</param>
        /// <param name="target">The target.</param>
        private void AddStakeoutTarget(List<IFeature> features, StakeTarget target)
        {
            var c = MercatorFromGrid(target.GridX, target.GridY);
            var ring = new PointFeature(c.X, c.Y);
            ring["name"] = target.Name;
            ring.Styles.Add(new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.9,
                Fill = new Mapsui.Styles.Brush(new MapsuiColor(StakeoutColour.R, StakeoutColour.G, StakeoutColour.B, 40)),
                Outline = new Mapsui.Styles.Pen(StakeoutColour, 3),
            });
            ring.Styles.Add(new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.2,
                Fill = new Mapsui.Styles.Brush(StakeoutColour),
                Outline = null,
            });
            ring.Styles.Add(new LabelStyle
            {
                LabelColumn = "name",
                Font = new Mapsui.Styles.Font { Size = 12 },
                ForeColor = MapsuiColor.White,
                BackColor = new Mapsui.Styles.Brush(new MapsuiColor(StakeoutColour.R, StakeoutColour.G, StakeoutColour.B, 220)),
                Halo = null,
                Offset = new Offset(0, -30),
            });
            features.Add(ring);
        }

        /// <summary>Where the guide from the position ends: the target, or else the nearest point on the line.</summary>
        /// <param name="line">The line, if any.</param>
        /// <param name="target">The point target, if any.</param>
        /// <param name="state">The current state, with the position in CCS2005.</param>
        /// <returns>The end in Web Mercator, or null.</returns>
        private Coordinate? GuideEnd(StakeLine? line, StakeTarget? target, StakeoutState state)
        {
            if (target is not null)
            {
                return MercatorFromGrid(target.GridX, target.GridY);
            }

            if (line is null)
            {
                return null;
            }

            // The nearest point in CCS2005: a calibration only moves, turns and scales, so it is the same point.
            var vertices = line.Vertices.Select(v => (v.GridX, v.GridY, (double?)null)).ToList();
            return LineStakeoutMath.Solve(state.CurrentGridX, state.CurrentGridY, vertices, line.Closed) is LineStakeoutSolution s
                ? MercatorFromGrid(s.NearestX, s.NearestY)
                : null;
        }
    }
}
