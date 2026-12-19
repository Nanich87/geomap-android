namespace GeoMap.App.Services;

/// <summary>
/// Keeps the app running while a receiver is connected (screen off, app in background).
/// On Android this is a foreground service with a notification.
/// </summary>
public interface IBackgroundExecution
{
    void Start();
    void Stop();
}
