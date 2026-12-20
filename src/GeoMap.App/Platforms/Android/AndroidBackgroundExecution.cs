namespace GeoMap.App.Droid
{
    using System;
    using Android.Content;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.ApplicationModel;

    /// <summary>
    /// Keeps the receiver link alive with the screen off through <see cref="GnssForegroundService"/>.
    /// </summary>
    public sealed class AndroidBackgroundExecution : IBackgroundExecution
    {
        /// <summary>Starts the foreground service.</summary>
        /// <param name="usesLocation">Whether the position comes from the phone's own chip.</param>
        public void Start(bool usesLocation)
        {
            var context = Platform.AppContext;
            var intent = new Intent(context, typeof(GnssForegroundService));
            intent.PutExtra(GnssForegroundService.UsesLocationExtra, usesLocation);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }
        }

        /// <summary>Stops the foreground service.</summary>
        public void Stop()
        {
            var context = Platform.AppContext;
            context.StopService(new Intent(context, typeof(GnssForegroundService)));
        }
    }
}
