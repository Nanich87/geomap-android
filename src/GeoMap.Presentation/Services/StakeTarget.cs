namespace GeoMap.Presentation.Services
{
    /// <summary>
    /// A stakeout target, kept in grid (CCS2005) terms plus whatever heights are known for it.
    /// <see cref="LocalH"/> is set when the target was typed in the calibrated local system.
    /// </summary>
    /// <param name="Name">The target's name.</param>
    /// <param name="GridX">The CCS2005 X.</param>
    /// <param name="GridY">The CCS2005 Y.</param>
    /// <param name="EllipsoidalH">The ground's ellipsoidal height, if known.</param>
    /// <param name="ReceiverH">The height above mean sea level, as the receiver reports heights, if known.</param>
    /// <param name="LocalH">The local height, if known.</param>
    public sealed record StakeTarget(string Name, double GridX, double GridY, double? EllipsoidalH, double? ReceiverH, double? LocalH);
}
