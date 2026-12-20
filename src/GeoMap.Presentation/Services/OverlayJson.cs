namespace GeoMap.Presentation.Services
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>Source-generated, so it survives trimming in release builds.</summary>
    [JsonSerializable(typeof(List<MapOverlay>))]
    internal sealed partial class OverlayJson : JsonSerializerContext;
}
