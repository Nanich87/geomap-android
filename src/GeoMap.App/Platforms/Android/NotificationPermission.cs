namespace GeoMap.App.Droid
{
    using System;
    using Microsoft.Maui.ApplicationModel;

    /// <summary>POST_NOTIFICATIONS is a runtime permission from Android 13 (API 33).</summary>
    public sealed class NotificationPermission : Permissions.BasePlatformPermission
    {
        /// <summary>POST_NOTIFICATIONS on Android 13+, nothing before.</summary>
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(33)
                ? [(Android.Manifest.Permission.PostNotifications, true)]
                : [];
    }
}
