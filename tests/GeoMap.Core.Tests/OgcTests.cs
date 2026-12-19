namespace GeoMap.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Ogc;
    using Xunit;

    public class OgcTests
    {
        private const string Wms130 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <WMS_Capabilities version="1.3.0" xmlns="http://www.opengis.net/wms" xmlns:xlink="http://www.w3.org/1999/xlink">
          <Service><Name>WMS</Name><Title>Ортофото тест</Title></Service>
          <Capability>
            <Request>
              <GetMap>
                <Format>image/jpeg</Format><Format>image/png</Format>
                <DCPType><HTTP><Get><OnlineResource xlink:href="https://example.org/wms?map=ortho&amp;"/></Get></HTTP></DCPType>
              </GetMap>
            </Request>
            <Layer>
              <Title>Корен</Title>
              <CRS>EPSG:7801</CRS><CRS>EPSG:3857</CRS>
              <Layer queryable="1"><Name>ortho2023</Name><Title>Ортофото 2023</Title><CRS>EPSG:4326</CRS></Layer>
              <Layer><Title>Група без име</Title>
                <Layer><Name>cadastre</Name><Title>Кадастър</Title></Layer>
              </Layer>
            </Layer>
          </Capability>
        </WMS_Capabilities>
        """;

        private const string Wms111 = """
        <WMT_MS_Capabilities version="1.1.1">
          <Service><Title>Old</Title></Service>
          <Capability>
            <Request><GetMap><Format>image/png</Format>
              <DCPType><HTTP><Get><OnlineResource xmlns:xlink="http://www.w3.org/1999/xlink" xlink:href="http://old.example/cgi?"/></Get></HTTP></DCPType>
            </GetMap></Request>
            <Layer><SRS>EPSG:4326 EPSG:900913</SRS><Layer><Name>roads</Name><Title>Пътища</Title></Layer></Layer>
          </Capability>
        </WMT_MS_Capabilities>
        """;

        private const string Wfs200 = """
        <wfs:WFS_Capabilities version="2.0.0" xmlns:wfs="http://www.opengis.net/wfs/2.0" xmlns:ows="http://www.opengis.net/ows/1.1" xmlns:xlink="http://www.w3.org/1999/xlink">
          <ows:ServiceIdentification><ows:Title>Имоти</ows:Title></ows:ServiceIdentification>
          <ows:OperationsMetadata>
            <ows:Operation name="GetFeature">
              <ows:DCP><ows:HTTP><ows:Get xlink:href="https://example.org/wfs"/></ows:HTTP></ows:DCP>
              <ows:Parameter name="outputFormat"><ows:AllowedValues><ows:Value>application/gml+xml; version=3.2</ows:Value><ows:Value>application/json</ows:Value></ows:AllowedValues></ows:Parameter>
            </ows:Operation>
          </ows:OperationsMetadata>
          <wfs:FeatureTypeList>
            <wfs:FeatureType><wfs:Name>cad:parcels</wfs:Name><wfs:Title>Поземлени имоти</wfs:Title>
              <wfs:DefaultCRS>urn:ogc:def:crs:EPSG::7801</wfs:DefaultCRS><wfs:OtherCRS>urn:ogc:def:crs:EPSG::4326</wfs:OtherCRS></wfs:FeatureType>
            <wfs:FeatureType><wfs:Name>cad:other</wfs:Name><wfs:Title>Друго</wfs:Title>
              <wfs:DefaultCRS>urn:ogc:def:crs:EPSG::32635</wfs:DefaultCRS></wfs:FeatureType>
          </wfs:FeatureTypeList>
        </wfs:WFS_Capabilities>
        """;

        private const string Wfs100 = """
        <WFS_Capabilities version="1.0.0" xmlns="http://www.opengis.net/wfs">
          <Service><Title>Стар WFS</Title></Service>
          <Capability><Request><GetFeature>
            <ResultFormat><GML2/><GEOJSON/></ResultFormat>
            <DCPType><HTTP><Get onlineResource="http://old.example/wfs?"/></HTTP></DCPType>
          </GetFeature></Request></Capability>
          <FeatureTypeList><FeatureType><Name>pts</Name><Title>Точки</Title><SRS>EPSG:4326</SRS></FeatureType></FeatureTypeList>
        </WFS_Capabilities>
        """;

        private const string GeoJson = """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","id":"p.1","geometry":{"type":"Point","coordinates":[23.32,42.69]},"properties":{"name":"Т1","h":600.5,"n":null}},
          {"type":"Feature","geometry":{"type":"MultiPolygon","coordinates":[[[[0,0],[0,1],[1,1],[0,0]],[[0.1,0.1],[0.2,0.1],[0.1,0.2],[0.1,0.1]]],[[[5,5],[5,6],[6,6],[5,5]]]]},"properties":{}},
          {"type":"Feature","geometry":{"type":"GeometryCollection","geometries":[{"type":"LineString","coordinates":[[1,2],[3,4,5]]}]},"properties":{}}
        ]}
        """;

        private const string Gml2 = """
        <wfs:FeatureCollection xmlns:wfs="http://www.opengis.net/wfs" xmlns:gml="http://www.opengis.net/gml" xmlns:t="urn:test">
          <gml:boundedBy><gml:Box><gml:coordinates>0,0 1,1</gml:coordinates></gml:Box></gml:boundedBy>
          <gml:featureMember>
            <t:parcels fid="parcels.7">
              <t:the_geom><gml:Polygon srsName="EPSG:7801"><gml:outerBoundaryIs><gml:LinearRing>
                <gml:coordinates decimal="." cs="," ts=" ">321500,4731400 321600,4731400 321600,4731500 321500,4731400</gml:coordinates>
              </gml:LinearRing></gml:outerBoundaryIs></gml:Polygon></t:the_geom>
              <t:ident>68134.100.7</t:ident>
            </t:parcels>
          </gml:featureMember>
        </wfs:FeatureCollection>
        """;

        private const string Gml32 = """
        <wfs:FeatureCollection xmlns:wfs="http://www.opengis.net/wfs/2.0" xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:t="urn:test">
          <wfs:member>
            <t:roads gml:id="roads.1">
              <gml:name>ignored</gml:name>
              <t:geom><gml:MultiCurve><gml:curveMember><gml:LineString srsDimension="3">
                <gml:posList>42.0 23.0 500 42.1 23.1 510 42.2 23.2 520</gml:posList>
              </gml:LineString></gml:curveMember>
              <gml:curveMember><gml:Curve><gml:segments>
                <gml:LineStringSegment><gml:posList>1 2 3 4</gml:posList></gml:LineStringSegment>
                <gml:LineStringSegment><gml:posList>3 4 5 6</gml:posList></gml:LineStringSegment>
              </gml:segments></gml:Curve></gml:curveMember></gml:MultiCurve></t:geom>
              <t:name>Път 1</t:name>
            </t:roads>
          </wfs:member>
          <wfs:member>
            <t:pts gml:id="pts.1"><t:geom><gml:Point><gml:pos>42.5 23.5</gml:pos></gml:Point></t:geom></t:pts>
          </wfs:member>
        </wfs:FeatureCollection>
        """;

        private static readonly (double, double, double, double) Sofia = (23.0, 42.4, 23.6, 42.9);

        [Fact]
        public void Wms_130_layers_inherit_crs_and_skip_unnamed_groups()
        {
            var c = OgcCapabilitiesParser.Parse(Wms130);
            Assert.Equal(OgcServiceKind.Wms, c.Kind);
            Assert.Equal("1.3.0", c.Version);
            Assert.Equal("Ортофото тест", c.Title);
            Assert.Equal("https://example.org/wms?map=ortho&", c.OperationUrl);
            Assert.Equal(["ortho2023", "cadastre"], c.Layers.Select(l => l.Name));
            Assert.Equal(["EPSG:7801", "EPSG:3857", "EPSG:4326"], c.Layers[0].Crs);
            Assert.Equal("EPSG:3857", OgcCrs.WebMercatorName(c.Layers[1]));
            Assert.Equal("image/png", WmsRequest.ChooseFormat(c.Formats));
        }

        [Fact]
        public void Wms_111_srs_lists_and_google_mercator_alias()
        {
            var c = OgcCapabilitiesParser.Parse(Wms111);
            Assert.Equal("1.1.1", c.Version);
            Assert.Equal("EPSG:900913", OgcCrs.WebMercatorName(c.Layers.Single()));
            var url = WmsRequest.GetMap(c.OperationUrl!, c.Version, "roads", "EPSG:900913", "image/png", 0, 0, 10, 10, 256, 256);
            Assert.Contains("SRS=EPSG%3A900913", url);
            Assert.DoesNotContain("CRS=", url);
        }

        [Fact]
        public void Wfs_200_and_100_capabilities()
        {
            var c = OgcCapabilitiesParser.Parse(Wfs200);
            Assert.Equal(OgcServiceKind.Wfs, c.Kind);
            Assert.Equal("Имоти", c.Title);
            Assert.Equal("https://example.org/wfs", c.OperationUrl);
            Assert.Equal("application/json", WfsRequest.JsonFormat(c.Formats));
            Assert.Equal("urn:ogc:def:crs:EPSG::7801", c.Layers[0].DefaultCrs);
            Assert.Equal(2, c.Layers[0].Crs.Count);

            var old = OgcCapabilitiesParser.Parse(Wfs100);
            Assert.Equal("1.0.0", old.Version);
            Assert.Equal("http://old.example/wfs?", old.OperationUrl);
            Assert.Equal("GEOJSON", WfsRequest.JsonFormat(old.Formats));
            Assert.Equal("EPSG:4326", old.Layers.Single().DefaultCrs);
        }

        [Fact]
        public void Exception_report_becomes_a_readable_error()
        {
            var ex = Assert.Throws<OgcException>(() => OgcCapabilitiesParser.Parse(
                """<ServiceExceptionReport><ServiceException code="LayerNotDefined">No such layer</ServiceException></ServiceExceptionReport>"""));
            Assert.Contains("No such layer", ex.Message);
            Assert.Throws<OgcException>(() => OgcCapabilitiesParser.Parse("<html><body>login</body></html>"));
            Assert.Throws<OgcException>(() => OgcCapabilitiesParser.Parse("not xml"));
        }

        [Theory]
        [InlineData("EPSG:7801", 7801)]
        [InlineData("urn:ogc:def:crs:EPSG::7801", 7801)]
        [InlineData("urn:ogc:def:crs:EPSG:6.9:4326", 4326)]
        [InlineData("http://www.opengis.net/def/crs/EPSG/0/3857", 3857)]
        [InlineData("http://www.opengis.net/gml/srs/epsg.xml#4326", 4326)]
        [InlineData("EPSG:900913", 3857)]
        [InlineData("ESRI:102100", 3857)]
        [InlineData("urn:ogc:def:crs:OGC:1.3:CRS84", OgcCrs.Crs84)]
        public void Crs_names(string name, int epsg)
        {
            Assert.Equal(epsg, OgcCrs.Parse(name));
        }

        [Fact]
        public void Crs_conversions_round_trip()
        {
            foreach (var epsg in new[] { OgcCrs.WebMercator, OgcCrs.Ccs2005, OgcCrs.Wgs84 })
            {
                var (x, y) = OgcCrs.FromLonLat(epsg, 23.3219, 42.6977);
                var (lon, lat) = OgcCrs.ToLonLat(epsg, x, y);
                Assert.Equal(23.3219, lon, 9);
                Assert.Equal(42.6977, lat, 9);
            }

            var (e, n) = OgcCrs.FromLonLat(OgcCrs.Ccs2005, 23.3219, 42.6977);
            var (cx, cy) = Ccs2005.FromGeographic(42.6977, 23.3219);
            Assert.Equal(cy, e, 6); // east first
            Assert.Equal(cx, n, 6);
        }

        [Fact]
        public void Url_keeps_service_parameters_and_replaces_ours()
        {
            Assert.Equal(
                "https://host/ows?map=a.map&SERVICE=WMS&REQUEST=GetCapabilities",
                OgcUrl.Capabilities(OgcUrl.Normalize(" host/ows?map=a.map&service=wfs&request=GetCapabilities&version=1.1.0 "), OgcServiceKind.Wms));
            Assert.Throws<OgcException>(() => OgcUrl.Normalize("ftp://x"));
        }

        [Fact]
        public void GeoJson_features()
        {
            var f = OgcFeatureReader.Read(GeoJson);
            Assert.Equal(3, f.Count);
            Assert.Equal("p.1", f[0].Id);
            Assert.Equal("Т1", f[0].Attributes["name"]);
            Assert.Equal("600.5", f[0].Attributes["h"]);
            Assert.Equal(string.Empty, f[0].Attributes["n"]);
            Assert.Equal((23.32, 42.69), f[0].Geometries[0].Parts[0][0]);
            Assert.Equal(2, f[1].Geometries.Count);
            Assert.Equal(2, f[1].Geometries[0].Parts.Count); // exterior + hole
            Assert.Equal(OgcGeometryType.LineString, f[2].Geometries[0].Type);
            Assert.Equal((3.0, 4.0), f[2].Geometries[0].Parts[0][1]);
        }

        [Fact]
        public void Gml2_polygon_with_attributes()
        {
            var f = OgcFeatureReader.Read(Gml2).Single();
            Assert.Equal("parcels.7", f.Id);
            Assert.Equal("68134.100.7", f.Attributes["ident"]);
            var ring = f.Geometries.Single().Parts.Single();
            Assert.Equal(4, ring.Count);
            Assert.Equal((321600.0, 4731500.0), ring[2]);
        }

        [Fact]
        public void Gml32_multicurve_3d_poslist_and_curve_segments()
        {
            var f = OgcFeatureReader.Read(Gml32);
            Assert.Equal(2, f.Count);
            Assert.Equal("Път 1", f[0].Attributes["name"]);
            Assert.False(f[0].Attributes.ContainsKey("geom"));
            Assert.Equal(2, f[0].Geometries.Count);
            Assert.Equal([(42.0, 23.0), (42.1, 23.1), (42.2, 23.2)], f[0].Geometries[0].Parts[0]);
            Assert.Equal([(1.0, 2.0), (3.0, 4.0), (5.0, 6.0)], f[0].Geometries[1].Parts[0]); // shared vertex once
            Assert.Equal(OgcGeometryType.Point, f[1].Geometries[0].Type);
        }

        [Fact]
        public void Axis_order_is_detected_for_lat_lon_responses()
        {
            var f = OgcFeatureReader.Read(Gml32).Skip(1).ToList(); // Point pos 42.5 23.5 = lat lon
            var ll = OgcFeatureReader.ToLonLat(f, OgcCrs.Wgs84, Sofia);
            Assert.Equal((23.5, 42.5), ll[0].Geometries[0].Parts[0][0]);
        }

        [Fact]
        public void Ccs2005_coordinates_in_either_axis_order()
        {
            var (x, y) = Ccs2005.FromGeographic(42.65, 23.38); // X north, Y east
            var eastFirst = new OgcFeature(null, [new OgcGeometry(OgcGeometryType.Point, [[(y, x)]])], new Dictionary<string, string>());
            var northFirst = new OgcFeature(null, [new OgcGeometry(OgcGeometryType.Point, [[(x, y)]])], new Dictionary<string, string>());
            foreach (var f in new[] { eastFirst, northFirst })
            {
                var (lon, lat) = OgcFeatureReader.ToLonLat([f], OgcCrs.Ccs2005, Sofia)[0].Geometries[0].Parts[0][0];
                Assert.Equal(23.38, lon, 8);
                Assert.Equal(42.65, lat, 8);
            }
        }

        [Fact]
        public void Wfs_candidates_start_with_100_in_the_native_crs()
        {
            var c = OgcCapabilitiesParser.Parse(Wfs200);
            var list = WfsRequest.Candidates(c.OperationUrl!, c.Version, c.Layers[0], "application/json", Sofia, 500);
            Assert.Equal(2, list.Count);
            Assert.Equal(7801, list[0].Epsg);
            Assert.Contains("VERSION=1.0.0", list[0].Url);
            Assert.Contains("TYPENAME=cad%3Aparcels", list[0].Url);
            Assert.Contains("SRSNAME=EPSG%3A7801", list[0].Url);
            Assert.Contains("MAXFEATURES=500", list[0].Url);
            Assert.Contains("OUTPUTFORMAT=application%2Fjson", list[0].Url);

            // Then 2.0.0 in EPSG:4326 (urn: lat/lon bbox with its CRS).
            Assert.Equal(4326, list[1].Epsg);
            Assert.Contains("VERSION=2.0.0", list[1].Url);
            Assert.Contains("TYPENAMES=", list[1].Url);
            Assert.Contains("BBOX=42.4%2C23%2C42.9%2C23.6%2Curn%3Aogc%3Adef%3Acrs%3AEPSG%3A%3A4326", list[1].Url);

            var ex = Assert.Throws<OgcException>(() => WfsRequest.Candidates(c.OperationUrl!, c.Version, c.Layers[1], null, Sofia, 10));
            Assert.Contains("32635", ex.Message);
        }

        [Fact]
        public async Task Client_falls_back_when_the_first_request_fails()
        {
            var (x, y) = Ccs2005.FromGeographic(42.65, 23.38);
            var handler = new FakeHandler(url =>
                url.Contains("GetCapabilities") ? (HttpStatusCode.OK, Wfs200)
                : url.Contains("VERSION=1.0.0") ? (HttpStatusCode.OK, "<ows:ExceptionReport xmlns:ows=\"http://www.opengis.net/ows/1.1\"><ows:Exception><ows:ExceptionText>1.0.0 not supported</ows:ExceptionText></ows:Exception></ows:ExceptionReport>")
                : (HttpStatusCode.OK, """{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[42.65,23.38]},"properties":{}}]}"""));
            var client = new OgcClient(new HttpClient(handler));
            var caps = await client.GetCapabilitiesAsync("example.org/wfs", OgcServiceKind.Wfs);
            var features = await client.GetFeaturesAsync(caps.OperationUrl!, caps.Version, caps.Layers[0], "application/json", Sofia, 100);
            Assert.Equal(3, handler.Urls.Count);
            var (lon, lat) = features.Single().Geometries[0].Parts[0][0];
            Assert.Equal(23.38, lon, 9);
            Assert.Equal(42.65, lat, 9);
            _ = (x, y);
        }

        [Fact]
        public void Wms_crs_choice_prefers_mercator_then_geographic()
        {
            Assert.Equal("EPSG:3857", OgcCrs.WmsCrsName(LayerWithCrs("EPSG:7801", "EPSG:4326", "EPSG:3857")));

            // АГКК INSPIRE CP.CadastralParcel: no Web Mercator
            Assert.Equal("CRS:84", OgcCrs.WmsCrsName(LayerWithCrs("CRS:84", "EPSG:4326", "EPSG:4258", "EPSG:7801", "EPSG:32635")));
            Assert.Equal("EPSG:4258", OgcCrs.WmsCrsName(LayerWithCrs("EPSG:4326", "EPSG:4258")));
            Assert.Null(OgcCrs.WmsCrsName(LayerWithCrs("EPSG:7801", "EPSG:32635")));
        }

        [Theory]
        [InlineData("1.3.0", "EPSG:4326", true)]
        [InlineData("1.3.0", "EPSG:4258", true)]
        [InlineData("1.3.0", "CRS:84", false)]
        [InlineData("1.1.1", "EPSG:4326", false)]
        public void Geographic_wms_tile_box_axis_order(string version, string crs, bool latFirst)
        {
            var (x1, y1) = OgcCrs.FromLonLat(OgcCrs.WebMercator, 23.30, 42.68);
            var (x2, y2) = OgcCrs.FromLonLat(OgcCrs.WebMercator, 23.32, 42.70);
            var url = Uri.UnescapeDataString(WmsRequest.GetMapForMercatorBox("https://x/wms", version, "0", crs, "image/png", x1, y1, x2, y2, 256, 256));
            var bbox = url.Split("BBOX=")[1].Split('&')[0].Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            double[] expected = latFirst ? [42.68, 23.30, 42.70, 23.32] : [23.30, 42.68, 23.32, 42.70];
            for (var i = 0; i < 4; i++)
            {
                Assert.Equal(expected[i], bbox[i], 8);
            }
        }

        [Fact]
        public void Etrs89_feature_type_is_supported()
        {
            var ft = new OgcLayer("Cadastral_Parcel:CP.CadastralParcel", "CP.CadastralParcel", ["urn:ogc:def:crs:EPSG::4258"], "urn:ogc:def:crs:EPSG::4258");
            var list = WfsRequest.Candidates("https://x/WFSServer?", "2.0.0", ft, "GEOJSON", Sofia, 50);
            Assert.Contains("SRSNAME=EPSG%3A4258", list[0].Url);
            Assert.Contains("BBOX=23%2C42.4%2C23.6%2C42.9", list[0].Url); // 1.0.0: lon,lat
            Assert.Contains("BBOX=42.4%2C23%2C42.9%2C23.6%2Curn", list[1].Url); // 2.0.0 urn: lat,lon
            Assert.All(list, c => Assert.Equal(4258, c.Epsg));
        }

        [Fact]
        public async Task Address_without_scheme_falls_back_to_http()
        {
            var handler = new RefusingHttps(Wms130);
            var caps = await new OgcClient(new HttpClient(handler)).GetCapabilitiesAsync("192.168.1.5:8085/wms", OgcServiceKind.Wms);
            Assert.Equal("Ортофото тест", caps.Title);
            Assert.Equal(["https://192.168.1.5:8085/wms?SERVICE=WMS&REQUEST=GetCapabilities", "http://192.168.1.5:8085/wms?SERVICE=WMS&REQUEST=GetCapabilities"], handler.Urls);

            // An explicit https:// is not silently downgraded.
            await Assert.ThrowsAsync<OgcException>(() => new OgcClient(new HttpClient(new RefusingHttps(Wms130)))
                .GetCapabilitiesAsync("https://192.168.1.5:8085/wms", OgcServiceKind.Wms));
        }

        [Fact]
        public async Task Client_reports_http_errors_and_wrong_service_kind()
        {
            var client = new OgcClient(new HttpClient(new FakeHandler(_ => (HttpStatusCode.Unauthorized, string.Empty))));
            var ex = await Assert.ThrowsAsync<OgcException>(() => client.GetCapabilitiesAsync("https://x/wms", OgcServiceKind.Wms));
            Assert.Contains("401", ex.Message);

            var wrong = new OgcClient(new HttpClient(new FakeHandler(_ => (HttpStatusCode.OK, Wfs200))));
            await Assert.ThrowsAsync<OgcException>(() => wrong.GetCapabilitiesAsync("https://x/wms", OgcServiceKind.Wms));
        }

        /// <summary>A WMS layer that offers these coordinate systems.</summary>
        /// <param name="crs">The CRS names, e.g. "EPSG:3857".</param>
        /// <returns>The layer.</returns>
        private static OgcLayer LayerWithCrs(params string[] crs)
        {
            return new("0", "t", crs, null);
        }

        private sealed class FakeHandler(Func<string, (HttpStatusCode, string)> respond) : HttpMessageHandler
        {
            public List<string> Urls { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Urls.Add(request.RequestUri!.ToString());
                var (code, body) = respond(request.RequestUri!.ToString());
                return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
            }
        }

        private sealed class RefusingHttps(string body) : HttpMessageHandler
        {
            public List<string> Urls { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Urls.Add(request.RequestUri!.ToString());
                if (request.RequestUri!.Scheme == "https")
                {
                    throw new HttpRequestException("Connection refused");
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
            }
        }
    }
}
