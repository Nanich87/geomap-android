namespace GeoMap.Presentation.Services
{
    /// <summary>A repeating timer on the UI thread.</summary>
    public interface IUiTimer
    {
        /// <summary>Gets a value indicating whether the timer runs.</summary>
        public bool IsRunning { get; }

        /// <summary>Starts the ticks.</summary>
        public void Start();

        /// <summary>Stops the ticks.</summary>
        public void Stop();
    }
}
