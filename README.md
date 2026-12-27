# GeoMap

<a href="README.bg.md"><img src="https://img.shields.io/badge/%D0%91%D1%8A%D0%BB%D0%B3%D0%B0%D1%80%D1%81%D0%BA%D0%B8-6b7685?style=for-the-badge" alt="Български" /></a>
<a href="README.md"><img src="https://img.shields.io/badge/English-2b7de9?style=for-the-badge" alt="English" /></a>

[![Build](https://github.com/Nanich87/geomap-android/actions/workflows/build.yml/badge.svg)](https://github.com/Nanich87/geomap-android/actions/workflows/build.yml)

An Android app for land surveyors and GIS specialists: measure and collect geographic data with an external GNSS receiver (u-blox, Unicore), with RTK corrections over NTRIP and coordinates in CCS2005, the Bulgarian national projected system (EPSG:7801).

**[Download the latest APK](https://github.com/Nanich87/geomap-android/releases/latest)** (Android 8.0 or newer)

It is written in .NET 11 MAUI, for Android only so far. The map uses [Mapsui](https://mapsui.com).

> Projects and coordinates are in CCS2005, so the app is meant for work in Bulgaria. A site calibration adds a local system on top of it.

## Screenshots

| Map | Stakeout | Satellites |
| :---: | :---: | :---: |
| <img src="docs/images/screenshot-en-map.png" alt="A measured polygon on the map with RTK Fixed" width="250" /> | <img src="docs/images/screenshot-en-stake.png" alt="Staking out a point" width="250" /> | <img src="docs/images/screenshot-en-sky.png" alt="Satellites and signal strength" width="250" /> |

The screenshots use data from the receiver simulator. Map: © OpenStreetMap contributors.

## Features

The interface is in English and Bulgarian and follows the phone's language (English for every other language).

### Receivers and corrections

- **Bluetooth:** a list of the paired devices, connected over SPP. If the secure socket is refused (HC-05 and similar modules), the insecure one is tried.
- **USB cable (OTG):** CDC-ACM, PL2303, CP210x, CH34x and FTDI.
- **Network (Wi-Fi) over TCP:** enter an address and port, for example `192.168.1.10:9000`; the last address is remembered. The app is the client, and the NTRIP corrections go back over the same connection.
- **The phone's own GPS:** without RTK, accurate to metres. For finding your way, not for measuring.
- **NMEA:** GGA, RMC, GSA, GSV (with the NMEA 4.10 signal ID), GST and HDT. Binary data in the stream (UBX, RTCM) is skipped. There is an NMEA log for diagnostics.
- **NTRIP client (1.0 and 2.0):** a list of mountpoints sorted by distance, GGA for network (VRS) mountpoints, reconnection after a drop, and automatic connection together with the receiver. Shows the data rate, the RTCM message types, the base (from 1005/1006) and the baseline length. The password is kept in the Android Keystore.
- **Runs in the background** (foreground service): the receiver stays connected with the screen off.

### Position and status

- **Status panel:** fix type (Autonomous / DGPS / RTK Float / RTK Fixed), satellites, DOP, accuracy from GST and age of the corrections.
- **Satellites (sky view):** tap the satellites in the status panel or the icon in "Receiver". Shows their direction and elevation (north up), the signal of each one, which are used in the solution, and DOP. GPS, GLONASS, Galileo and BeiDou each have their own colour and letter (G, R, E, C).
- **Compass:** azimuth from true and from magnetic north and the grid bearing in CCS2005, in gons and degrees. For orientation only.
- **Coordinates in CCS2005** (X north, Y east), checked against PROJ.
- **Heights from a geoid model:** load a grid (ISG, GTX or ESRI ASCII) and heights become the ellipsoidal height minus the model's value. No model is included; without one, the receiver's own heights are used.

### Measuring

- **Projects in GeoPackage** (EPSG:7801). Points are averaged over epochs, with a filter by fix type and accuracy, and an antenna height.
- **Lines and polygons:** the vertices are measured points of the project. Every new point becomes a vertex, and an existing one is added by tapping it on the map. You can undo, and save with a name and code. Shows length, area (m² and decares) and perimeter, in the local system when a calibration is in use, and warns about a self-intersecting polygon. They are stored in the GeoPackage as `lines` (LINESTRING Z) and `polygons` (POLYGON Z), which QGIS opens directly. A point that is a vertex cannot be deleted.
- **Site calibration:** Helmert, affine or translation in plan; an offset or an inclined plane for heights; residuals for each point and warnings.
- **Control measurement** ("Projects" → "Check", or from a point's row in "Data"): a known point is measured again, and ΔX, ΔY, ΔS and ΔH are compared with a tolerance. If the receiver is within 10 m of a project point, that point is suggested. The results are kept in the project (table `geomap_checks`). "Report" shares them as a printable page (HTML) or a table (CSV).
- **Source of the corrections:** every measured point and control measurement keeps the age, base station, NTRIP mountpoint and distance to the base. The mountpoint and distance are known only when the corrections pass through the phone.
- **GPX tracks:** the position every second, every 5 m or every 10 m, to a GPX 1.1 file. A track survives if the app is closed while recording.

### Stakeout

- **Points:** from the project or by typed coordinates (in the local system if there is a calibration).
- **Lines and polygon boundaries:** distance from the line, side, station and remaining length. A station and offset can be staked out as a point, and "Next station" moves on by a step.
- Shows distance, forward/back and left/right, ΔX/ΔY, azimuth in gons and cut/fill, and vibrates when you are within the tolerance.
- The heading comes from two antennas (HDT), from the direction of travel or from the phone's compass.

### Map and layers

- The current position is coloured by fix type, with a "follow" mode. The map reopens where you left it.
- **Measuring on the map** (the ruler button):
  - **Length:** a polyline with the total, the last segment, the azimuth in gons and a label on each segment. When both ends have a height (a project point or the receiver's position), it adds ΔH, slope in % and slope distance.
  - **Area:** m² and decares, and perimeter; warns when the sides cross.
  - **Angle:** backsight, station, foresight. Shows the clockwise angle in gons and degrees (like a total station) and the inner angle up to 180°.
  - A vertex is a tapped place, a project point (snaps within about 28 px) or the current position. With a calibration, everything is computed in the local system.
- **Base maps:** OpenStreetMap, the orthophoto of the Bulgarian Ministry of Agriculture and Food (the latest one, Bulgaria only, up to zoom 20), topographic (OpenTopoMap) or none.
- **WMS and WFS services:** enter the address (http or https, with or without the GetCapabilities parameters) and choose a layer. Layers can be shown, hidden, reordered and given an opacity.
  - WMS is loaded in tiles: in EPSG:3857 if the service offers it, otherwise in CRS:84, EPSG:4258 or 4326 (from zoom 10 the difference is under 0.2 px). EPSG:7801 is not used for WMS because it is rotated relative to the map.
  - WFS is loaded for the visible area above about zoom 14, up to 1000 features. Supports GeoJSON and GML 2/3, EPSG:7801, 4258, 4326 and 3857, and both axis orders. Tapping a feature shows its attributes and its computed area and perimeter (or length) in CCS2005, and lets you stake out the point or the nearest vertex.
  - Services with a password and WMTS are not supported yet. With tiled WMS, labels may repeat at the border between two tiles.
  - Tested with the INSPIRE cadastral parcel services of the Bulgarian cadastre agency (AGKK; catalogue: inspireportal.egov.bg):
    - WMS: `https://inspire.cadastre.bg/arcgis/services/Cadastral_Parcel/MapServer/WMSServer`
    - WFS: `https://inspire.cadastre.bg/arcgis/services/Cadastral_Parcel/MapServer/WFSServer` (EPSG:4258, GeoJSON)

    The areas computed in the app match the cadastre's `areaValue` to within rounding.
- **Offline maps:** import a raster MBTiles file (for example made in QGIS), or download the visible area of a WMS layer.

### Data in and out

- **Project data:** a list of the points, lines and polygons, where you can stake out, rename and delete (with confirmation).
- **Import** of points from CSV and TXT ("Projects" → "Import"): name, X, Y, H and code, in CCS2005 or in the local system when a calibration is in use. The separator, decimal mark, encoding (UTF-8, Windows-1251) and columns are detected, and the columns can be changed after a preview. Names already in use are skipped or imported under a new name.
- **Export:** CSV and TXT (name X Y H code) for points; DXF R12 (POLYLINE), GeoJSON and KML with points, lines and polygons. With a calibration you can choose the local system or CCS2005.

## Setting up the receiver

- Pair the Bluetooth module in the Android settings before opening the app.
- UART speed to the Bluetooth module: **115200 baud** or more. RTCM corrections and NMEA at 5–10 Hz do not fit into 9600.
- The input of the port that goes to the Bluetooth module must accept **RTCM3**, so that the NTRIP corrections arrive.
- NMEA **GGA, RMC and GST** are needed (GST gives the accuracy), and **GSA and GSV** are recommended. The **"Set up"** button in "Receiver" turns them on without u-center or UPrecise:
  - The type is recognised by the Bluetooth device name (F9P, M8, UM98x) and can be changed.
  - Rate: 1 Hz for recording points, 5 Hz for stakeout (M8: up to 5 Hz).
  - "Save" keeps the settings in the receiver's memory; "Until power-off only" keeps them until it loses power.
  - **u-blox F9** (UBX-CFG-VALSET): the rate, GGA/RMC/GST every epoch, GSA/GSV once a second, no GLL/VTG/ZDA, and **NMEA High Precision Mode** (height in mm, coordinates with 7 decimals). The outputs are set on all ports, because the Bluetooth module is wired to a different port on different boards; on the C099-F9P it is not UART1. If Flash is refused, the settings go to the battery-backed memory (BBR).
  - **u-blox M8** (UBX-CFG-MSG for the current port, CFG-RATE, CFG-CFG).
  - **Unicore UM980/UM982**: `GPGGA/GPRMC/GPGST <period>`, `GPGSA 1`, `GPGSV 1`, `GPHDT` (only with two antennas) and `SAVECONFIG`.
  - The baud rate of the ports is not changed.
- Below the buttons you can see how many sentences of each type arrive per second and whether GST is missing.

## Notes on the coordinates

- CCS2005 is based on BGS2005, a realisation of ETRS89. With RTK corrections from a network in ETRS89, the receiver's coordinates are already in BGS2005 and no transformation is needed.
- With an autonomous solution the position is in WGS84. The difference from ETRS89 in Bulgaria is about 0.8 m, which is within the autonomous accuracy.
- Without a loaded geoid model, the height is above mean sea level by the model inside the receiver. Normal heights in BGS2005 need a suitable quasigeoid grid.

## Building

You need:

- the .NET 11 SDK and `dotnet workload install maui-android`
- JDK 21 and the Android SDK (API 37)
- a device with Android 8.0 (API 26) or newer; the emulator has no Bluetooth

```bash
dotnet test tests/GeoMap.Core.Tests
dotnet test tests/GeoMap.Presentation.Tests
dotnet build src/GeoMap.App -f net11.0-android
# install and start on a connected phone (USB debugging):
dotnet build src/GeoMap.App -f net11.0-android -t:Run
```

A signed APK is published in GitHub Releases for a tag such as `v1.2.3`: see [docs/release.md](docs/release.md) (in Bulgarian).

## Project structure

```
GeoMap.slnx
src/
  GeoMap.Core/          plain .NET, no UI: NMEA, receiver state, projections
    Gnss/               NMEA parser, stream splitting, GnssReceiver, GnssSnapshot
    Coordinates/        Lambert 2SP, CCS2005 (EPSG:7801)
    Ogc/                WMS/WFS: GetCapabilities, GetFeature, GeoJSON and GML, axes and projections
  GeoMap.Data/          GeoPackage projects and MBTiles (SQLite)
  GeoMap.Presentation/  view models and the app's services, without MAUI (net11.0)
    Services/           GnssService, NtripService, projects, layers; interfaces to the platform
    ViewModels/         MVVM (CommunityToolkit.Mvvm)
  GeoMap.App/           the MAUI app (net11.0-android)
    Services/           MAUI implementations of the interfaces: dialogs, settings, sharing
    Views/              Map, Receiver and the other pages
    Platforms/Android/  Bluetooth SPP, permissions, MainActivity
tests/
  GeoMap.Core.Tests/    xUnit tests of NMEA and the projections
  GeoMap.Presentation.Tests/  tests of the services and view models with a fake platform
tools/
  nmea-sim/             GNSS receiver simulator over Bluetooth SPP (Linux, BlueZ)
  ntrip-sim/            test NTRIP caster
  ogc-sim/              test WMS/WFS server
  GeoMap.Analyzers/     style checks (GM0001-GM0008, see docs/code-style.md)
docs/
  code-style.md         code formatting rules (in Bulgarian)
```

The logic is in `GeoMap.Core`, `GeoMap.Data` and `GeoMap.Presentation` and does not depend on MAUI, so it can be tested on a computer and used with another UI (for example Windows, or Avalonia for Linux). `GeoMap.Presentation` reaches the platform only through small interfaces (`IDialogService`, `ISettings`, `IUiThread` and so on), which `GeoMap.App` implements with MAUI.

The texts are in `src/GeoMap.Presentation/Resources/Strings*.resx` and `src/GeoMap.Core/Resources/CoreStrings*.resx`.

## Testing without hardware

### Receiver simulator

`tools/nmea-sim/nmea_sim.py` turns a Linux laptop into a Bluetooth GNSS receiver. It offers SPP and sends GGA, RMC, GSA, GSV and GST. The solution goes Autonomous → RTK Float → RTK Fixed.

```bash
rfkill unblock bluetooth                   # if Bluetooth is blocked
python3 tools/nmea-sim/nmea_sim.py --walk  # walks a 50 m circle in Sofia
python3 tools/nmea-sim/nmea_sim.py --fix fixed --rate 5 --lat 43.2141 --lon 27.9147
python3 tools/nmea-sim/nmea_sim.py --fix rtcm   # the solution follows the RTCM corrections from the phone
```

Pair the phone with the laptop and choose the laptop in "Receiver". While the simulator runs, the adapter is discoverable and accepts pairing without confirmation. Stopping it (Ctrl+C) turns discoverability off. It needs `python3-dbus` and `python3-gi`.

With `--fix rtcm` the simulator behaves like an RTK receiver. It is autonomous without corrections, goes to Float once it gets valid RTCM3 frames, to Fixed after 10 s, and back to autonomous 5 s after they stop. It checks the CRC of every frame and prints the message types.

### Test NTRIP caster

`tools/ntrip-sim/ntrip_caster.py` is a minimal NTRIP caster (1.0 and 2.0) for tests on the local network. It has two mountpoints:

- `SOFIA_TEST`: a single base near Sofia.
- `VRS_TEST`: a network mountpoint. It waits for a GGA and sends a virtual base 0.5 km from the position.

The frames have valid framing and CRC, but the observations in them are filler. They test the connection and are not for a real receiver.

```bash
python3 tools/ntrip-sim/ntrip_caster.py        # port 2101, user test, password test
```

In "Receiver" → "NTRIP" enter the laptop's IP address, port 2101 and `test` / `test`, then press "List".

### Test WMS/WFS server

`tools/ogc-sim/ogc_server.py` (Python standard library only) returns the same test features near the centre of Sofia twice:

- as a WMS image: red parcels, a blue road, yellow benchmarks;
- as WFS vectors: the parcels in EPSG:7801, the road and benchmarks in EPSG:4326.

If the WFS outlines lie exactly on the WMS image, the projections and the axis order are right.

```bash
python3 tools/ogc-sim/ogc_server.py            # port 8085; --no-json: WFS with GML only; --center lat,lon
```

In "Base map and layers" add `<laptop IP>:8085/wms` and `<laptop IP>:8085/wfs`.

## Next steps

1. WMS/WFS with a user name and password, WMTS, a legend and GetFeatureInfo for WMS.
2. Attributes from a template (a list of codes with fields for each code).
3. NTRIP over TLS (port 443).

## License

The code is under the [MIT](LICENSE) license. The third-party resources below have their own licenses.

### Third-party resources

- The icons are from [Font Awesome Free](https://fontawesome.com) 6.7.2 (Fonticons, Inc.): the font `fa-solid-900.ttf` is under SIL OFL 1.1 and the icons under CC BY 4.0. The full text is in `src/GeoMap.App/Resources/Fonts/FontAwesome-LICENSE.txt`.
- The map is © OpenStreetMap contributors (ODbL).
- Orthophoto: © Bulgarian Ministry of Agriculture and Food. According to the metadata in the INSPIRE portal, "No conditions apply to use". The tiles are served by `bg-imagery.openstreetmap.org` (OpenStreetMap Foundation) for OSM mappers, so the OSM tile rules apply: a real User-Agent, caching and no bulk downloads. That is why this base map cannot be downloaded by area. For heavy or commercial use, the ministry's WMS service or your own server is a better choice.
- Topographic map: © OpenTopoMap (CC-BY-SA), data © OpenStreetMap and SRTM.
