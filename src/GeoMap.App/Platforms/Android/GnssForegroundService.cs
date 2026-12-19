using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;

namespace GeoMap.App.Droid;

/// <summary>
/// Foreground service that keeps the Bluetooth link and NMEA processing alive with the screen off.
/// It owns nothing itself: the connection stays in <see cref="GnssService"/>; this only keeps the
/// process in the foreground, holds a partial wake lock and shows the fix in a notification.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice)]
public sealed class GnssForegroundService : Service
{
    private const string ChannelId = "gnss";
    private const int NotificationId = 1001;
    private static readonly TimeSpan NotificationInterval = TimeSpan.FromSeconds(2);

    private PowerManager.WakeLock? _wakeLock;
    private GnssService? _gnss;
    private DateTimeOffset _lastNotification;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        CreateChannel();

        var notification = BuildNotification("Свързване…");
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            StartForeground(NotificationId, notification, ForegroundService.TypeConnectedDevice);
        else
            StartForeground(NotificationId, notification);

        if (_wakeLock is null && GetSystemService(PowerService) is PowerManager pm)
        {
            _wakeLock = pm.NewWakeLock(WakeLockFlags.Partial, "GeoMap::Gnss");
            _wakeLock?.Acquire();
        }

        if (_gnss is null)
        {
            _gnss = IPlatformApplication.Current?.Services.GetService<GnssService>();
            if (_gnss is not null)
                _gnss.SnapshotUpdated += OnSnapshot;
        }

        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        if (_gnss is not null)
            _gnss.SnapshotUpdated -= OnSnapshot;
        _gnss = null;

        if (_wakeLock?.IsHeld == true)
            _wakeLock.Release();
        _wakeLock = null;

        base.OnDestroy();
    }

    private void OnSnapshot(object? sender, GnssSnapshot s)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastNotification < NotificationInterval)
            return;
        _lastNotification = now;

        var text = s.Quality.ToDisplayText();
        if (s.HorizontalAccuracy is { } h)
            text += $" · ±{(h < 1 ? (h * 100).ToString("0.0", CultureInfo.InvariantCulture) + " cm" : h.ToString("0.00", CultureInfo.InvariantCulture) + " m")}";
        if (s.SatellitesUsed is { } n)
            text += $" · {n} сат.";

        if (GetSystemService(NotificationService) is NotificationManager nm)
            nm.Notify(NotificationId, BuildNotification(text));
    }

    private Notification BuildNotification(string text)
    {
        var openApp = PackageManager?.GetLaunchIntentForPackage(PackageName!);
        var pending = openApp is null
            ? null
            : PendingIntent.GetActivity(this, 0, openApp, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        return new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle($"GNSS: {_gnss?.DeviceName ?? "приемник"}")!
            .SetContentText(text)!
            .SetSmallIcon(Resource.Mipmap.appicon)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetContentIntent(pending)!
            .SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate)!
            .Build()!;
    }

    private void CreateChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var channel = new NotificationChannel(ChannelId, "GNSS приемник", NotificationImportance.Low)
        {
            Description = "Връзка с външния GNSS приемник",
        };
        (GetSystemService(NotificationService) as NotificationManager)?.CreateNotificationChannel(channel);
    }
}

public sealed class AndroidBackgroundExecution : IBackgroundExecution
{
    public void Start()
    {
        var context = Platform.AppContext;
        var intent = new Intent(context, typeof(GnssForegroundService));
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    public void Stop()
    {
        var context = Platform.AppContext;
        context.StopService(new Intent(context, typeof(GnssForegroundService)));
    }
}

/// <summary>POST_NOTIFICATIONS is a runtime permission from Android 13 (API 33).</summary>
public sealed class NotificationPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? [(Android.Manifest.Permission.PostNotifications, true)]
            : [];
}
