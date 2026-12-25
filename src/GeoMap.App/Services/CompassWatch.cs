namespace GeoMap.App.Services
{
    using System;
    using Microsoft.Maui.Devices;
    using Microsoft.Maui.Devices.Sensors;

    /// <summary>
    /// Runs the phone's compass and keeps the screen on while a page that shows a direction is in front. It follows the
    /// shell and not the pages' own appearing and disappearing: those are not raised when the tab is changed from a page
    /// opened over another, and the sensor would stay on.
    /// </summary>
    public sealed class CompassWatch
    {
        private ICompassPage? current;

        /// <summary>Tells the watch what is in front now.</summary>
        /// <param name="page">The page; null when the app is not visible.</param>
        public void SetFrontPage(object? page)
        {
            var next = page as ICompassPage;
            if (ReferenceEquals(next, current))
            {
                return;
            }

            current?.OnCompassStopped();
            current = next;
            DeviceDisplay.Current.KeepScreenOn = next is not null;
            if (next is null)
            {
                StopSensor();
            }
            else
            {
                next.OnCompassStarted(StartSensor());
            }
        }

        /// <summary>Starts the sensor unless it already runs.</summary>
        /// <returns>False when the phone has no compass.</returns>
        private bool StartSensor()
        {
            try
            {
                if (!Compass.Default.IsSupported)
                {
                    return false;
                }

                if (!Compass.Default.IsMonitoring)
                {
                    Compass.Default.ReadingChanged += OnReading;
                    Compass.Default.Start(SensorSpeed.UI, applyLowPassFilter: true);
                }

                return true;
            }
            catch (Exception)
            {
                Compass.Default.ReadingChanged -= OnReading;
                return false;
            }
        }

        /// <summary>Stops the sensor if it runs.</summary>
        private void StopSensor()
        {
            try
            {
                if (Compass.Default.IsMonitoring)
                {
                    Compass.Default.ReadingChanged -= OnReading;
                    Compass.Default.Stop();
                }
            }
            catch (Exception)
            {
                // Nothing was running.
            }
        }

        /// <summary>Passes a reading on, turned to the top of the screen: the sensor's own is for the phone upright.</summary>
        /// <param name="sender">The compass.</param>
        /// <param name="e">The reading.</param>
        private void OnReading(object? sender, CompassChangedEventArgs e)
        {
            var turn = DeviceDisplay.Current.MainDisplayInfo.Rotation switch
            {
                DisplayRotation.Rotation90 => 90,
                DisplayRotation.Rotation180 => 180,
                DisplayRotation.Rotation270 => 270,
                _ => 0,
            };
            current?.OnCompassReading((e.Reading.HeadingMagneticNorth + turn) % 360);
        }
    }
}
