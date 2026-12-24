namespace GeoMap.App.Droid
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Android.App;
    using Android.Content;
    using Android.Content.PM;
    using Android.Hardware.Usb;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Usb;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.ApplicationModel;

    /// <summary>Receivers on a USB cable through Android's USB host API.</summary>
    public sealed class AndroidUsbSerial : IUsbSerial
    {
        /// <summary>The broadcast that brings the user's answer to the permission request.</summary>
        private const string PermissionAction = "com.geomap.app.USB_PERMISSION";

        /// <inheritdoc />
        public bool IsAvailable => Manager is not null && Platform.AppContext.PackageManager?.HasSystemFeature(PackageManager.FeatureUsbHost) == true;

        private static UsbManager? Manager => Platform.AppContext.GetSystemService(Context.UsbService) as UsbManager;

        /// <inheritdoc />
        public IReadOnlyList<UsbDeviceInfo> GetDevices()
        {
            var devices = Manager?.DeviceList?.Values;
            if (devices is null)
            {
                return [];
            }

            var list = new List<UsbDeviceInfo>();
            foreach (var d in devices)
            {
                if (d.DeviceName is not string systemName || UsbSerialChips.Identify(d.VendorId, HasCdcInterface(d)) is not UsbSerialChip chip)
                {
                    continue;
                }

                list.Add(new UsbDeviceInfo(ProductName(d) ?? UsbSerialChips.DisplayName(chip), systemName, d.VendorId, d.ProductId, chip));
            }

            return list;
        }

        /// <inheritdoc />
        public async Task<bool> EnsurePermissionAsync(UsbDeviceInfo device)
        {
            if (Manager is not UsbManager manager || Find(manager, device) is not UsbDevice d)
            {
                return false;
            }

            if (manager.HasPermission(d))
            {
                return true;
            }

            var context = Platform.AppContext;
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var receiver = new PermissionReceiver(answer);
            var filter = new IntentFilter(PermissionAction);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                context.RegisterReceiver(receiver, filter, ReceiverFlags.NotExported);
            }
            else
            {
                context.RegisterReceiver(receiver, filter);
            }

            try
            {
                // Mutable: the system adds the device and the answer to the intent. Explicit: Android 14 requires it.
                var intent = new Intent(PermissionAction).SetPackage(context.PackageName);
                var flags = OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0;
                var pending = PendingIntent.GetBroadcast(context, 0, intent, flags);
                manager.RequestPermission(d, pending);
                return await answer.Task && manager.HasPermission(d);
            }
            finally
            {
                context.UnregisterReceiver(receiver);
            }
        }

        /// <inheritdoc />
        public async Task<IGnssConnection> ConnectAsync(UsbDeviceInfo device, int baudRate, CancellationToken ct)
        {
            if (Manager is not UsbManager manager || Find(manager, device) is not UsbDevice d)
            {
                throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbOpenFailed, device.Name));
            }

            return await Task.Run(() => UsbSerialPort.Open(manager, d, device.Chip, device.Name, baudRate), ct);
        }

        /// <summary>Whether a device has a CDC communication or data interface.</summary>
        /// <param name="d">The device.</param>
        /// <returns>True for a standard USB serial device.</returns>
        private static bool HasCdcInterface(UsbDevice d)
        {
            return Enumerable.Range(0, d.InterfaceCount)
                .Select(d.GetInterface)
                .Any(i => i?.InterfaceClass is UsbClass.Comm or UsbClass.CdcData);
        }

        /// <summary>The device's product name, when it gives one and the system lets the app read it.</summary>
        /// <param name="d">The device.</param>
        /// <returns>The name, or null.</returns>
        private static string? ProductName(UsbDevice d)
        {
            try
            {
                return string.IsNullOrWhiteSpace(d.ProductName) ? null : d.ProductName.Trim();
            }
            catch (Java.Lang.SecurityException)
            {
                return null;
            }
        }

        /// <summary>The plugged-in device with the system name of <paramref name="device"/>.</summary>
        /// <param name="manager">The USB manager.</param>
        /// <param name="device">The device as listed.</param>
        /// <returns>The device, or null when it was unplugged.</returns>
        private static UsbDevice? Find(UsbManager manager, UsbDeviceInfo device)
        {
            return manager.DeviceList?.TryGetValue(device.DeviceName, out var d) == true ? d : null;
        }

        /// <summary>Passes the user's answer to the permission request on.</summary>
        /// <param name="answer">Completes with the answer.</param>
        private sealed class PermissionReceiver(TaskCompletionSource<bool> answer) : BroadcastReceiver
        {
            /// <inheritdoc />
            public override void OnReceive(Context? context, Intent? intent)
            {
                answer.TrySetResult(intent?.GetBooleanExtra(UsbManager.ExtraPermissionGranted, false) == true);
            }
        }
    }
}
