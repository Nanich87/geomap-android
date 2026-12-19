namespace GeoMap.Core.Gnss
{
    /// <summary>The receiver families GeoMap can configure.</summary>
    public enum ReceiverModel
    {
        /// <summary>u-blox generation 9 (ZED-F9P, C099-F9P): UBX-CFG-VALSET.</summary>
        UbloxF9,
        /// <summary>u-blox M8 (NEO-M8N): UBX-CFG-MSG, CFG-RATE, CFG-CFG.</summary>
        UbloxM8,
        /// <summary>Unicore UM980/UM982 (NebulasIV): text commands.</summary>
        Unicore,
    }
}
