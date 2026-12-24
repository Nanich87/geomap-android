namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Globalization;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Geoid;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The geoid model section of the calibration page: load a grid, switch it on or off, see what it gives here.</summary>
    public sealed partial class GeoidViewModel : ObservableObject
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        private readonly GeoidService geoid;
        private readonly GnssService gnss;
        private readonly IFilePickerService filePicker;
        private readonly IDialogService dialogs;
        private bool loading;

        /// <summary>Creates the view model and follows the model and the receiver's position.</summary>
        /// <param name="geoid">The app's geoid model.</param>
        /// <param name="gnss">The receiver, for the model's value at the current position.</param>
        /// <param name="filePicker">Lets the user choose the grid file.</param>
        /// <param name="dialogs">Shows errors and questions.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public GeoidViewModel(GeoidService geoid, GnssService gnss, IFilePickerService filePicker, IDialogService dialogs, IUiThread uiThread)
        {
            this.geoid = geoid;
            this.gnss = gnss;
            this.filePicker = filePicker;
            this.dialogs = dialogs;
            this.geoid.Changed += (_, _) => Refresh();
            this.gnss.SnapshotUpdated += (_, s) => uiThread.Post(() => UpdateHere(s));
            Refresh();
        }

        /// <summary>Whether a model is loaded.</summary>
        [ObservableProperty]
        public partial bool HasModel { get; set; }

        /// <summary>Whether the model gives the heights.</summary>
        [ObservableProperty]
        public partial bool IsEnabled { get; set; }

        /// <summary>The model's name, area, spacing and range, or that there is none.</summary>
        [ObservableProperty]
        public partial string Info { get; set; } = string.Empty;

        /// <summary>The model's value and the height at the receiver's position; empty without a position.</summary>
        [ObservableProperty]
        public partial string HereText { get; set; } = string.Empty;

        /// <summary>Whether a file is being read.</summary>
        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        /// <summary>The text about a model: its name, area, spacing and the range of its values.</summary>
        /// <param name="g">The model.</param>
        /// <returns>The text, over several lines.</returns>
        private static string Describe(GeoidGrid g)
        {
            var area = string.Format(
                CultureInfo.CurrentCulture,
                Strings.GeoidArea,
                g.South.ToString("0.###", Num),
                g.North.ToString("0.###", Num),
                g.West.ToString("0.###", Num),
                g.East.ToString("0.###", Num));
            var spacing = string.Format(
                CultureInfo.CurrentCulture,
                Strings.GeoidSpacing,
                (g.DeltaLatitude * 60).ToString("0.###", Num),
                (g.DeltaLongitude * 60).ToString("0.###", Num),
                g.Rows,
                g.Columns);
            var range = g.Range() is var (min, max)
                ? string.Format(CultureInfo.CurrentCulture, Strings.GeoidRange, min.ToString("0.000", Num), max.ToString("0.000", Num))
                : string.Empty;
            return string.Join(Environment.NewLine, g.Name, area, spacing, range).TrimEnd();
        }

        /// <summary>Lets the user choose a grid file and uses it.</summary>
        /// <returns>A task that completes when the file is loaded or refused.</returns>
        [RelayCommand]
        private async Task LoadAsync()
        {
            PickedFile? file;
            try
            {
                file = await filePicker.PickFileAsync(Strings.ChooseGeoidFile);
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

            IsBusy = true;
            try
            {
                await geoid.ImportAsync(file);
            }
            catch (Exception ex) when (ex is GeoidGridException or System.IO.IOException or UnauthorizedAccessException)
            {
                await dialogs.DisplayAlertAsync(Strings.CannotOpenFile, ex.Message, "OK");
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Removes the model after asking.</summary>
        /// <returns>A task that completes when done.</returns>
        [RelayCommand]
        private async Task RemoveAsync()
        {
            if (await dialogs.DisplayAlertAsync(Strings.RemoveGeoidTitle, Strings.RemoveGeoidQuestion, Strings.Remove, Strings.Cancel))
            {
                geoid.Remove();
            }
        }

        /// <summary>Switches the model on or off when the user flips the switch.</summary>
        /// <param name="value">The new value.</param>
        partial void OnIsEnabledChanged(bool value)
        {
            if (!loading && value != geoid.IsEnabled)
            {
                geoid.SetEnabled(value);
            }
        }

        /// <summary>Shows the model's state.</summary>
        private void Refresh()
        {
            loading = true;
            try
            {
                HasModel = geoid.Grid is not null;
                IsEnabled = geoid.IsEnabled && HasModel;
                Info = geoid.Grid is GeoidGrid g ? Describe(g) : Strings.NoGeoidModel;
            }
            finally
            {
                loading = false;
            }

            UpdateHere(gnss.Snapshot);
        }

        /// <summary>Shows the model's value and the normal height at the receiver's position.</summary>
        /// <param name="s">The latest epoch, heights already from the model when it is on.</param>
        private void UpdateHere(GnssSnapshot s)
        {
            if (geoid.Grid is not GeoidGrid g || !s.HasPosition)
            {
                HereText = string.Empty;
                return;
            }

            if (g.Undulation(s.Latitude!.Value, s.Longitude!.Value) is not double n)
            {
                HereText = Strings.GeoidOutside;
                return;
            }

            var text = string.Format(CultureInfo.CurrentCulture, Strings.GeoidHere, n.ToString("0.000", Num));
            if (s.EllipsoidalHeight is double h)
            {
                text += Environment.NewLine + string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.GeoidHeightsHere,
                    h.ToString("0.000", Num),
                    (h - n).ToString("0.000", Num));
            }

            HereText = text;
        }
    }
}
