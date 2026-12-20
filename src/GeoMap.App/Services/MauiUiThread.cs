namespace GeoMap.App.Services
{
    using System;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Dispatching;

    /// <summary>The MAUI main thread and its timers.</summary>
    /// <param name="dispatcher">The app's dispatcher.</param>
    public sealed class MauiUiThread(IDispatcher dispatcher) : IUiThread
    {
        /// <inheritdoc />
        public void Post(Action action)
        {
            MainThread.BeginInvokeOnMainThread(action);
        }

        /// <inheritdoc />
        public IUiTimer CreateTimer(TimeSpan interval, Action tick)
        {
            var timer = dispatcher.CreateTimer();
            timer.Interval = interval;
            timer.Tick += (_, _) => tick();
            return new MauiUiTimer(timer);
        }
    }
}
