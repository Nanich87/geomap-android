namespace GeoMap.Core.Geoid
{
    using System;

    /// <summary>
    /// A geoid or quasigeoid model as a regular grid of heights above the ellipsoid (N or ζ) in geographic coordinates.
    /// The normal height is the ellipsoidal height minus the interpolated value. Immutable, so safe to share between threads.
    /// </summary>
    public sealed class GeoidGrid
    {
        private readonly float[] values;

        /// <summary>Creates the grid from its nodes.</summary>
        /// <param name="name">The model's name, for the user.</param>
        /// <param name="south">Latitude of the southern row of nodes, degrees.</param>
        /// <param name="west">Longitude of the western column of nodes, degrees.</param>
        /// <param name="deltaLatitude">Spacing between rows, degrees.</param>
        /// <param name="deltaLongitude">Spacing between columns, degrees.</param>
        /// <param name="rows">Number of rows.</param>
        /// <param name="columns">Number of columns.</param>
        /// <param name="values">The heights row by row from south to north, each row from west to east; NaN where there is no value.</param>
        public GeoidGrid(string name, double south, double west, double deltaLatitude, double deltaLongitude, int rows, int columns, float[] values)
        {
            if (rows < 2 || columns < 2 || deltaLatitude <= 0 || deltaLongitude <= 0 || values.Length != (long)rows * columns)
            {
                throw new ArgumentException("The grid needs at least 2×2 nodes, positive spacing and one value per node.", nameof(values));
            }

            Name = name;
            South = south;
            West = west;
            DeltaLatitude = deltaLatitude;
            DeltaLongitude = deltaLongitude;
            Rows = rows;
            Columns = columns;
            this.values = values;
        }

        /// <summary>The model's name, for the user.</summary>
        public string Name { get; }

        /// <summary>Latitude of the southern row of nodes, degrees.</summary>
        public double South { get; }

        /// <summary>Longitude of the western column of nodes, degrees.</summary>
        public double West { get; }

        /// <summary>Latitude of the northern row of nodes, degrees.</summary>
        public double North => South + ((Rows - 1) * DeltaLatitude);

        /// <summary>Longitude of the eastern column of nodes, degrees.</summary>
        public double East => West + ((Columns - 1) * DeltaLongitude);

        /// <summary>Spacing between rows, degrees.</summary>
        public double DeltaLatitude { get; }

        /// <summary>Spacing between columns, degrees.</summary>
        public double DeltaLongitude { get; }

        /// <summary>Number of rows.</summary>
        public int Rows { get; }

        /// <summary>Number of columns.</summary>
        public int Columns { get; }

        /// <summary>The value at a node.</summary>
        /// <param name="row">The row, 0 in the south.</param>
        /// <param name="column">The column, 0 in the west.</param>
        /// <returns>The height above the ellipsoid, or NaN where the model has no value.</returns>
        public float this[int row, int column] => values[(row * Columns) + column];

        /// <summary>The height of the geoid above the ellipsoid at a place, interpolated bilinearly from the four nodes around it.</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <returns>The height in metres; null outside the grid or next to a node without a value.</returns>
        public double? Undulation(double latitude, double longitude)
        {
            const double Tolerance = 1e-9;
            var fi = (latitude - South) / DeltaLatitude;
            var fj = (longitude - West) / DeltaLongitude;
            if (double.IsNaN(fi) || double.IsNaN(fj) || fi < -Tolerance || fj < -Tolerance || fi > Rows - 1 + Tolerance || fj > Columns - 1 + Tolerance)
            {
                return null;
            }

            var i = Math.Clamp((int)Math.Floor(fi), 0, Rows - 2);
            var j = Math.Clamp((int)Math.Floor(fj), 0, Columns - 2);
            var u = Math.Clamp(fi - i, 0, 1);
            var v = Math.Clamp(fj - j, 0, 1);

            // A node with no weight, such as the far corner when the place is on an edge, may be missing.
            double sum = 0;
            foreach (var (di, dj, w) in (ReadOnlySpan<(int, int, double)>)[(0, 0, (1 - u) * (1 - v)), (0, 1, (1 - u) * v), (1, 0, u * (1 - v)), (1, 1, u * v)])
            {
                if (w == 0)
                {
                    continue;
                }

                var n = this[i + di, j + dj];
                if (float.IsNaN(n))
                {
                    return null;
                }

                sum += w * n;
            }

            return sum;
        }

        /// <summary>Whether a place lies inside the grid.</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <returns>True inside the outer nodes.</returns>
        public bool Contains(double latitude, double longitude)
        {
            return latitude >= South && latitude <= North && longitude >= West && longitude <= East;
        }

        /// <summary>The smallest and largest value of the model.</summary>
        /// <returns>The range in metres; null when no node has a value.</returns>
        public (double Min, double Max)? Range()
        {
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            foreach (var v in values)
            {
                if (!float.IsNaN(v))
                {
                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
            }

            return min <= max ? (min, max) : null;
        }
    }
}
