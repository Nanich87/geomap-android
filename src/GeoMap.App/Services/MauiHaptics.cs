namespace GeoMap.App.Services
{
    using System;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Devices;

    /// <summary>The phone's vibration motor.</summary>
    public sealed class MauiHaptics : IHaptics
    {
        /// <inheritdoc />
        public void Confirm()
        {
            HapticFeedback.Default.Perform(HapticFeedbackType.LongPress);
        }

        /// <inheritdoc />
        public void Vibrate(TimeSpan duration)
        {
            Vibration.Default.Vibrate(duration);
        }
    }
}
