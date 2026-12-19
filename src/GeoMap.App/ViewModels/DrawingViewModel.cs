using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Survey;

namespace GeoMap.App.ViewModels;

/// <summary>The drawing toolbar over the map: new line or polygon, vertices, live length and area, finish.</summary>
public sealed partial class DrawingViewModel : ObservableObject
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;
    private const string LastCodeKey = "draw.lastCode";

    private readonly DrawingService _drawing;
    private readonly ProjectService _projects;
    private readonly CalibrationService _calibration;

    public DrawingViewModel(DrawingService drawing, ProjectService projects, CalibrationService calibration)
    {
        _drawing = drawing;
        _projects = projects;
        _calibration = calibration;
        _drawing.Changed += (_, _) => Update();
        _projects.CurrentChanged += (_, _) => Update();
        Update();
    }

    [ObservableProperty] private bool isActive;
    [ObservableProperty] private string titleText = "";
    [ObservableProperty] private string measureText = "";
    [ObservableProperty] private string hintText = "";
    [ObservableProperty] private string warningText = "";
    [ObservableProperty] private bool canFinish;
    [ObservableProperty] private bool canUndo;
    [ObservableProperty] private bool hasProject;

    [RelayCommand]
    private async Task StartAsync()
    {
        if (_projects.Current is null)
        {
            await Shell.Current.DisplayAlertAsync("Няма проект", "Отворете или създайте проект от „Проекти“.", "OK");
            return;
        }
        const string line = "Линия", polygon = "Полигон";
        var choice = await Shell.Current.DisplayActionSheetAsync("Нов обект", "Отказ", null, line, polygon);
        if (choice == line)
            _drawing.Start(FeatureKind.Line);
        else if (choice == polygon)
            _drawing.Start(FeatureKind.Polygon);
    }

    [RelayCommand]
    private void Undo() => _drawing.Undo();

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (_drawing.VertexIds.Count > 0 &&
            !await Shell.Current.DisplayAlertAsync("Отказ от обекта", "Върховете остават като точки в проекта. Да се откажа ли от този обект?", "Откажи обекта", "Продължи"))
            return;
        _drawing.Cancel();
    }

    [RelayCommand]
    private async Task FinishAsync()
    {
        if (!_drawing.CanFinish || _drawing.Kind is not { } kind)
            return;

        var (_, _, crossing) = _drawing.Measure();
        if (crossing && !await Shell.Current.DisplayAlertAsync("Пресичащ се полигон",
                "Страните на полигона се пресичат и площта няма да е вярна. Проверете реда на върховете.", "Запази все пак", "Назад"))
            return;

        var title = kind == FeatureKind.Polygon ? "Запази полигона" : "Запази линията";
        var name = await Shell.Current.DisplayPromptAsync(title, "Име:", "Напред", "Отказ",
            initialValue: _projects.NextFeatureName(kind), maxLength: 80);
        if (string.IsNullOrWhiteSpace(name))
            return;
        var code = await Shell.Current.DisplayPromptAsync(title, "Код (по избор), напр. ОГР, СГР, ПЪТ:", "Запази", "Отказ",
            initialValue: Preferences.Default.Get(LastCodeKey, ""), maxLength: 40);
        if (code is null)
            return;

        try
        {
            _drawing.Finish(name.Trim(), code, null);
            Preferences.Default.Set(LastCodeKey, code.Trim());
            try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
            catch (Exception) { }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка при запис", ex.Message, "OK");
        }
    }

    private void Update()
    {
        HasProject = _projects.Current is not null;
        IsActive = _drawing.IsActive;
        if (_drawing.Kind is not { } kind)
            return;

        var n = _drawing.VertexIds.Count;
        var min = SurveyFeature.MinimumVertices(kind);
        TitleText = $"{(kind == FeatureKind.Polygon ? "Полигон" : "Линия")} · {n} {(n == 1 ? "връх" : "върха")}";
        CanFinish = _drawing.CanFinish;
        CanUndo = n > 0;

        var (length, area, crossing) = _drawing.Measure();
        var local = _calibration.IsApplied && _calibration.Result?.HasHorizontal == true ? " (лок.)" : "";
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

    /// <summary>m², plus decares (1 дка = 1000 m², the usual unit for land in Bulgaria) for larger areas.</summary>
    internal static string Area(double a) =>
        a >= 500 ? $"{a.ToString("0.0", Num)} m² ({(a / 1000).ToString("0.000", Num)} дка)" : $"{a.ToString("0.0", Num)} m²";
}
