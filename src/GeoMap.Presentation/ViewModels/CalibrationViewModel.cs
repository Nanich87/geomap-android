namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Calibration;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The site calibration page: control points, methods and the result.</summary>
    public sealed partial class CalibrationViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly CalibrationService calibration;
        private readonly ProjectService projects;
        private readonly IDialogService dialogs;
        private readonly IUiThread uiThread;
        private bool loading;

        /// <summary>Creates the view model and follows the calibration and the project's points.</summary>
        /// <param name="calibration">The calibration of the open project.</param>
        /// <param name="projects">The projects, for the points that can become control points.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public CalibrationViewModel(CalibrationService calibration, ProjectService projects, IDialogService dialogs, IUiThread uiThread)
        {
            this.dialogs = dialogs;
            this.uiThread = uiThread;
            this.calibration = calibration;
            this.projects = projects;
            this.calibration.Changed += (_, _) => Refresh();
            this.projects.PointsChanged += (_, _) => Refresh();
            Refresh();
        }

        /// <summary>The local system's name, e.g. "Local 1970".</summary>
        [ObservableProperty]
        public partial string SystemName { get; set; } = string.Empty;

        /// <summary>Whether the calibration is applied to the project's coordinates.</summary>
        [ObservableProperty]
        public partial bool IsEnabled { get; set; }

        /// <summary>The horizontal method, as the picker index of <see cref="HorizontalMethod"/>.</summary>
        [ObservableProperty]
        public partial int HorizontalIndex { get; set; }

        /// <summary>The vertical method, as the picker index of <see cref="VerticalMethod"/>.</summary>
        [ObservableProperty]
        public partial int VerticalIndex { get; set; }

        /// <summary>The result: parameters, scale, rotation and standard deviations.</summary>
        [ObservableProperty]
        public partial string Summary { get; set; } = string.Empty;

        /// <summary>The warnings of the result, one per line.</summary>
        [ObservableProperty]
        public partial string Warnings { get; set; } = string.Empty;

        /// <summary>Whether there are warnings to show.</summary>
        [ObservableProperty]
        public partial bool HasWarnings { get; set; }

        /// <summary>The project point chosen to become a control point; -1 when none.</summary>
        [ObservableProperty]
        public partial int SelectedPointIndex { get; set; } = -1;

        /// <summary>The known local X typed for the new control point.</summary>
        [ObservableProperty]
        public partial string KnownX { get; set; } = string.Empty;

        /// <summary>The known local Y typed for the new control point.</summary>
        [ObservableProperty]
        public partial string KnownY { get; set; } = string.Empty;

        /// <summary>The known local height typed for the new control point (optional).</summary>
        [ObservableProperty]
        public partial string KnownH { get; set; } = string.Empty;

        /// <summary>Why the control point was not added; empty when it was.</summary>
        [ObservableProperty]
        public partial string AddError { get; set; } = string.Empty;

        /// <summary>The horizontal methods for the picker, in the order of <see cref="HorizontalMethod"/>.</summary>
        public string[] HorizontalOptions { get; } = [Strings.Automatic, Strings.MethodNone, Strings.MethodTranslation, Strings.MethodHelmert, Strings.MethodAffine];

        /// <summary>The vertical methods for the picker, in the order of <see cref="VerticalMethod"/>.</summary>
        public string[] VerticalOptions { get; } = [Strings.Automatic, Strings.MethodNone, Strings.MethodShift, Strings.MethodInclinedPlane];

        /// <summary>The control point rows.</summary>
        public ObservableCollection<ControlPointItem> Items { get; } = [];

        /// <summary>The names of project points that can become control points.</summary>
        public ObservableCollection<string> AvailablePoints { get; } = [];

        /// <summary>The result text: parameters, scale, rotation and standard deviations, or what is missing.</summary>
        /// <param name="r">The calibration, or null when there is none.</param>
        /// <returns>The text.</returns>
        private static string BuildSummary(CalibrationResult? r)
        {
            if (r is null)
            {
                return Strings.AddControlPointsHint;
            }

            var sb = new StringBuilder();
            sb.Append(Strings.HorizontalPrefix).Append(r.Horizontal switch
            {
                HorizontalMethod.Translation => Strings.Translation,
                HorizontalMethod.Helmert => Strings.Helmert,
                HorizontalMethod.Affine => Strings.Affine,
                _ => Strings.None,
            }).Append(string.Format(CultureInfo.CurrentCulture, Strings.PointsCountShort, r.HorizontalPoints));
            if (r.HorizontalSigma is double hs)
            {
                sb.Append($", σ {(hs * 100).ToString("0.0", Num)} cm");
            }

            sb.AppendLine();

            if (r.HasHorizontal)
            {
                var rotationSeconds = r.Rotation * 180 / Math.PI * 3600;
                var (tx, ty) = r.Translation;
                if (r.Horizontal != HorizontalMethod.Translation)
                {
                    sb.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.ScaleAndRotation, r.ScalePpm.ToString("+0.0;-0.0;0.0", Num), rotationSeconds.ToString("+0.00;-0.00;0.00", Num)));
                }

                sb.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.TranslationXY, tx.ToString("0.000", Num), ty.ToString("0.000", Num)));
            }

            sb.Append(Strings.VerticalPrefix).Append(r.Vertical switch
            {
                VerticalMethod.Shift => Strings.Shift,
                VerticalMethod.InclinedPlane => Strings.InclinedPlane,
                _ => Strings.None,
            }).Append(string.Format(CultureInfo.CurrentCulture, Strings.PointsCountShort, r.VerticalPoints));
            if (r.VerticalSigma is double vs)
            {
                sb.Append($", σ {(vs * 100).ToString("0.0", Num)} cm");
            }

            if (r.HasVertical)
            {
                sb.AppendLine();
                sb.Append(string.Format(CultureInfo.CurrentCulture, Strings.ShiftMetres, r.HeightShift.ToString("+0.000;-0.000;0.000", Num)));
                if (r.Vertical == VerticalMethod.InclinedPlane)
                {
                    sb.Append(string.Format(CultureInfo.CurrentCulture, Strings.SlopeXY, r.SlopePpm.X.ToString("+0.0;-0.0;0.0", Num), r.SlopePpm.Y.ToString("+0.0;-0.0;0.0", Num)));
                }
            }

            return sb.ToString();
        }

        /// <summary>Reads an optional number (comma or dot); false when the text is not a number.</summary>
        /// <param name="text">The typed text, if any.</param>
        /// <param name="value">The number, or null for an empty field.</param>
        /// <returns>True for a number or an empty field.</returns>
        private static bool TryParseOptional(string? text, out double? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            if (double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, Num, out var v))
            {
                value = v;
                return true;
            }

            return false;
        }

        /// <summary>Switches the calibration on or off when the user flips the switch.</summary>
        /// <param name="value">Whether the calibration is applied.</param>
        partial void OnIsEnabledChanged(bool value)
        {
            if (!loading)
            {
                calibration.SetEnabled(value);
            }
        }

        /// <summary>Saves the chosen horizontal method.</summary>
        /// <param name="value">The picker index of the method.</param>
        partial void OnHorizontalIndexChanged(int value)
        {
            if (!loading && value >= 0)
            {
                calibration.SetOptions((HorizontalMethod)value, calibration.Options.Vertical);
            }
        }

        /// <summary>Saves the chosen vertical method.</summary>
        /// <param name="value">The picker index of the method.</param>
        partial void OnVerticalIndexChanged(int value)
        {
            if (!loading && value >= 0)
            {
                calibration.SetOptions(calibration.Options.Horizontal, (VerticalMethod)value);
            }
        }

        /// <summary>Saves the local system's name.</summary>
        [RelayCommand]
        private void SaveSystemName()
        {
            calibration.SetSystemName(SystemName);
        }

        /// <summary>Adds the chosen project point as a control point with the typed local coordinates.</summary>
        [RelayCommand]
        private void Add()
        {
            AddError = string.Empty;
            if (SelectedPointIndex < 0 || SelectedPointIndex >= AvailablePoints.Count)
            {
                AddError = Strings.ChooseMeasuredPoint;
                return;
            }

            var name = AvailablePoints[SelectedPointIndex];
            var point = projects.Points.FirstOrDefault(p => p.Name == name);
            if (point is null)
            {
                return;
            }

            if (!TryParseOptional(KnownX, out var x) || !TryParseOptional(KnownY, out var y) || !TryParseOptional(KnownH, out var h))
            {
                AddError = Strings.InvalidNumber;
                return;
            }

            if ((x is null) != (y is null))
            {
                AddError = Strings.EnterBothXY;
                return;
            }

            if (x is null && h is null)
            {
                AddError = Strings.EnterKnownCoordinates;
                return;
            }

            calibration.AddFromSurveyPoint(point, x, y, h);
            KnownX = KnownY = KnownH = string.Empty;
            SelectedPointIndex = -1;
        }

        /// <summary>Deletes a control point after asking.</summary>
        /// <param name="item">The row to delete.</param>
        [RelayCommand]
        private async Task DeleteAsync(ControlPointItem? item)
        {
            if (item is null)
            {
                return;
            }

            if (await dialogs.DisplayAlertAsync(Strings.ControlPoint, string.Format(CultureInfo.CurrentCulture, Strings.RemoveFromCalibration, item.Name), Strings.Remove, Strings.Cancel))
            {
                calibration.Delete(item.Point.Id);
            }
        }

        // Deferred: the update rebuilds the list, which must not happen inside the check box's own change event.
        /// <summary>Saves a row's switches.</summary>
        /// <param name="item">The changed row.</param>
        private void OnItemChanged(ControlPointItem item)
        {
            uiThread.Post(() =>
                calibration.Update(item.Point with { UseHorizontal = item.UseHorizontal, UseVertical = item.UseVertical }));
        }

        /// <summary>Fills the page from the calibration service.</summary>
        private void Refresh()
        {
            loading = true;
            try
            {
                SystemName = calibration.SystemName;
                IsEnabled = calibration.IsEnabled;
                HorizontalIndex = (int)calibration.Options.Horizontal;
                VerticalIndex = (int)calibration.Options.Vertical;

                var result = calibration.Result;
                Items.Clear();
                foreach (var cp in calibration.ControlPoints)
                {
                    Items.Add(new ControlPointItem(cp, result?.Residuals.FirstOrDefault(r => r.Id == cp.Id), calibration.Options, OnItemChanged));
                }

                var used = calibration.ControlPoints.Select(c => c.Name).ToHashSet();
                AvailablePoints.Clear();
                foreach (var p in projects.Points.Where(p => !used.Contains(p.Name)))
                {
                    AvailablePoints.Add(p.Name);
                }

                Summary = BuildSummary(result);
                var w = new List<string>();
                if (calibration.Error is string error)
                {
                    w.Add(error);
                }

                if (result is not null)
                {
                    w.AddRange(result.Warnings);
                }

                Warnings = string.Join(Environment.NewLine, w.Select(x => "• " + x));
                HasWarnings = w.Count > 0;
            }
            finally
            {
                loading = false;
            }
        }
    }
}
