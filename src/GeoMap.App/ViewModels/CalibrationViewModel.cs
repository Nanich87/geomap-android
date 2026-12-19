using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Calibration;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace GeoMap.App.ViewModels
{
    /// <summary>One control point row with its residuals.</summary>
    public sealed partial class ControlPointItem : ObservableObject
    {
        private readonly Action<ControlPointItem> changed;
        private readonly bool loading = true;

        [ObservableProperty] private bool useHorizontal;
        [ObservableProperty] private bool useVertical;

        /// <summary>Creates a row for a control point with its residual from the current calibration.</summary>
        public ControlPointItem(ControlPoint point, ControlResidual? residual, CalibrationOptions options, Action<ControlPointItem> changed)
        {
            Point = point;
            this.changed = changed;
            useHorizontal = point.UseHorizontal;
            useVertical = point.UseVertical;

            static string F(double? v)
            {
                return v?.ToString("0.000", CultureInfo.InvariantCulture) ?? "—";
            }

            KnownText = $"X {F(point.TargetX)}  Y {F(point.TargetY)}  H {F(point.TargetH)}";

            if (residual is null)
            {
                ResidualText = "";
            }
            else
            {
                static string Cm(double? v)
                {
                    return v is { } d ? (d * 100).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) : "—";
                }

                ResidualText = $"vX {Cm(residual.Dx)}  vY {Cm(residual.Dy)}  vH {Cm(residual.Dh)} cm";
                var bad = (residual.HorizontalExceeded && point.TargetX is not null) || residual.VerticalExceeded;
                ResidualColor = bad ? Color.FromArgb("#C62828") : Color.FromArgb("#2E7D32");
                if (!residual.HorizontalUsed && !residual.VerticalUsed)
                {
                    ResidualText += " (не участва)";
                }
            }

            CanUseHorizontal = point.TargetX is not null && point.TargetY is not null;
            CanUseVertical = point.TargetH is not null && point.SourceH is not null;
            loading = false;
        }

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

        /// <summary>Saves the horizontal switch when the user changes it.</summary>
        partial void OnUseHorizontalChanged(bool value)
        {
            if (!loading)
                changed(this);
        }

        /// <summary>Saves the vertical switch when the user changes it.</summary>
        partial void OnUseVerticalChanged(bool value)
        {
            if (!loading)
                changed(this);
        }
    }

    /// <summary>The site calibration page: control points, methods and the result.</summary>
    public sealed partial class CalibrationViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly CalibrationService calibration;
        private readonly ProjectService projects;
        private bool loading;

        [ObservableProperty] private string systemName = "";
        [ObservableProperty] private bool isEnabled;
        [ObservableProperty] private int horizontalIndex;
        [ObservableProperty] private int verticalIndex;
        [ObservableProperty] private string summary = "";
        [ObservableProperty] private string warnings = "";
        [ObservableProperty] private bool hasWarnings;

        [ObservableProperty] private int selectedPointIndex = -1;
        [ObservableProperty] private string knownX = "";
        [ObservableProperty] private string knownY = "";
        [ObservableProperty] private string knownH = "";
        [ObservableProperty] private string addError = "";

        /// <summary>Creates the view model and follows the calibration and the project's points.</summary>
        public CalibrationViewModel(CalibrationService calibration, ProjectService projects)
        {
            this.calibration = calibration;
            this.projects = projects;
            this.calibration.Changed += (_, _) => Refresh();
            this.projects.PointsChanged += (_, _) => Refresh();
            Refresh();
        }

        /// <summary>The horizontal methods for the picker, in the order of <see cref="HorizontalMethod"/>.</summary>
        public string[] HorizontalOptions { get; } = ["Автоматично", "Без", "Транслация (2 пар.)", "Хелмерт (4 пар.)", "Афинна (6 пар.)"];

        /// <summary>The vertical methods for the picker, in the order of <see cref="VerticalMethod"/>.</summary>
        public string[] VerticalOptions { get; } = ["Автоматично", "Без", "Поправка (1 пар.)", "Наклонена равнина (3 пар.)"];

        /// <summary>The control point rows.</summary>
        public ObservableCollection<ControlPointItem> Items { get; } = [];

        /// <summary>The names of project points that can become control points.</summary>
        public ObservableCollection<string> AvailablePoints { get; } = [];

        /// <summary>The result text: parameters, scale, rotation and standard deviations, or what is missing.</summary>
        private static string BuildSummary(CalibrationResult? r)
        {
            if (r is null)
            {
                return "Добавете контролни точки: измерена точка от проекта и нейните известни координати.";
            }

            var sb = new StringBuilder();
            sb.Append("Хоризонтално: ").Append(r.Horizontal switch
            {
                HorizontalMethod.Translation => "транслация",
                HorizontalMethod.Helmert => "Хелмерт",
                HorizontalMethod.Affine => "афинна",
                _ => "няма",
            }).Append($", {r.HorizontalPoints} т.");
            if (r.HorizontalSigma is { } hs)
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
                    sb.AppendLine($"  мащаб {r.ScalePpm.ToString("+0.0;-0.0;0.0", Num)} ppm, ротация {rotationSeconds.ToString("+0.00;-0.00;0.00", Num)}″");
                }

                sb.AppendLine($"  транслация X {tx.ToString("0.000", Num)}  Y {ty.ToString("0.000", Num)}");
            }

            sb.Append("Вертикално: ").Append(r.Vertical switch
            {
                VerticalMethod.Shift => "поправка",
                VerticalMethod.InclinedPlane => "наклонена равнина",
                _ => "няма",
            }).Append($", {r.VerticalPoints} т.");
            if (r.VerticalSigma is { } vs)
            {
                sb.Append($", σ {(vs * 100).ToString("0.0", Num)} cm");
            }

            if (r.HasVertical)
            {
                sb.AppendLine();
                sb.Append($"  поправка {r.HeightShift.ToString("+0.000;-0.000", Num)} m");
                if (r.Vertical == VerticalMethod.InclinedPlane)
                {
                    sb.Append($", наклон X {r.SlopePpm.X.ToString("+0.0;-0.0", Num)} Y {r.SlopePpm.Y.ToString("+0.0;-0.0", Num)} ppm");
                }
            }

            return sb.ToString();
        }

        /// <summary>Reads an optional number (comma or dot); false when the text is not a number.</summary>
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
        partial void OnIsEnabledChanged(bool value)
        {
            if (!loading)
                calibration.SetEnabled(value);
        }

        /// <summary>Saves the chosen horizontal method.</summary>
        partial void OnHorizontalIndexChanged(int value)
        {
            if (!loading && value >= 0)
                calibration.SetOptions((HorizontalMethod)value, calibration.Options.Vertical);
        }

        /// <summary>Saves the chosen vertical method.</summary>
        partial void OnVerticalIndexChanged(int value)
        {
            if (!loading && value >= 0)
                calibration.SetOptions(calibration.Options.Horizontal, (VerticalMethod)value);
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
            AddError = "";
            if (SelectedPointIndex < 0 || SelectedPointIndex >= AvailablePoints.Count)
            {
                AddError = "Изберете измерена точка.";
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
                AddError = "Невалидно число.";
                return;
            }

            if ((x is null) != (y is null))
            {
                AddError = "Въведете и X, и Y (или нито едно за само височина).";
                return;
            }

            if (x is null && h is null)
            {
                AddError = "Въведете известни X/Y, H или и двете.";
                return;
            }

            calibration.AddFromSurveyPoint(point, x, y, h);
            KnownX = KnownY = KnownH = "";
            SelectedPointIndex = -1;
        }

        /// <summary>Deletes a control point after asking.</summary>
        [RelayCommand]
        private async Task DeleteAsync(ControlPointItem? item)
        {
            if (item is null)
            {
                return;
            }

            if (await Shell.Current.DisplayAlertAsync("Контролна точка", $"Да се премахне ли {item.Name} от калибрацията?", "Премахни", "Отказ"))
            {
                calibration.Delete(item.Point.Id);
            }
        }

        // Deferred: the update rebuilds the list, which must not happen inside the check box's own change event.
        /// <summary>Saves a row's switches.</summary>
        private void OnItemChanged(ControlPointItem item)
        {
            MainThread.BeginInvokeOnMainThread(() =>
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
                if (calibration.Error is { } error)
                {
                    w.Add(error);
                }

                if (result is not null)
                {
                    w.AddRange(result.Warnings);
                }

                Warnings = string.Join("\n", w.Select(x => "• " + x));
                HasWarnings = w.Count > 0;
            }
            finally
            {
                loading = false;
            }
        }
    }
}
