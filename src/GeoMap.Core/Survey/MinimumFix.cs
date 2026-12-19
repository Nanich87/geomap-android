namespace GeoMap.Core.Survey
{
    /// <summary>Which epochs a measurement accepts.</summary>
    public enum MinimumFix
    {
        Any,
        Dgps,
        RtkFloat,
        RtkFixed,
    }
}
