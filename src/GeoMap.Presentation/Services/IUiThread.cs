namespace GeoMap.Presentation.Services
{
    using System;

    /// <summary>The thread that owns the user interface, where bound properties must change.</summary>
    public interface IUiThread
    {
        /// <summary>Runs an action on the UI thread, later if called from another thread.</summary>
        /// <param name="action">The action.</param>
        public void Post(Action action);

        /// <summary>A timer that ticks on the UI thread; it starts stopped.</summary>
        /// <param name="interval">The time between ticks.</param>
        /// <param name="tick">Called on every tick.</param>
        /// <returns>The timer.</returns>
        public IUiTimer CreateTimer(TimeSpan interval, Action tick);
    }
}
