#!/usr/bin/env python3
"""Test WMS 1.3.0 / WFS 2.0.0 server for GeoMap. Standard library only.

The same test features (parcels, a road and survey marks around --center) are served twice:
  * WMS: rendered into transparent PNG tiles (EPSG:3857), red parcels, blue road, black marks;
  * WFS: as vectors. Parcels are stored in EPSG:7801 (CCS2005), the rest in EPSG:4326, like real services.
If the app draws the WFS outlines exactly on top of the WMS image, projection and axis order are right.

  python3 tools/ogc-sim/ogc_server.py [--port 8085] [--center 42.6975,23.3225] [--no-json]

WMS:  http://<laptop>:8085/wms      WFS:  http://<laptop>:8085/wfs
"""
import argparse
import json
import math
import struct
import urllib.parse
import zlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

# ---------------------------------------------------------------- CCS2005 (EPSG:7801), Lambert Conformal Conic 2SP

A = 6378137.0
F = 1 / 298.257222101
E = math.sqrt(2 * F - F * F)
LAT0, LON0, LAT1, LAT2 = map(math.radians, (42.667875683333333, 25.5, 42.0, 43.333333333333333))
FE, FN = 500000.0, 4725824.3591


def _m(phi):
    return math.cos(phi) / math.sqrt(1 - (E * math.sin(phi)) ** 2)


def _t(phi):
    s = E * math.sin(phi)
    return math.tan(math.pi / 4 - phi / 2) / ((1 - s) / (1 + s)) ** (E / 2)


N_ = (math.log(_m(LAT1)) - math.log(_m(LAT2))) / (math.log(_t(LAT1)) - math.log(_t(LAT2)))
F_ = _m(LAT1) / (N_ * _t(LAT1) ** N_)
R0 = A * F_ * _t(LAT0) ** N_


def ccs_forward(lat, lon):
    """lat, lon degrees -> (X north, Y east)."""
    r = A * F_ * _t(math.radians(lat)) ** N_
    theta = N_ * (math.radians(lon) - LON0)
    return FN + R0 - r * math.cos(theta), FE + r * math.sin(theta)


def ccs_inverse(x, y):
    dx, dy = y - FE, R0 - (x - FN)
    r = math.copysign(math.hypot(dx, dy), N_)
    t = (r / (A * F_)) ** (1 / N_)
    theta = math.atan2(dx, dy)
    phi = math.pi / 2 - 2 * math.atan(t)
    for _ in range(10):
        s = E * math.sin(phi)
        phi = math.pi / 2 - 2 * math.atan(t * ((1 - s) / (1 + s)) ** (E / 2))
    return math.degrees(phi), math.degrees(theta / N_ + LON0)


def merc(lat, lon):
    return math.radians(lon) * 6378137.0, math.log(math.tan(math.pi / 4 + math.radians(lat) / 2)) * 6378137.0


# ---------------------------------------------------------------- test features (lat, lon)


def make_features(clat, clon):
    m_lat = 1 / 111320.0
    m_lon = 1 / (111320.0 * math.cos(math.radians(clat)))

    def at(n, e):  # metres north / east of the centre
        return clat + n * m_lat, clon + e * m_lon

    parcels = []
    for i, (n0, e0) in enumerate([(-80, -120), (-80, -40), (20, -120)]):
        ring = [at(n0, e0), at(n0, e0 + 70), at(n0 + 60, e0 + 70), at(n0 + 60, e0), at(n0, e0)]
        parcels.append({"id": f"parcels.{i + 1}", "geom": ("Polygon", [ring]),
                        "props": {"ident": f"68134.4081.{101 + i}", "name": f"Имот {i + 1}", "use": "урбанизирана"}})
    road = {"id": "objects.1", "geom": ("LineString", [at(-100, 60), at(0, 40), at(60, 120), at(140, 130)]),
            "props": {"name": "Път тест", "kind": "път", "width_m": "7.5"}}
    marks = [{"id": f"objects.{i + 2}", "geom": ("Point", at(n, e)),
              "props": {"name": f"ОТ-{i + 1}", "kind": "репер", "h": f"{550 + i:.3f}"}}
             for i, (n, e) in enumerate([(0, 0), (90, -60), (-60, 150)])]
    return {"test:parcels": (parcels, 7801), "test:objects": ([road] + marks, 4326)}


# ---------------------------------------------------------------- output


def coords_in(lat, lon, epsg, version):
    """The coordinate pair in the requested CRS and the axis order the request implies."""
    if epsg == 7801:
        x, y = ccs_forward(lat, lon)
        return (y, x) if version == "1.0.0" else (x, y)  # 2.0.0 urn: north, east
    if epsg == 3857:
        return merc(lat, lon)
    return (lon, lat) if version == "1.0.0" else (lat, lon)  # 2.0.0 urn EPSG:4326: lat, lon


def geom_coords(geom, epsg, version):
    kind, c = geom
    if kind == "Point":
        return kind, coords_in(*c, epsg, version)
    if kind == "LineString":
        return kind, [coords_in(*p, epsg, version) for p in c]
    return kind, [[coords_in(*p, epsg, version) for p in ring] for ring in c]


def geojson(features, epsg, version):
    out = []
    for f in features:
        kind, c = geom_coords(f["geom"], epsg, version)
        out.append({"type": "Feature", "id": f["id"], "geometry": {"type": kind, "coordinates": c}, "properties": f["props"]})
    return json.dumps({"type": "FeatureCollection", "features": out}, ensure_ascii=False).encode()


def gml(features, typename, epsg, version):
    two = version != "1.0.0"
    ns_gml = "http://www.opengis.net/gml/3.2" if two else "http://www.opengis.net/gml"
    ns_wfs = "http://www.opengis.net/wfs/2.0" if two else "http://www.opengis.net/wfs"
    local = typename.split(":")[1]
    srs = f"urn:ogc:def:crs:EPSG::{epsg}" if two else f"EPSG:{epsg}"

    def pos(pts):
        if two:
            return "<gml:posList>" + " ".join(f"{a:.8f} {b:.8f}" for a, b in pts) + "</gml:posList>"
        return "<gml:coordinates>" + " ".join(f"{a:.8f},{b:.8f}" for a, b in pts) + "</gml:coordinates>"

    parts = [f'<wfs:FeatureCollection xmlns:wfs="{ns_wfs}" xmlns:gml="{ns_gml}" xmlns:test="urn:geomap:test">']
    for f in features:
        kind, c = geom_coords(f["geom"], epsg, version)
        if kind == "Point":
            g = f'<gml:Point srsName="{srs}">' + (f"<gml:pos>{c[0]:.8f} {c[1]:.8f}</gml:pos>" if two else pos([c])) + "</gml:Point>"
        elif kind == "LineString":
            g = f'<gml:LineString srsName="{srs}">{pos(c)}</gml:LineString>'
        else:
            ext, inner = ("exterior", "LinearRing") if two else ("outerBoundaryIs", "LinearRing")
            g = f'<gml:Polygon srsName="{srs}"><gml:{ext}><gml:{inner}>{pos(c[0])}</gml:{inner}></gml:{ext}></gml:Polygon>'
        idattr = f'gml:id="{f["id"]}"' if two else f'fid="{f["id"]}"'
        props = "".join(f"<test:{k}>{v}</test:{k}>" for k, v in f["props"].items())
        member = "wfs:member" if two else "gml:featureMember"
        parts.append(f"<{member}><test:{local} {idattr}><test:geom>{g}</test:geom>{props}</test:{local}></{member}>")
    parts.append("</wfs:FeatureCollection>")
    return "".join(parts).encode()


def png(width, height, rgba):
    raw = b"".join(b"\x00" + bytes(rgba[y * width * 4:(y + 1) * width * 4]) for y in range(height))

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))


def render(features, bbox, width, height):
    """Tile in EPSG:3857: filled parcels, the road and the marks."""
    minx, miny, maxx, maxy = bbox
    px = bytearray(width * height * 4)
    sx, sy = width / (maxx - minx), height / (maxy - miny)

    def to_px(lat, lon):
        x, y = merc(lat, lon)
        return (x - minx) * sx, (maxy - y) * sy

    def put(x, y, c):
        if 0 <= x < width and 0 <= y < height:
            i = (y * width + x) * 4
            a = c[3] / 255
            for k in range(3):
                px[i + k] = int(px[i + k] * (1 - a) + c[k] * a) if px[i + 3] else c[k]
            px[i + 3] = max(px[i + 3], c[3])

    def line(p, q, c, w=2):
        steps = int(max(abs(q[0] - p[0]), abs(q[1] - p[1]))) + 1
        for s in range(steps + 1):
            t = s / steps
            x, y = p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t
            for dx in range(-w // 2, w - w // 2):
                for dy in range(-w // 2, w - w // 2):
                    put(int(x) + dx, int(y) + dy, c)

    for f in features["test:parcels"][0]:
        ring = [to_px(*p) for p in f["geom"][1][0]]
        ys = [p[1] for p in ring]
        for y in range(max(0, int(min(ys))), min(height, int(max(ys)) + 1)):  # scanline fill
            xs = []
            for (x1, y1), (x2, y2) in zip(ring, ring[1:]):
                if (y1 <= y < y2) or (y2 <= y < y1):
                    xs.append(x1 + (y - y1) * (x2 - x1) / (y2 - y1))
            xs.sort()
            for a, b in zip(xs[::2], xs[1::2]):
                for x in range(max(0, int(a)), min(width, int(b) + 1)):
                    put(x, y, (229, 57, 53, 70))
        for p, q in zip(ring, ring[1:]):
            line(p, q, (198, 40, 40, 255), 3)
    for f in features["test:objects"][0]:
        kind, c = f["geom"]
        if kind == "LineString":
            pts = [to_px(*p) for p in c]
            for p, q in zip(pts, pts[1:]):
                line(p, q, (25, 118, 210, 255), 4)
        else:
            cx, cy = to_px(*c)
            for y in range(int(cy) - 7, int(cy) + 8):
                for x in range(int(cx) - 7, int(cx) + 8):
                    d = math.hypot(x - cx, y - cy)
                    if d <= 7:
                        put(x, y, (0, 0, 0, 255) if d > 4.5 else (255, 235, 59, 255))
    return png(width, height, px)


# ---------------------------------------------------------------- capabilities


def wms_caps(base):
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<WMS_Capabilities version="1.3.0" xmlns="http://www.opengis.net/wms" xmlns:xlink="http://www.w3.org/1999/xlink">
  <Service><Name>WMS</Name><Title>GeoMap тестов WMS</Title></Service>
  <Capability>
    <Request>
      <GetCapabilities><Format>text/xml</Format><DCPType><HTTP><Get><OnlineResource xlink:href="{base}/wms?"/></Get></HTTP></DCPType></GetCapabilities>
      <GetMap><Format>image/png</Format><DCPType><HTTP><Get><OnlineResource xlink:href="{base}/wms?"/></Get></HTTP></DCPType></GetMap>
    </Request>
    <Exception><Format>XML</Format></Exception>
    <Layer><Title>Тест</Title>
      <Layer queryable="0"><Name>test</Name><Title>Тестови имоти и път</Title><CRS>EPSG:7801</CRS><CRS>EPSG:3857</CRS><CRS>EPSG:4326</CRS></Layer>
      <Layer queryable="0"><Name>only7801</Name><Title>Слой само в КС2005</Title><CRS>EPSG:7801</CRS></Layer>
    </Layer>
  </Capability>
</WMS_Capabilities>""".encode()


def wfs_caps(base, json_ok):
    fmts = "<ows:Value>application/gml+xml; version=3.2</ows:Value>" + ("<ows:Value>application/json</ows:Value>" if json_ok else "")
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<wfs:WFS_Capabilities version="2.0.0" xmlns:wfs="http://www.opengis.net/wfs/2.0" xmlns:ows="http://www.opengis.net/ows/1.1" xmlns:xlink="http://www.w3.org/1999/xlink">
  <ows:ServiceIdentification><ows:Title>GeoMap тестов WFS</ows:Title></ows:ServiceIdentification>
  <ows:OperationsMetadata>
    <ows:Operation name="GetFeature">
      <ows:DCP><ows:HTTP><ows:Get xlink:href="{base}/wfs"/></ows:HTTP></ows:DCP>
      <ows:Parameter name="outputFormat"><ows:AllowedValues>{fmts}</ows:AllowedValues></ows:Parameter>
    </ows:Operation>
  </ows:OperationsMetadata>
  <wfs:FeatureTypeList>
    <wfs:FeatureType><wfs:Name>test:parcels</wfs:Name><wfs:Title>Поземлени имоти (КС2005)</wfs:Title>
      <wfs:DefaultCRS>urn:ogc:def:crs:EPSG::7801</wfs:DefaultCRS><wfs:OtherCRS>urn:ogc:def:crs:EPSG::4326</wfs:OtherCRS></wfs:FeatureType>
    <wfs:FeatureType><wfs:Name>test:objects</wfs:Name><wfs:Title>Път и репери (WGS84)</wfs:Title>
      <wfs:DefaultCRS>urn:ogc:def:crs:EPSG::4326</wfs:DefaultCRS></wfs:FeatureType>
  </wfs:FeatureTypeList>
</wfs:WFS_Capabilities>""".encode()


def exception(text, version="1.3.0"):
    return f'<?xml version="1.0"?><ServiceExceptionReport version="{version}"><ServiceException>{text}</ServiceException></ServiceExceptionReport>'.encode()


# ---------------------------------------------------------------- HTTP


class Handler(BaseHTTPRequestHandler):
    features = {}
    json_ok = True
    stats = {"GetMap": 0}

    def log_message(self, fmt, *args):
        line = fmt % args
        if "GetMap" in line:
            Handler.stats["GetMap"] += 1
            if Handler.stats["GetMap"] % 25 != 1:
                return
            line += f"  (GetMap #{Handler.stats['GetMap']})"
        print(f"{self.client_address[0]} {urllib.parse.unquote(line)[:220]}", flush=True)

    def send(self, body, ctype, code=200):
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        url = urllib.parse.urlsplit(self.path)
        q = {k.upper(): v for k, v in urllib.parse.parse_qsl(url.query, keep_blank_values=True)}
        host = self.headers.get("Host", f"localhost:{self.server.server_port}")
        base = f"http://{host}"
        request = q.get("REQUEST", "").lower()
        path = url.path.rstrip("/")

        if path == "/wms":
            if request == "getcapabilities":
                return self.send(wms_caps(base), "text/xml; charset=utf-8")
            if request == "getmap":
                crs = q.get("CRS") or q.get("SRS", "")
                if crs.upper() != "EPSG:3857":
                    return self.send(exception(f"CRS {crs} is not supported by this test server"), "application/vnd.ogc.se_xml")
                if q.get("LAYERS") != "test":
                    return self.send(exception(f"LayerNotDefined: {q.get('LAYERS')}"), "application/vnd.ogc.se_xml")
                bbox = [float(v) for v in q["BBOX"].split(",")]
                w, h = int(q.get("WIDTH", 256)), int(q.get("HEIGHT", 256))
                return self.send(render(Handler.features, bbox, w, h), "image/png")
            return self.send(exception("Unknown request"), "application/vnd.ogc.se_xml")

        if path == "/wfs":
            if request == "getcapabilities":
                return self.send(wfs_caps(base, Handler.json_ok), "text/xml; charset=utf-8")
            if request == "getfeature":
                version = q.get("VERSION", "2.0.0")
                name = q.get("TYPENAMES") or q.get("TYPENAME", "")
                if name not in Handler.features:
                    return self.send(exception(f"Unknown type {name}", version), "text/xml")
                srs = q.get("SRSNAME", "")
                code = int("".join(ch for ch in srs.rsplit(":", 1)[-1] if ch.isdigit()) or Handler.features[name][1])
                if code not in (7801, 4326, 3857):
                    return self.send(exception(f"SRS {srs} not supported", version), "text/xml")
                feats = Handler.features[name][0]
                fmt = q.get("OUTPUTFORMAT", "")
                if "json" in fmt.lower():
                    if not Handler.json_ok:
                        return self.send(exception(f"Output format {fmt} not supported", version), "text/xml")
                    return self.send(geojson(feats, code, version), "application/json; charset=utf-8")
                return self.send(gml(feats, name, code, version), "text/xml; charset=utf-8")
            return self.send(exception("Unknown request", "2.0.0"), "text/xml")

        self.send(b"GeoMap test OGC server: /wms and /wfs\n", "text/plain", 404)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--port", type=int, default=8085)
    ap.add_argument("--center", default="42.6975,23.3225", help="lat,lon of the test features")
    ap.add_argument("--no-json", action="store_true", help="WFS offers GML only")
    a = ap.parse_args()
    lat, lon = map(float, a.center.split(","))
    Handler.features = make_features(lat, lon)
    Handler.json_ok = not a.no_json
    print(f"GeoMap OGC test server on port {a.port}: /wms, /wfs; features around {lat}, {lon}"
          f"{'; GML only' if a.no_json else ''}", flush=True)
    ThreadingHTTPServer(("0.0.0.0", a.port), Handler).serve_forever()


if __name__ == "__main__":
    main()
