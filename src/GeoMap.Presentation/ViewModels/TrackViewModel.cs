namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Tracks;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The map's track button and the tracks page: starting and stopping a GPX track, and the saved tracks.</summary>
    public sealed partial class TrackViewModel : ObservableObject
    {
        private readonly TrackService tracks;
        private readonly GnssService gnss;
        private readonly IDialogService dialogs;
        private readonly IShareService sharing;
        private readonly INavigationService navigation;
        private readonly IUiThread uiThread;

        /// <summary>Creates the view model and follows the recording.</summary>
        /// <param name="tracks">The track recording.</param>
        /// <param name="gnss">The receiver, to warn when there is no position.</param>
        /// <param name="dialogs">Shows menus and questions.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        /// <param name="navigation">Opens the tracks page and goes back to the map.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public TrackViewModel(TrackService tracks, GnssService gnss, IDialogService dialogs, IShareService sharing, INavigationService navigation, IUiThread uiThread)
        {
            this.tracks = tracks;
            this.gnss = gnss;
            this.dialogs = dialogs;
            this.sharing = sharing;
            this.navigation = navigation;
            this.uiThread = uiThread;
            tracks.Changed += (_, _) => uiThread.Post(Update);
            Update();
        }

        /// <summary>Raised on the UI thread when the line on the map changes.</summary>
        public event EventHandler? LineChanged;

        /// <summary>Raised on the UI thread with the points to zoom to, when a saved track is shown.</summary>
        public event EventHandler<IReadOnlyList<TrackPoint>>? ZoomRequested;

        /// <summary>Whether a track is being recorded.</summary>
        [ObservableProperty]
        public partial bool IsRecording { get; set; }

        /// <summary>The length and points of the track being recorded, for the badge on the map.</summary>
        [ObservableProperty]
        public partial string StatusText { get; set; } = string.Empty;

        /// <summary>The saved tracks, newest first, for the tracks page.</summary>
        public ObservableCollection<TrackItem> SavedTracks { get; } = [];

        /// <summary>The track being recorded, or the saved track shown, for the line on the map.</summary>
        public IReadOnlyList<TrackPoint> Line { get; private set; } = [];

        /// <summary>The file of the saved track shown, when one is.</summary>
        public string? ShownPath { get; private set; }

        /// <summary>A length for the user: metres below a kilometre, then kilometres.</summary>
        /// <param name="metres">The length.</param>
        /// <returns>The text.</returns>
        public static string FormatLength(double metres)
        {
            return metres < 1000
                ? metres.ToString("0", CultureInfo.CurrentCulture) + " m"
                : (metres / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " km";
        }

        /// <summary>
        /// Lists the saved tracks for the tracks page, then reads the files in the background to show their length and
        /// points.
        /// </summary>
        /// <returns>A task that completes when every row has its length.</returns>
        public async Task RefreshSavedTracksAsync()
        {
            SavedTracks.Clear();
            foreach (var info in tracks.List())
            {
                SavedTracks.Add(new TrackItem(info, SizeText(info), info.FilePath == ShownPath));
            }

            foreach (var item in SavedTracks.ToList())
            {
                string details;
                try
                {
                    var points = await Task.Run(() => tracks.Load(item.Info.FilePath));
                    double length = 0;
                    for (var i = 1; i < points.Count; i++)
                    {
                        length += TrackFilter.Distance(points[i - 1], points[i]);
                    }

                    details = string.Format(CultureInfo.CurrentCulture, Strings.TrackDetails, FormatLength(length), points.Count, SizeText(item.Info));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    details = SizeText(item.Info);
                }

                uiThread.Post(() => item.Details = details);
            }
        }

        /// <summary>A file's size for a row.</summary>
        /// <param name="info">The saved track.</param>
        /// <returns>The size in KB.</returns>
        private static string SizeText(TrackInfo info)
        {
            return (info.Size / 1024.0).ToString("0", CultureInfo.CurrentCulture) + " KB";
        }

        /// <summary>The menu of the track button: stop the recording, or start one and open the saved tracks.</summary>
        /// <returns>A task that completes when the menu is done.</returns>
        [RelayCommand]
        private async Task MenuAsync()
        {
            if (tracks.IsRecording)
            {
                await RecordingMenuAsync();
                return;
            }

            var spacings = new (TrackSpacing Spacing, string Text)[]
            {
                (TrackSpacing.EverySecond, Strings.TrackEverySecond),
                (TrackSpacing.Every5Metres, Strings.TrackEvery5Metres),
                (TrackSpacing.Every10Metres, Strings.TrackEvery10Metres),
            };
            var last = tracks.LastSpacing;
            var options = spacings.Select(s => s.Spacing == last ? s.Text + "  ✓" : s.Text).ToList();
            var saved = string.Format(CultureInfo.CurrentCulture, Strings.SavedTracks, tracks.List().Count);
            options.Add(saved);
            var hide = Strings.HideTrack;
            if (ShownPath is not null)
            {
                options.Add(hide);
            }

            var choice = await dialogs.DisplayActionSheetAsync(Strings.NewTrackTitle, Strings.Cancel, null, [.. options]);
            if (choice == saved)
            {
                await navigation.GoToAsync("tracks");
                return;
            }

            if (choice == hide)
            {
                ShowTrack(null);
                return;
            }

            var index = options.IndexOf(choice ?? string.Empty);
            if (index < 0 || index >= spacings.Length)
            {
                return;
            }

            ShownPath = null;
            tracks.Start(spacings[index].Spacing, DateTimeOffset.UtcNow);
            if (!gnss.Snapshot.HasPosition)
            {
                await dialogs.DisplayAlertAsync(Strings.NoPositionTitle, Strings.TrackWaitsForPosition, "OK");
            }
        }

        /// <summary>While recording: the track's size, and stopping it.</summary>
        /// <returns>A task that completes when the menu is done.</returns>
        private async Task RecordingMenuAsync()
        {
            var stop = Strings.StopAndSaveTrack;
            var title = string.Format(CultureInfo.CurrentCulture, Strings.RecordingTrack, tracks.Points.Count, FormatLength(tracks.Length));
            if (await dialogs.DisplayActionSheetAsync(title, Strings.Cancel, null, stop) != stop)
            {
                return;
            }

            var count = tracks.Points.Count;
            var length = tracks.Length;
            var path = tracks.Stop();
            ShowTrack(path);
            await dialogs.DisplayAlertAsync(Strings.GpxTrack, string.Format(CultureInfo.CurrentCulture, Strings.TrackSaved, count, FormatLength(length)), "OK");
        }

        /// <summary>Shows a row's track on the map and goes back to it; a track already shown is hidden.</summary>
        /// <param name="item">The row.</param>
        /// <returns>A task that completes when the map is back.</returns>
        [RelayCommand]
        private async Task ShowSavedAsync(TrackItem? item)
        {
            if (item is null)
            {
                return;
            }

            if (item.IsShown)
            {
                ShowTrack(null);
                return;
            }

            ShowTrack(item.Info.FilePath);
            await navigation.GoToAsync("..");
        }

        /// <summary>Hands a row's GPX file to another app.</summary>
        /// <param name="item">The row.</param>
        /// <returns>A task that completes when the share sheet is shown.</returns>
        [RelayCommand]
        private async Task ShareSavedAsync(TrackItem? item)
        {
            if (item is not null)
            {
                await sharing.ShareFileAsync(item.Info.FilePath, item.Name, "application/gpx+xml");
            }
        }

        /// <summary>Deletes a row's track after asking, and hides it when it is on the map.</summary>
        /// <param name="item">The row.</param>
        /// <returns>A task that completes when the question is answered.</returns>
        [RelayCommand]
        private async Task DeleteSavedAsync(TrackItem? item)
        {
            if (item is null
                || !await dialogs.DisplayAlertAsync(Strings.Deleting, string.Format(CultureInfo.CurrentCulture, Strings.DeleteTrackQuestion, item.Name), Strings.Delete, Strings.Cancel))
            {
                return;
            }

            tracks.Delete(item.Info.FilePath);
            SavedTracks.Remove(item);
            if (ShownPath == item.Info.FilePath)
            {
                ShowTrack(null);
            }
        }

        /// <summary>Shows a saved track on the map and zooms to it, or hides it.</summary>
        /// <param name="path">The GPX file, or null to hide.</param>
        private void ShowTrack(string? path)
        {
            ShownPath = path;
            foreach (var item in SavedTracks)
            {
                item.IsShown = item.Info.FilePath == path;
            }

            IReadOnlyList<TrackPoint> points = path is null ? [] : tracks.Load(path);
            Line = points;
            LineChanged?.Invoke(this, EventArgs.Empty);
            if (points.Count > 0)
            {
                ZoomRequested?.Invoke(this, points);
            }
        }

        /// <summary>Follows the recording: the badge and the line on the map.</summary>
        private void Update()
        {
            IsRecording = tracks.IsRecording;
            if (!IsRecording)
            {
                StatusText = string.Empty;
                return;
            }

            var points = tracks.Points;
            StatusText = $"{FormatLength(tracks.Length)} · {points.Count}";
            Line = points;
            LineChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
