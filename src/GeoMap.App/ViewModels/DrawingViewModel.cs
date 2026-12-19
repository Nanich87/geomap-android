using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Survey;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace GeoMap.App.ViewModels
{
    /// <summary>The drawing toolbar over the map: new line or polygon, vertices, live length and area, finish.</summary>
    public sealed partial class DrawingViewModel : ObservableObject
    {
        private const string LastCodeKey = "draw.lastCode";
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly DrawingService drawing;
        private readonly ProjectService projects;
        private readonly CalibrationService calibration;

        [ObservableProperty] private bool isActive;
        [ObservableProperty] private string titleText = "";
        [ObservableProperty] private string measureText = "";
        [ObservableProperty] private string hintText = "";
        [ObservableProperty] private string warningText = "";
        [ObservableProperty] private bool canFinish;
        [ObservableProperty] private bool canUndo;
        [ObservableProperty] private bool hasProject;

        /// <summary>Creates the view model and follows the drawing.</summary>
        public DrawingViewModel(DrawingService drawing, ProjectService projects, CalibrationService calibration)
        {
            this.drawing = drawing;
            this.projects = projects;
            this.calibration = calibration;
            this.drawing.Changed += (_, _) => Update();
            this.projects.CurrentChanged += (_, _) => Update();
            Update();
        }

        /// <summary>m², plus decares (1 дка = 1000 m², the usual unit for land in Bulgaria) for larger areas.</summary>
        internal static string Area(double a)
        {
            return a >= 500 ? $"{a.ToString("0.0", Num)} m² ({(a / 1000).ToString("0.000", Num)} дка)" : $"{a.ToString("0.0", Num)} m²";
        }

        /// <summary>Asks line or polygon and starts drawing.</summary>
        [RelayCommand]
        private async Task StartAsync()
        {
            if (projects.Current is null)
            {
                await Shell.Current.DisplayAlertAsync("Няма проект", "Отворете или създайте проект от „Проекти“.", "OK");
                return;
            }

            const string line = "Линия", polygon = "Полигон";
            var choice = await Shell.Current.DisplayActionSheetAsync("Нов обект", "Отказ", null, line, polygon);
            if (choice == line)
            {
                drawing.Start(FeatureKind.Line);
            }
            else if (choice == polygon)
            {
                drawing.Start(FeatureKind.Polygon);
            }
        }

        /// <summary>Removes the last vertex.</summary>
        [RelayCommand]
        private void Undo()
        {
            drawing.Undo();
        }

        /// <summary>Stops drawing without saving, after asking when there are vertices.</summary>
        [RelayCommand]
        private async Task CancelAsync()
        {
            if (drawing.VertexIds.Count > 0 &&
                !await Shell.Current.DisplayAlertAsync("Отказ от обекта", "Върховете остават като точки в проекта. Да се откажа ли от този обект?", "Откажи обекта", "Продължи"))
            {
                return;
            }

            drawing.Cancel();
        }

        /// <summary>Saves the drawing after asking its name and code; warns when the outline crosses itself.</summary>
        [RelayCommand]
        private async Task FinishAsync()
        {
            if (!drawing.CanFinish || drawing.Kind is not { } kind)
            {
                return;
            }

            var (_, _, crossing) = drawing.Measure();
            if (crossing && !await Shell.Current.DisplayAlertAsync("Пресичащ се полигон",
                    "Страните на полигона се пресичат и площта няма да е вярна. Проверете реда на върховете.", "Запази все пак", "Назад"))
            {
                return;
            }

            var title = kind == FeatureKind.Polygon ? "Запази полигона" : "Запази линията";
            var name = await Shell.Current.DisplayPromptAsync(title, "Име:", "Напред", "Отказ",
                initialValue: projects.NextFeatureName(kind), maxLength: 80);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var code = await Shell.Current.DisplayPromptAsync(title, "Код (по избор), напр. ОГР, СГР, ПЪТ:", "Запази", "Отказ",
                initialValue: Preferences.Default.Get(LastCodeKey, ""), maxLength: 40);
            if (code is null)
            {
                return;
            }

            try
            {
                drawing.Finish(name.Trim(), code, null);
                Preferences.Default.Set(LastCodeKey, code.Trim());
                try
                {
                    HapticFeedback.Default.Perform(HapticFeedbackType.LongPress);
                }
                catch (Exception)
                {
                    // Haptics are optional; some phones have no vibrator.
                }
            }
            catch (Exception ex)
            {
                await Shell.Current.DisplayAlertAsync("Грешка при запис", ex.Message, "OK");
            }
        }

        /// <summary>Updates the bar: kind, vertex count, length and area.</summary>
        private void Update()
        {
            HasProject = projects.Current is not null;
            IsActive = drawing.IsActive;
            if (drawing.Kind is not { } kind)
            {
                return;
            }

            var n = drawing.VertexIds.Count;
            var min = SurveyFeature.MinimumVertices(kind);
            TitleText = $"{(kind == FeatureKind.Polygon ? "Полигон" : "Линия")} · {n} {(n == 1 ? "връх" : "върха")}";
            CanFinish = drawing.CanFinish;
            CanUndo = n > 0;

            var (length, area, crossing) = drawing.Measure();
            var local = calibration.IsApplied && calibration.Result?.HasHorizontal == true ? " (лок.)" : "";
            MeasureText = n < 2
                ? ""
                : area is { } a && n >= 3
                    ? $"{Area(a)} · P {length.ToString("0.00", Num)} m{local}"
                    : $"{length.ToString("0.00", Num)} m{local}";
            WarningText = crossing ? "Страните се пресичат" : "";
            HintText = n < min
                ? $"Измерете точка с ＋ или докоснете съществуваща. Нужни са поне {min}."
                : "Продължете с още върхове или запазете.";
        }
    }
}
