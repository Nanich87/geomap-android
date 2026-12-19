namespace GeoMap.App.Droid
{
    using System;
    using Android;
    using Microsoft.Maui.ApplicationModel;

    /// <summary>BLUETOOTH_CONNECT is a runtime permission from Android 12 (API 31).</summary>
    public sealed class BluetoothConnectPermission : Permissions.BasePlatformPermission
    {
        /// <summary>BLUETOOTH_CONNECT on Android 12+, the old BLUETOOTH and BLUETOOTH_ADMIN before.</summary>
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(31)
                ? [(Manifest.Permission.BluetoothConnect, true)]
                : [(Manifest.Permission.Bluetooth, false)];
    }
}
