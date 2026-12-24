namespace GeoMap.Core.Usb
{
    /// <summary>The PL2303 generation: they differ in how they are started and how their buffers are reset.</summary>
    public enum ProlificType
    {
        /// <summary>The first PL2303 (H), with its own last start value.</summary>
        Legacy,

        /// <summary>PL2303HX, HXD, TA and TB: started with the vendor sequence.</summary>
        Hx,

        /// <summary>PL2303G (GC, GS, GT, GL, GE, GR): no vendor start sequence and other reset requests.</summary>
        Hxn,
    }
}
