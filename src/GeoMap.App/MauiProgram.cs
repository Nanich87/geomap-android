namespace GeoMap.App
{
    using System;
    using System.IO;
    using System.Threading.Tasks;
    using GeoMap.App.Services;
    using GeoMap.App.Views;
    using GeoMap.Presentation;
    using GeoMap.Presentation.Services;
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using Microsoft.Maui;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls.Hosting;
    using Microsoft.Maui.Hosting;
    using Microsoft.Maui.Storage;
    using SkiaSharp.Views.Maui.Controls.Hosting;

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

            builder.Services.AddSingleton<IDialogService, MauiDialogService>();
            builder.Services.AddSingleton<INavigationService, MauiNavigationService>();
            builder.Services.AddSingleton<IUiThread, MauiUiThread>();
            builder.Services.AddSingleton<ISettings, MauiSettings>();
            builder.Services.AddSingleton<ISecretStore, MauiSecretStore>();
            builder.Services.AddSingleton<IAppEnvironment, MauiAppEnvironment>();
            builder.Services.AddSingleton<IShareService, MauiShareService>();
            builder.Services.AddSingleton<IFilePickerService, MauiFilePickerService>();
            builder.Services.AddSingleton<IHaptics, MauiHaptics>();
            builder.Services.AddSingleton<CompassWatch>();
            builder.Services.AddSingleton<IBluetoothConnector, Droid.AndroidBluetoothConnector>();
            builder.Services.AddSingleton<IBuiltInGnss, Droid.AndroidBuiltInGnss>();
            builder.Services.AddSingleton<IUsbSerial, Droid.AndroidUsbSerial>();
            builder.Services.AddSingleton<IBackgroundExecution, Droid.AndroidBackgroundExecution>();
            builder.Services.AddSingleton<GeoidService>();
            builder.Services.AddSingleton<GnssService>();
            builder.Services.AddSingleton<ProjectService>();
            builder.Services.AddSingleton<CalibrationService>();
            builder.Services.AddSingleton<StakeoutService>();
            builder.Services.AddSingleton<NtripService>();
            builder.Services.AddSingleton<DrawingService>();
            builder.Services.AddSingleton<TrackService>();
            builder.Services.AddSingleton<MapLayersService>();
            builder.Services.AddSingleton<MapViewStore>();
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
            builder.Services.AddSingleton<GeoidViewModel>();
            builder.Services.AddSingleton<StakeoutViewModel>();
            builder.Services.AddSingleton<NtripViewModel>();
            builder.Services.AddSingleton<DrawingViewModel>();
            builder.Services.AddSingleton<DataViewModel>();
            builder.Services.AddSingleton<MeasureViewModel>();
            builder.Services.AddSingleton<TrackViewModel>();
            builder.Services.AddSingleton<LayersViewModel>();
            builder.Services.AddTransient<LayersPage>();
            builder.Services.AddTransient<DataPage>();
            builder.Services.AddTransient<ImportViewModel>();
            builder.Services.AddTransient<ImportPage>();
            builder.Services.AddTransient<CheckViewModel>();
            builder.Services.AddTransient<CheckPage>();
            builder.Services.AddTransient<TracksPage>();
            builder.Services.AddTransient<SatellitesPage>();
            builder.Services.AddTransient<CompassViewModel>();
            builder.Services.AddTransient<CompassPage>();
            builder.Services.AddTransient<NtripPage>();
            builder.Services.AddSingleton<StakeoutPage>();
            builder.Services.AddTransient<CalibrationPage>();

            // The log file can be shared from the receiver page, to see what went wrong in the field.
            var logFile = new FileLoggerProvider(Path.Combine(FileSystem.AppDataDirectory, "logs", "geomap.log"));
            builder.Logging.AddProvider(logFile);
            builder.Services.AddSingleton(logFile);
#if DEBUG
            builder.Logging.AddDebug();
#endif

            var app = builder.Build();

            // Crashes go to the log file too.
            var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("App");
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                log.LogCritical(e.ExceptionObject as Exception, "Unhandled exception");
            TaskScheduler.UnobservedTaskException += (_, e) => log.LogError(e.Exception, "Unobserved task exception");
            log.LogInformation("GeoMap {Version} started", AppInfo.VersionString);

            // Open the project used last time.
            app.Services.GetRequiredService<ProjectService>().RestoreLast();

            // Created now so it hears the receiver connect (auto-connect).
            app.Services.GetRequiredService<NtripService>();

            return app;
        }
    }
}
