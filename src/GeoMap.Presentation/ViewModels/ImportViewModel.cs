namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Import;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The import page: a CSV or TXT file, its columns and system, a preview, and adding the points to the project.</summary>
    public sealed partial class ImportViewModel : ObservableObject
    {
        private const int PreviewCount = 5;
        private const int MaxFileSize = 20 * 1024 * 1024;
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly ProjectService projects;
        private readonly CalibrationService calibration;
        private readonly IFilePickerService filePicker;
        private readonly IDialogService dialogs;
        private readonly INavigationService navigation;
        private string fileName = string.Empty;
        private PointTable? table;
        private List<SurveyPoint> ready = [];
        private bool isLoading;

        /// <summary>Creates the view model.</summary>
        /// <param name="projects">The projects, whose open project gets the points.</param>
        /// <param name="calibration">The calibration, for files in the local system.</param>
        /// <param name="filePicker">Lets the user choose the file.</param>
        /// <param name="dialogs">Shows messages.</param>
        /// <param name="navigation">Goes back after the import.</param>
        public ImportViewModel(ProjectService projects, CalibrationService calibration, IFilePickerService filePicker, IDialogService dialogs, INavigationService navigation)
        {
            this.projects = projects;
            this.calibration = calibration;
            this.filePicker = filePicker;
            this.dialogs = dialogs;
            this.navigation = navigation;

            // With a calibration the design is most often in the local system.
            HasLocal = calibration.IsApplied;
            var name = calibration.SystemName;
            Systems = HasLocal
                ? [Strings.Ccs2005, name.Length > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.LocalWithName, name) : Strings.Local]
                : [Strings.Ccs2005];
            SystemIndex = HasLocal ? 1 : 0;
        }

        /// <summary>The file's name and number of rows.</summary>
        [ObservableProperty]
        public partial string FileText { get; set; } = Strings.ImportHint;

        /// <summary>Whether a file with rows is open.</summary>
        [ObservableProperty]
        public partial bool HasFile { get; set; }

        /// <summary>The choices for each column: none, then the file's columns.</summary>
        [ObservableProperty]
        public partial IReadOnlyList<string> ColumnNames { get; set; } = [];

        /// <summary>The choice for the name; 0 is none, here and below.</summary>
        [ObservableProperty]
        public partial int NameIndex { get; set; }

        /// <summary>The choice for X (north).</summary>
        [ObservableProperty]
        public partial int XIndex { get; set; }

        /// <summary>The choice for Y (east).</summary>
        [ObservableProperty]
        public partial int YIndex { get; set; }

        /// <summary>The choice for the height.</summary>
        [ObservableProperty]
        public partial int HIndex { get; set; }

        /// <summary>The choice for the code.</summary>
        [ObservableProperty]
        public partial int CodeIndex { get; set; }

        /// <summary>The file's system: 0 for CCS2005, 1 for the local one.</summary>
        [ObservableProperty]
        public partial int SystemIndex { get; set; }

        /// <summary>Whether points with a taken name get a new one; otherwise they are left out.</summary>
        [ObservableProperty]
        public partial bool RenameDuplicates { get; set; }

        /// <summary>Whether any names are taken.</summary>
        [ObservableProperty]
        public partial bool HasDuplicates { get; set; }

        /// <summary>The first points as they will be read.</summary>
        [ObservableProperty]
        public partial string PreviewText { get; set; } = string.Empty;

        /// <summary>What will be left out or changed, and why.</summary>
        [ObservableProperty]
        public partial string WarningText { get; set; } = string.Empty;

        /// <summary>The import button's text, with the number of points.</summary>
        [ObservableProperty]
        public partial string ImportText { get; set; } = Strings.Import;

        /// <summary>Whether there is something to import.</summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
        public partial bool CanImport { get; set; }

        /// <summary>Whether the project has a calibration in use, so the file may be in the local system.</summary>
        public bool HasLocal { get; }

        /// <summary>The systems the file can be in.</summary>
        public IReadOnlyList<string> Systems { get; }

        /// <summary>Line numbers for a message; only the first few when there are many.</summary>
        /// <param name="lines">The numbers.</param>
        /// <returns>The text, e.g. "2, 7, 15…".</returns>
        private static string Lines(IReadOnlyCollection<int> lines)
        {
            return string.Join(", ", lines.Take(8)) + (lines.Count > 8 ? "…" : string.Empty);
        }

        /// <summary>Whether a CCS2005 position is in or near Bulgaria.</summary>
        /// <param name="x">X (north).</param>
        /// <param name="y">Y (east).</param>
        /// <returns>False for coordinates in another system, or X and Y exchanged.</returns>
        private static bool IsInArea(double x, double y)
        {
            return x is > 4_500_000 and < 4_950_000 && y is > 150_000 and < 850_000;
        }

        /// <summary>A column as a choice: its number with the title or the first value.</summary>
        /// <param name="t">The file.</param>
        /// <param name="column">The column, from 0.</param>
        /// <returns>The text.</returns>
        private static string ColumnName(PointTable t, int column)
        {
            var sample = (t.Titles is PointRow titles ? titles.Fields.ElementAtOrDefault(column) : null)
                ?? t.Rows.Select(r => r.Fields.ElementAtOrDefault(column)).FirstOrDefault(f => !string.IsNullOrEmpty(f));
            return $"{column + 1}: {sample}";
        }

        /// <summary>Reads a file that is not too large to be a list of points.</summary>
        /// <param name="file">The file.</param>
        /// <returns>The bytes.</returns>
        private static async Task<byte[]> ReadAsync(PickedFile file)
        {
            await using var stream = await file.OpenReadAsync();
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = await stream.ReadAsync(buffer)) > 0)
            {
                memory.Write(buffer, 0, n);
                if (memory.Length > MaxFileSize)
                {
                    throw new IOException(Strings.ImportTooLarge);
                }
            }

            return memory.ToArray();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnNameIndexChanged(int value)
        {
            Update();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnXIndexChanged(int value)
        {
            Update();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnYIndexChanged(int value)
        {
            Update();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnHIndexChanged(int value)
        {
            Update();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnCodeIndexChanged(int value)
        {
            Update();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnSystemIndexChanged(int value)
        {
            Update();
        }

        /// <summary>Reads the points again with the new choice.</summary>
        /// <param name="value">The choice.</param>
        partial void OnRenameDuplicatesChanged(bool value)
        {
            Update();
        }

        /// <summary>Lets the user choose a file and reads it.</summary>
        /// <returns>A task that completes when the file is read or refused.</returns>
        [RelayCommand]
        private async Task ChooseAsync()
        {
            try
            {
                if (await filePicker.PickFileAsync(Strings.ChoosePointFile) is not PickedFile file)
                {
                    return;
                }

                var data = await ReadAsync(file);
                var read = await Task.Run(() => PointTextReader.Read(data));
                if (read.Rows.Count == 0)
                {
                    await dialogs.DisplayAlertAsync(Strings.CannotOpenFile, Strings.ImportNoRows, "OK");
                    return;
                }

                Show(file.FileName, read);
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.CannotOpenFile, ex.Message, "OK");
            }
        }

        /// <summary>Shows a file with the columns it seems to have.</summary>
        /// <param name="name">The file's name.</param>
        /// <param name="read">Its rows.</param>
        private void Show(string name, PointTable read)
        {
            isLoading = true;
            fileName = name;
            table = read;
            var c = read.GuessColumns();

            // GIS programs write the east first: tell by the size of the numbers.
            var points = read.Read(c).Points;
            if (points.Count(p => IsInArea(p.Y, p.X)) * 2 > points.Count)
            {
                c = c with { X = c.Y, Y = c.X };
            }

            ColumnNames = [Strings.NoColumn, .. Enumerable.Range(0, read.ColumnCount).Select(i => ColumnName(read, i))];
            NameIndex = (c.Name + 1) ?? 0;
            XIndex = (c.X + 1) ?? 0;
            YIndex = (c.Y + 1) ?? 0;
            HIndex = (c.H + 1) ?? 0;
            CodeIndex = (c.Code + 1) ?? 0;
            FileText = string.Format(CultureInfo.CurrentCulture, Strings.ImportFile, name, read.Rows.Count);
            HasFile = true;
            isLoading = false;
            Update();
        }

        /// <summary>Reads the points again with the choices made, and shows what will be imported.</summary>
        private void Update()
        {
            if (isLoading || table is null)
            {
                return;
            }

            var (points, bad) = table.Read(new PointColumns(Column(NameIndex), Column(XIndex), Column(YIndex), Column(HIndex), Column(CodeIndex)));
            PreviewText = string.Join(Environment.NewLine, points.Take(PreviewCount).Select(Preview));

            var taken = projects.Points.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            var outside = new List<int>();
            var duplicates = new List<string>();
            var next = projects.NextPointName();
            ready = [];
            foreach (var p in points)
            {
                if (Convert(p) is not SurveyPoint s)
                {
                    outside.Add(p.Line);
                    continue;
                }

                var name = p.Name;
                if (name is null)
                {
                    while (taken.Contains(next))
                    {
                        next = PointNaming.Next(next);
                    }

                    name = next;
                }
                else if (taken.Contains(name))
                {
                    duplicates.Add(name);
                    if (!RenameDuplicates)
                    {
                        continue;
                    }

                    var i = 2;
                    while (taken.Contains($"{name}_{i}"))
                    {
                        i++;
                    }

                    name = $"{name}_{i}";
                }

                taken.Add(name);
                ready.Add(s with { Name = name });
            }

            var warnings = new List<string>();
            if (Column(XIndex) is null || Column(YIndex) is null)
            {
                warnings.Add(Strings.ImportNeedsXY);
            }
            else if (bad.Count > 0)
            {
                warnings.Add(string.Format(CultureInfo.CurrentCulture, Strings.ImportBadLines, bad.Count, Lines(bad)));
            }

            if (outside.Count > 0)
            {
                warnings.Add(string.Format(CultureInfo.CurrentCulture, Strings.ImportOutside, outside.Count, Lines(outside)));
            }

            if (duplicates.Count > 0)
            {
                var names = string.Join(", ", duplicates.Take(8)) + (duplicates.Count > 8 ? "…" : string.Empty);
                warnings.Add(string.Format(CultureInfo.CurrentCulture, RenameDuplicates ? Strings.ImportRenamed : Strings.ImportSkipped, duplicates.Count, names));
            }

            HasDuplicates = duplicates.Count > 0;
            WarningText = string.Join(Environment.NewLine, warnings);
            CanImport = ready.Count > 0;
            ImportText = CanImport ? $"{Strings.Import}: {ProjectsViewModel.Points(ready.Count)}" : Strings.Import;
        }

        /// <summary>The file's column for a choice.</summary>
        /// <param name="index">The choice.</param>
        /// <returns>The column from 0, or null for none.</returns>
        private int? Column(int index)
        {
            return index > 0 ? index - 1 : null;
        }

        /// <summary>A point as a line of the preview.</summary>
        /// <param name="p">The point.</param>
        /// <returns>The text.</returns>
        private string Preview(ImportedPoint p)
        {
            var h = p.H is double v ? $" {v.ToString("0.000", Num)}" : string.Empty;
            return $"{p.Name ?? "—"} {p.X.ToString("0.000", Num)} {p.Y.ToString("0.000", Num)}{h} {p.Code}".TrimEnd();
        }

        /// <summary>A point of the file as a project point, in CCS2005.</summary>
        /// <param name="p">The point.</param>
        /// <returns>The point without its final name; null when it is not in or near Bulgaria.</returns>
        private SurveyPoint? Convert(ImportedPoint p)
        {
            var (x, y, h) = (p.X, p.Y, p.H);
            double? ellipsoidal = null;
            if (SystemIndex == 1 && calibration.Result is Core.Calibration.CalibrationResult r)
            {
                (x, y) = r.InverseHorizontal(x, y);

                // The project keeps the ellipsoidal height, which the calibration turns back into the file's own.
                if (r.HasVertical && h is double local)
                {
                    ellipsoidal = r.InverseHeight(x, y, local);
                    h = null;
                }
            }

            if (!IsInArea(x, y))
            {
                return null;
            }

            var (latitude, longitude) = Ccs2005.ToGeographic(x, y);
            var now = DateTimeOffset.UtcNow;
            return new SurveyPoint
            {
                Name = p.Name ?? string.Empty,
                Code = p.Code,
                X = x,
                Y = y,
                H = h,
                Latitude = latitude,
                Longitude = longitude,
                EllipsoidalHeight = ellipsoidal,

                // Not measured: no epochs and no receiver, only where it came from.
                Quality = FixQuality.Manual,
                Description = fileName,
                StartedAt = now,
                EndedAt = now,
            };
        }

        /// <summary>Adds the points to the project and goes back.</summary>
        /// <returns>A task that completes when done.</returns>
        [RelayCommand(CanExecute = nameof(CanImport))]
        private async Task ImportAsync()
        {
            try
            {
                var count = ready.Count;
                projects.AddPoints(ready);
                CanImport = false;
                await dialogs.DisplayAlertAsync(Strings.Import, string.Format(CultureInfo.CurrentCulture, Strings.ImportDone, ProjectsViewModel.Points(count)), "OK");
                await navigation.GoToAsync("..");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, ex.Message, "OK");
            }
        }
    }
}
