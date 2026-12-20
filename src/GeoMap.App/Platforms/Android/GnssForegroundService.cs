namespace GeoMap.App.Droid
{
    using System;
    using System.Globalization;
    using Android.App;
    using Android.Content;
    using Android.Content.PM;
    using Android.OS;
    using AndroidX.Core.App;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Maui;

    /// <summary>
    /// Foreground service that keeps the Bluetooth link (or the phone's own GNSS chip) and NMEA processing alive with
    /// the screen off.
    /// It owns nothing itself: the connection stays in <see cref="GnssService"/>; this only keeps the
    /// process in the foreground, holds a partial wake lock and shows the fix in a notification.
    /// </summary>
    [Service(Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice | ForegroundService.TypeLocation)]
    public sealed class GnssForegroundService : Service
    {
        /// <summary>The start intent's flag: the position comes from the phone's own chip, not over Bluetooth.</summary>
        public const string UsesLocationExtra = "usesLocation";

        private const string ChannelId = "gnss";
        private const int NotificationId = 1001;
        private static readonly TimeSpan NotificationInterval = TimeSpan.FromSeconds(2);

        private PowerManager.WakeLock? wakeLock;
        private GnssService? gnss;
        private DateTimeOffset lastNotification;

        /// <summary>Not a bound service.</summary>
        /// <param name="intent">Not used.</param>
        /// <returns>Always null.</returns>
        public override IBinder? OnBind(Intent? intent)
        {
            return null;
        }

        /// <summary>Goes to the foreground with a notification and holds a partial wake lock.</summary>
        /// <param name="intent">The start request.</param>
        /// <param name="flags">Not used.</param>
        /// <param name="startId">Not used.</param>
        /// <returns>Not sticky: Android does not restart the service by itself after stopping it.</returns>
        public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
        {
            CreateChannel();

            var notification = BuildNotification(Strings.Connecting);
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                var type = intent?.GetBooleanExtra(UsesLocationExtra, false) == true
                    ? ForegroundService.TypeLocation
                    : ForegroundService.TypeConnectedDevice;
                StartForeground(NotificationId, notification, type);
            }
            else
            {
                StartForeground(NotificationId, notification);
            }

            if (wakeLock is null && GetSystemService(PowerService) is PowerManager pm)
            {
                wakeLock = pm.NewWakeLock(WakeLockFlags.Partial, "GeoMap::Gnss");
                wakeLock?.Acquire();
            }

            if (gnss is null)
            {
                gnss = IPlatformApplication.Current?.Services.GetService<GnssService>();
                if (gnss is not null)
                {
                    gnss.SnapshotUpdated += OnSnapshot;
                }
            }

            return StartCommandResult.NotSticky;
        }

        /// <summary>Releases the wake lock and stops following the receiver.</summary>
        public override void OnDestroy()
        {
            if (gnss is not null)
            {
                gnss.SnapshotUpdated -= OnSnapshot;
            }

            gnss = null;

            if (wakeLock?.IsHeld == true)
            {
                wakeLock.Release();
            }

            wakeLock = null;

            base.OnDestroy();
        }

        /// <summary>Updates the notification with the fix, at most every few seconds.</summary>
        /// <param name="sender">The GNSS service.</param>
        /// <param name="s">The latest epoch.</param>
        private void OnSnapshot(object? sender, GnssSnapshot s)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - lastNotification < NotificationInterval)
            {
                return;
            }

            lastNotification = now;

            var text = s.Quality.ToDisplayText();
            if (s.HorizontalAccuracy is double h)
            {
                text += $" · ±{(h < 1 ? (h * 100).ToString("0.0", CultureInfo.InvariantCulture) + " cm" : h.ToString("0.00", CultureInfo.InvariantCulture) + " m")}";
            }

            if (s.SatellitesUsed is int n)
            {
                text += string.Format(CultureInfo.CurrentCulture, Strings.NotificationSatellites, n);
            }

            if (GetSystemService(NotificationService) is NotificationManager nm)
            {
                nm.Notify(NotificationId, BuildNotification(text));
            }
        }

        /// <summary>The ongoing notification that opens the app when tapped.</summary>
        /// <param name="text">The notification's text.</param>
        /// <returns>The notification.</returns>
        private Notification BuildNotification(string text)
        {
            var openApp = PackageManager?.GetLaunchIntentForPackage(PackageName!);
            var pending = openApp is null
                ? null
                : PendingIntent.GetActivity(this, 0, openApp, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

            return new NotificationCompat.Builder(this, ChannelId)
                .SetContentTitle($"GNSS: {gnss?.DeviceName ?? Strings.ReceiverFallbackName}")!
                .SetContentText(text)!
                .SetSmallIcon(Resource.Mipmap.appicon)!
                .SetOngoing(true)!
                .SetOnlyAlertOnce(true)!
                .SetContentIntent(pending)!
                .SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate)!
                .Build()!;
        }

        /// <summary>Creates the low-importance notification channel (Android 8+).</summary>
        private void CreateChannel()
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                return;
            }

            var channel = new NotificationChannel(ChannelId, Strings.GnssReceiver, NotificationImportance.Low)
            {
                Description = Strings.GnssChannelDescription,
            };
            (GetSystemService(NotificationService) as NotificationManager)?.CreateNotificationChannel(channel);
        }
    }
}
