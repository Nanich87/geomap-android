namespace GeoMap.Core.Gnss
{
    /// <summary>
    /// The answer to one setup step; <see cref="UsedFallback"/> when its fallback was sent after a refusal.
    /// </summary>
    /// <param name="Step">The step.</param>
    /// <param name="Outcome">How the receiver answered.</param>
    /// <param name="UsedFallback">Whether the fallback was sent.</param>
    public sealed record SetupResult(SetupStep Step, SetupOutcome Outcome, bool UsedFallback = false);
}
