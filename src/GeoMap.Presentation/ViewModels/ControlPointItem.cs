namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Globalization;
    using CommunityToolkit.Mvvm.ComponentModel;
    using GeoMap.Core.Calibration;
    using GeoMap.Presentation.Resources;
    using Microsoft.Maui.Graphics;

    /// <summary>One control point row with its residuals.</summary>
    public sealed partial class ControlPointItem : ObservableObject
    {
        private readonly Action<ControlPointItem> changed;
        private readonly bool loading = true;

        /// <summary>Creates a row for a control point with its residual from the current calibration.</summary>
        /// <param name="point">The control point.</param>
        /// <param name="residual">Its residual, when a calibration was computed.</param>
        /// <param name="options">The calibration options.</param>
        /// <param name="changed">Called when the user flips a switch.</param>
        public ControlPointItem(ControlPoint point, ControlResidual? residual, CalibrationOptions options, Action<ControlPointItem> changed)
        {
            Point = point;
            this.changed = changed;
            UseHorizontal = point.UseHorizontal;
            UseVertical = point.UseVertical;

            KnownText = $"X {FormatMetres(point.TargetX)}  Y {FormatMetres(point.TargetY)}  H {FormatMetres(point.TargetH)}";

            if (residual is null)
            {
                ResidualText = string.Empty;
            }
            else
            {
                ResidualText = $"vX {FormatCentimetres(residual.Dx)}  vY {FormatCentimetres(residual.Dy)}  vH {FormatCentimetres(residual.Dh)} cm";
                var bad = (residual.HorizontalExceeded && point.TargetX is not null) || residual.VerticalExceeded;
                ResidualColor = bad ? Color.FromArgb("#C62828") : Color.FromArgb("#2E7D32");
                if (!residual.HorizontalUsed && !residual.VerticalUsed)
                {
                    ResidualText += Strings.NotUsedSuffix;
                }
            }

            CanUseHorizontal = point.TargetX is not null && point.TargetY is not null;
            CanUseVertical = point.TargetH is not null && point.SourceH is not null;
            loading = false;
        }

        /// <summary>Whether the point takes part in the horizontal fit.</summary>
        [ObservableProperty]
        public partial bool UseHorizontal { get; set; }

        /// <summary>Whether the point takes part in the vertical fit.</summary>
        [ObservableProperty]
        public partial bool UseVertical { get; set; }

        /// <summary>The control point shown.</summary>
        public ControlPoint Point { get; }

        /// <summary>The point's name.</summary>
        public string Name => Point.Name;

        /// <summary>The known local coordinates as text.</summary>
        public string KnownText { get; }

        /// <summary>The residuals as text; empty when the point is not used.</summary>
        public string ResidualText { get; }

        /// <summary>Red when a residual is above the tolerance, otherwise gray.</summary>
        public Color ResidualColor { get; } = Colors.Gray;

        /// <summary>Whether the point has local X/Y, so its horizontal switch can be on.</summary>
        public bool CanUseHorizontal { get; }

        /// <summary>Whether the point has both heights, so its vertical switch can be on.</summary>
        public bool CanUseVertical { get; }

        /// <summary>A coordinate in metres to the millimetre, or a dash when it is not known.</summary>
        /// <param name="value">The coordinate in metres.</param>
        /// <returns>The coordinate as text, e.g. "4712345.678".</returns>
        private static string FormatMetres(double? value)
        {
            return value?.ToString("0.000", CultureInfo.InvariantCulture) ?? "—";
        }

        /// <summary>A residual in centimetres with its sign, or a dash when it is not known.</summary>
        /// <param name="metres">The residual in metres.</param>
        /// <returns>The residual as text, e.g. "+1.2".</returns>
        private static string FormatCentimetres(double? metres)
        {
            return metres is double m ? (m * 100).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) : "—";
        }

        /// <summary>Saves the horizontal switch when the user changes it.</summary>
        /// <param name="value">Whether the point is used.</param>
        partial void OnUseHorizontalChanged(bool value)
        {
            if (!loading)
            {
                changed(this);
            }
        }

        /// <summary>Saves the vertical switch when the user changes it.</summary>
        /// <param name="value">Whether the point is used.</param>
        partial void OnUseVerticalChanged(bool value)
        {
            if (!loading)
            {
                changed(this);
            }
        }
    }
}
