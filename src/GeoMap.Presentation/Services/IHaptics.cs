namespace GeoMap.Presentation.Services
{
    using System;

    /// <summary>Short vibrations that confirm an action without looking at the screen.</summary>
    public interface IHaptics
    {
        /// <summary>A firm tap, e.g. when a point is recorded.</summary>
        public void Confirm();

        /// <summary>A longer vibration, e.g. when the stakeout target is reached.</summary>
        /// <param name="duration">How long to vibrate.</param>
        public void Vibrate(TimeSpan duration);
    }
}
