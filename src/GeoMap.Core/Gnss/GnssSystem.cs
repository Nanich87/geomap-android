namespace GeoMap.Core.Gnss
{
    /// <summary>A satellite navigation system, in the order the satellites are listed.</summary>
    public enum GnssSystem
    {
        /// <summary>GPS (USA).</summary>
        Gps,

        /// <summary>GLONASS (Russia).</summary>
        Glonass,

        /// <summary>Galileo (EU).</summary>
        Galileo,

        /// <summary>BeiDou (China).</summary>
        BeiDou,

        /// <summary>QZSS (Japan).</summary>
        Qzss,

        /// <summary>NavIC (India).</summary>
        NavIc,

        /// <summary>Correction satellites, such as EGNOS.</summary>
        Sbas,

        /// <summary>A system the app does not recognise.</summary>
        Unknown,
    }
}
