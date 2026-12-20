namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Tracks;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>The map's track button: starting and stopping a GPX track, and the saved tracks.</summary>
    public sealed partial class TrackViewModel : ObservableObject
    {
        private readonly TrackService tracks;
        private readonly GnssService gnss;
        private readonly IDialogService dialogs;
        private readonly IShareService sharing;

        /// <summary>Creates the view model and follows the recording.</summary>
        /// <param name="tracks">The track recording.</param>
        /// <param name="gnss">The receiver, to warn when there is no position.</param>
        /// <param name="dialogs">Shows menus and questions.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        public TrackViewModel(TrackService tracks, GnssService gnss, IDialogService dialogs, IShareService sharing, IUiThread uiThread)
        {
            this.tracks = tracks;
            this.gnss = gnss;
            this.dialogs = dialogs;
            this.sharing = sharing;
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
                await SavedTracksAsync();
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

        /// <summary>The saved tracks; picking one offers showing, sharing and deleting it.</summary>
        /// <returns>A task that completes when the menu is done.</returns>
        private async Task SavedTracksAsync()
        {
            var list = tracks.List();
            if (list.Count == 0)
            {
                await dialogs.DisplayAlertAsync(Strings.GpxTrack, Strings.NoSavedTracks, "OK");
                return;
            }

            var labels = list.Select(t => $"{t.Name} · {t.Size / 1024.0:0} KB").ToArray();
            var picked = Array.IndexOf(labels, await dialogs.DisplayActionSheetAsync(Strings.GpxTracks, Strings.Cancel, null, labels));
            if (picked < 0)
            {
                return;
            }

            var track = list[picked];
            string show = Strings.ShowOnMap, share = Strings.ShareGpx, delete = Strings.Delete;
            var action = await dialogs.DisplayActionSheetAsync(track.Name, Strings.Cancel, delete, show, share);
            if (action == show)
            {
                ShowTrack(track.FilePath);
            }
            else if (action == share)
            {
                await sharing.ShareFileAsync(track.FilePath, track.Name, "application/gpx+xml");
            }
            else if (action == delete
                && await dialogs.DisplayAlertAsync(Strings.Deleting, string.Format(CultureInfo.CurrentCulture, Strings.DeleteTrackQuestion, track.Name), Strings.Delete, Strings.Cancel))
            {
                tracks.Delete(track.FilePath);
                if (ShownPath == track.FilePath)
                {
                    ShowTrack(null);
                }
            }
        }

        /// <summary>Shows a saved track on the map and zooms to it, or hides it.</summary>
        /// <param name="path">The GPX file, or null to hide.</param>
        private void ShowTrack(string? path)
        {
            ShownPath = path;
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
