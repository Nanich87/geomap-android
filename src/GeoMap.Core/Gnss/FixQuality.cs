namespace GeoMap.Core.Gnss
{
    /// <summary>GGA fix quality indicator (field 6).</summary>
    public enum FixQuality
    {
        Invalid = 0,
        Autonomous = 1,
        Dgps = 2,
        Pps = 3,
        RtkFixed = 4,
        RtkFloat = 5,
        DeadReckoning = 6,
        Manual = 7,
        Simulation = 8,
    }

    /// <summary>Helpers for <see cref="FixQuality"/>.</summary>
    public static class FixQualityExtensions
    {
        /// <summary>
        /// Whether the receiver reports any position (anything but <see cref="FixQuality.Invalid"/>).
        /// </summary>
        public static bool HasPosition(this FixQuality q)
        {
            return q is not FixQuality.Invalid;
        }

        /// <summary>Whether the fix is RTK, float or fixed.</summary>
        public static bool IsRtk(this FixQuality q)
        {
            return q is FixQuality.RtkFixed or FixQuality.RtkFloat;
        }

        /// <summary>Short Bulgarian label for the UI.</summary>
        public static string ToDisplayText(this FixQuality q)
        {
            return q switch
            {
                FixQuality.Invalid => "Няма решение",
                FixQuality.Autonomous => "Автономно",
                FixQuality.Dgps => "DGPS",
                FixQuality.Pps => "PPS",
                FixQuality.RtkFixed => "RTK Fixed",
                FixQuality.RtkFloat => "RTK Float",
                FixQuality.DeadReckoning => "Оценка (DR)",
                FixQuality.Manual => "Ръчно",
                FixQuality.Simulation => "Симулация",
                _ => q.ToString(),
            };
        }
    }
}
