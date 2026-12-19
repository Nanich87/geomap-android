namespace GeoMap.App
{
    using GeoMap.App.Services;
    using GeoMap.App.ViewModels;
    using GeoMap.App.Views;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls.Hosting;
    using Microsoft.Maui.Hosting;
    using SkiaSharp.Views.Maui.Controls.Hosting;
#if DEBUG
    using Microsoft.Extensions.Logging;
#endif

    /// <summary>The app's start-up: MAUI, Mapsui, fonts and the services.</summary>
    public static class MauiProgram
    {
        /// <summary>Builds the app with its fonts, services, view models and pages.</summary>
        /// <returns>The app.</returns>
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseSkiaSharp() // required by Mapsui
                .ConfigureFonts(fonts => fonts.AddFont("fa-solid-900.ttf", Icons.Font));

            builder.Services.AddSingleton<IBluetoothConnector, Droid.AndroidBluetoothConnector>();
            builder.Services.AddSingleton<IBackgroundExecution, Droid.AndroidBackgroundExecution>();
            builder.Services.AddSingleton<GnssService>();
            builder.Services.AddSingleton<ProjectService>();
            builder.Services.AddSingleton<CalibrationService>();
            builder.Services.AddSingleton<StakeoutService>();
            builder.Services.AddSingleton<NtripService>();
            builder.Services.AddSingleton<DrawingService>();
            builder.Services.AddSingleton<MapLayersService>();
            builder.Services.AddSingleton<TileCacheService>();
            builder.Services.AddSingleton<TileDownloadService>();

            builder.Services.AddSingleton<MapViewModel>();
            builder.Services.AddSingleton<ReceiverViewModel>();
            builder.Services.AddSingleton<MapPage>();
            builder.Services.AddSingleton<ReceiverPage>();
            builder.Services.AddSingleton<ProjectsViewModel>();
            builder.Services.AddSingleton<ProjectsPage>();
            builder.Services.AddTransient<RecordPointViewModel>();
            builder.Services.AddTransient<RecordPointPage>();
            builder.Services.AddSingleton<CalibrationViewModel>();
            builder.Services.AddSingleton<StakeoutViewModel>();
            builder.Services.AddSingleton<NtripViewModel>();
            builder.Services.AddSingleton<DrawingViewModel>();
            builder.Services.AddSingleton<DataViewModel>();
            builder.Services.AddSingleton<MeasureViewModel>();
            builder.Services.AddSingleton<LayersViewModel>();
            builder.Services.AddTransient<LayersPage>();
            builder.Services.AddTransient<DataPage>();
            builder.Services.AddTransient<NtripPage>();
            builder.Services.AddSingleton<StakeoutPage>();
            builder.Services.AddTransient<CalibrationPage>();

#if DEBUG
            builder.Logging.AddDebug();
#endif

            var app = builder.Build();

            // Open the project used last time.
            app.Services.GetRequiredService<ProjectService>().RestoreLast();

            // Created now so it hears the receiver connect (auto-connect).
            app.Services.GetRequiredService<NtripService>();

            return app;
        }
    }
}
