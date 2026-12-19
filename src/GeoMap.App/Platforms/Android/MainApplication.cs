namespace GeoMap.App
{
    using System;
    using Android.App;
    using Android.Runtime;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Hosting;

    /// <summary>The Android application that starts MAUI.</summary>
    [Application]
    public class MainApplication : MauiApplication
    {
        /// <summary>Called by Android with the native handle.</summary>
        /// <param name="handle">The native object.</param>
        /// <param name="ownership">Who owns the handle.</param>
        public MainApplication(IntPtr handle, JniHandleOwnership ownership)
            : base(handle, ownership)
        {
        }

        /// <summary>Builds the MAUI app.</summary>
        /// <returns>The app.</returns>
        protected override MauiApp CreateMauiApp()
        {
            return MauiProgram.CreateMauiApp();
        }
    }
}
