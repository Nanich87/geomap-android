using System;
using Android.App;
using Android.Runtime;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;

namespace GeoMap.App
{
    /// <summary>The Android application that starts MAUI.</summary>
    [Application]
    public class MainApplication : MauiApplication
    {
        /// <summary>Called by Android with the native handle.</summary>
        public MainApplication(IntPtr handle, JniHandleOwnership ownership)
            : base(handle, ownership)
        {
        }

        /// <summary>Builds the MAUI app.</summary>
        protected override MauiApp CreateMauiApp()
        {
            return MauiProgram.CreateMauiApp();
        }
    }
}
