namespace GeoMap.Core.Gnss
{
    using GeoMap.Core.Resources;

    /// <summary>Helpers for <see cref="FixQuality"/>.</summary>
    public static class FixQualityExtensions
    {
        /// <summary>
        /// Whether the receiver reports any position (anything but <see cref="FixQuality.Invalid"/>).
        /// </summary>
        /// <param name="q">The fix quality.</param>
        /// <returns>True when there is a position.</returns>
        public static bool HasPosition(this FixQuality q)
        {
            return q is not FixQuality.Invalid;
        }

        /// <summary>Whether the fix is RTK, float or fixed.</summary>
        /// <param name="q">The fix quality.</param>
        /// <returns>True for RTK Float and RTK Fixed.</returns>
        public static bool IsRtk(this FixQuality q)
        {
            return q is FixQuality.RtkFixed or FixQuality.RtkFloat;
        }

        /// <summary>Short Bulgarian label for the UI.</summary>
        /// <param name="q">The fix quality.</param>
        /// <returns>The label, e.g. "RTK Fixed".</returns>
        public static string ToDisplayText(this FixQuality q)
        {
            return q switch
            {
                FixQuality.Invalid => CoreStrings.FixNone,
                FixQuality.Autonomous => CoreStrings.FixAutonomous,
                FixQuality.Dgps => "DGPS",
                FixQuality.Pps => "PPS",
                FixQuality.RtkFixed => "RTK Fixed",
                FixQuality.RtkFloat => "RTK Float",
                FixQuality.DeadReckoning => CoreStrings.FixEstimated,
                FixQuality.Manual => CoreStrings.FixManual,
                FixQuality.Simulation => CoreStrings.FixSimulation,
                _ => q.ToString(),
            };
        }
    }
}
