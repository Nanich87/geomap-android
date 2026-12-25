namespace GeoMap.App.Services
{
    /// <summary>A page that shows a direction; <see cref="CompassWatch"/> runs the compass for it while it is in front.</summary>
    public interface ICompassPage
    {
        /// <summary>The page came to the front.</summary>
        /// <param name="isAvailable">Whether the phone has a compass.</param>
        public void OnCompassStarted(bool isAvailable);

        /// <summary>A new reading.</summary>
        /// <param name="heading">The magnetic heading of the top of the screen, degrees.</param>
        public void OnCompassReading(double heading);

        /// <summary>The page is no longer in front: no more readings.</summary>
        public void OnCompassStopped();
    }
}
