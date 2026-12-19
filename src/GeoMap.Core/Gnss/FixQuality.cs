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
}
