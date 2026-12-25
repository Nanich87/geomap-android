namespace GeoMap.App
{
    using System;
    using Android.Views;
    using AndroidX.Core.View;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Application = Microsoft.Maui.Controls.Application;
    using View = Android.Views.View;

    /// <summary>
    /// Makes the clock and the icons at the top of the screen dark in the light theme, on a page without the green title
    /// bar. Everywhere else they stay white.
    /// </summary>
    public sealed class StatusBarIcons
    {
        private readonly ContentPage page;
        private bool isShown;

        /// <summary>Keeps the icons readable while the page is shown.</summary>
        /// <param name="page">A page without a title bar.</param>
        public StatusBarIcons(ContentPage page)
        {
            this.page = page;
            page.Appearing += OnAppearing;
            page.Loaded += OnLoaded;
            page.Disappearing += OnDisappearing;
        }

        /// <summary>Sets the icons and starts following the theme.</summary>
        /// <param name="sender">The page.</param>
        /// <param name="e">Not used.</param>
        private void OnAppearing(object? sender, EventArgs e)
        {
            if (!isShown && Application.Current is Application app)
            {
                app.RequestedThemeChanged += OnThemeChanged;
            }

            isShown = true;
            Update();
        }

        /// <summary>Sets the icons once the page has a window: the first time it appears before that.</summary>
        /// <param name="sender">The page.</param>
        /// <param name="e">Not used.</param>
        private void OnLoaded(object? sender, EventArgs e)
        {
            Update();
        }

        /// <summary>Gives the white icons back to the pages with a title bar.</summary>
        /// <param name="sender">The page.</param>
        /// <param name="e">Not used.</param>
        private void OnDisappearing(object? sender, EventArgs e)
        {
            if (isShown && Application.Current is Application app)
            {
                app.RequestedThemeChanged -= OnThemeChanged;
            }

            isShown = false;
            Update();
        }

        /// <summary>Follows a change of the phone's theme.</summary>
        /// <param name="sender">The app.</param>
        /// <param name="e">The new theme.</param>
        private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e)
        {
            // After MAUI has applied the new theme, which sets the icons as well.
            page.Dispatcher.Dispatch(Update);
        }

        /// <summary>Applies the color of the icons to the window the page is in (a sheet has its own).</summary>
        private void Update()
        {
            if (page.Handler?.PlatformView is not View view)
            {
                return;
            }

            var dark = isShown && Application.Current?.RequestedTheme != AppTheme.Dark;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                const int Flag = (int)WindowInsetsControllerAppearance.LightStatusBars;
                view.WindowInsetsController?.SetSystemBarsAppearance(dark ? Flag : 0, Flag);
            }
            else if (Platform.CurrentActivity?.Window is Android.Views.Window window && WindowCompat.GetInsetsController(window, view) is WindowInsetsControllerCompat controller)
            {
                controller.AppearanceLightStatusBars = dark;
            }
        }
    }
}
