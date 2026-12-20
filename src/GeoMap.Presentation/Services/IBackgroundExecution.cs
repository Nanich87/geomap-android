namespace GeoMap.Presentation.Services
{
    /// <summary>
    /// Keeps the app running while a receiver is connected (screen off, app in background).
    /// On Android this is a foreground service with a notification.
    /// </summary>
    public interface IBackgroundExecution
    {
        /// <summary>Starts keeping the app running in the background.</summary>
        /// <param name="usesLocation">Whether the position comes from the phone's own GNSS chip, not over Bluetooth.</param>
        public void Start(bool usesLocation);

        /// <summary>Stops keeping the app running in the background.</summary>
        public void Stop();
    }
}
