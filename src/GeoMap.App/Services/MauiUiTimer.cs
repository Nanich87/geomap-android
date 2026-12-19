namespace GeoMap.App.Services
{
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Dispatching;

    /// <summary>A MAUI dispatcher timer.</summary>
    /// <param name="timer">The timer.</param>
    public sealed class MauiUiTimer(IDispatcherTimer timer) : IUiTimer
    {
        /// <inheritdoc />
        public bool IsRunning => timer.IsRunning;

        /// <inheritdoc />
        public void Start()
        {
            timer.Start();
        }

        /// <inheritdoc />
        public void Stop()
        {
            timer.Stop();
        }
    }
}
