namespace GeoMap.App
{
    using Android.App;
    using Android.Content.PM;
    using Microsoft.Maui;

    /// <summary>The Android activity that hosts the MAUI app.</summary>
    [Activity(
        Theme = "@style/Maui.SplashTheme",
        MainLauncher = true,
        LaunchMode = LaunchMode.SingleTop,
        ConfigurationChanges = HandledChanges)]
    public class MainActivity : MauiAppCompatActivity
    {
        /// <summary>The changes MAUI handles itself, so the activity is not recreated (rotation, theme, size).</summary>
        private const ConfigChanges HandledChanges =
            ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
            ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density;
    }
}
