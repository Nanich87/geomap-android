#!/usr/bin/env python3
"""
GNSS receiver simulator over Bluetooth SPP (Linux, BlueZ).

The laptop shows up as a Serial Port Profile device. When a phone connects, it streams NMEA
(GGA, RMC, GSA, GSV, GST) as a u-blox/Unicore receiver would, and checks the RTCM 3 corrections
the phone's NTRIP client sends back (frames, CRC, message types).

The fix goes Autonomous -> RTK Float -> RTK Fixed, unless --fix is given. With --fix rtcm it behaves like
a real RTK rover: autonomous until valid RTCM arrives, float for the first 10 s of corrections, then fixed;
back to autonomous 5 s after the corrections stop. The correction age in GGA is the real one.

Usage:
    python3 nmea_sim.py                     # static point in Sofia, 1 Hz
    python3 nmea_sim.py --walk --rate 5     # walk a 50 m circle at 5 Hz
    python3 nmea_sim.py --fix fixed --lat 43.2141 --lon 27.9147
    python3 nmea_sim.py --fix rtcm          # fix follows the corrections from the phone

Pair the phone with the laptop first (the script makes the adapter discoverable and
accepts pairing while it runs), then pick the laptop in GeoMap -> Приемник.

Needs: python3-dbus, python3-gi (PyGObject).
"""

import argparse
import datetime as dt
import math
import os
import random
import signal
import socket
import threading
import time

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

SPP_UUID = "00001101-0000-1000-8000-00805f9b34fb"
PROFILE_PATH = "/org/geomap/nmea_sim/profile"
AGENT_PATH = "/org/geomap/nmea_sim/agent"

# (quality code, horizontal noise sigma m, vertical sigma m)
FIX_MODES = {
    "autonomous": (1, 1.5, 3.0),
    "dgps": (2, 0.5, 1.0),
    "float": (5, 0.25, 0.4),
    "fixed": (4, 0.008, 0.015),
}

# Constellations: talker, GSA system id, GSV signal id, satellite ids
CONSTELLATIONS = [
    ("GP", 1, "1", [2, 5, 7, 9, 13, 15, 18, 20, 23, 26, 29, 30]),
    ("GL", 2, "1", [65, 66, 72, 73, 79, 80, 81, 88]),
    ("GA", 3, "7", [2, 5, 9, 12, 15, 24, 25, 34, 36]),
    ("GB", 4, "1", [6, 8, 13, 19, 20, 22, 29, 32, 35, 45]),
]


def checksum(body: str) -> str:
    c = 0
    for ch in body:
        c ^= ord(ch)
    return f"${body}*{c:02X}\r\n"


def fmt_lat(lat: float) -> tuple[str, str]:
    a = abs(lat)
    d = int(a)
    m = (a - d) * 60
    return f"{d:02d}{m:011.8f}", "N" if lat >= 0 else "S"


def fmt_lon(lon: float) -> tuple[str, str]:
    a = abs(lon)
    d = int(a)
    m = (a - d) * 60
    return f"{d:03d}{m:011.8f}", "E" if lon >= 0 else "W"


def crc24q(data: bytes) -> int:
    crc = 0
    for b in data:
        crc ^= b << 16
        for _ in range(8):
            crc <<= 1
            if crc & 0x1000000:
                crc ^= 0x1864CFB
    return crc & 0xFFFFFF


class RtcmCounter:
    """Finds RTCM 3 frames in the bytes from the phone and checks their CRC."""

    def __init__(self):
        self.buf = bytearray()
        self.types: dict[int, int] = {}
        self.frames = 0
        self.crc_errors = 0
        self.first_at: float | None = None
        self.last_at: float | None = None

    def push(self, data: bytes) -> list[int]:
        self.buf += data
        found = []
        while True:
            i = self.buf.find(0xD3)
            if i < 0:
                self.buf.clear()
                break
            del self.buf[:i]
            if len(self.buf) < 3:
                break
            if self.buf[1] & 0xFC:
                del self.buf[0]
                continue
            n = ((self.buf[1] & 3) << 8) | self.buf[2]
            if len(self.buf) < n + 6:
                break
            frame = bytes(self.buf[: n + 6])
            if crc24q(frame[:-3]) != int.from_bytes(frame[-3:], "big"):
                self.crc_errors += 1
                del self.buf[0]
                continue
            t = (frame[3] << 4) | (frame[4] >> 4) if n >= 2 else 0
            self.types[t] = self.types.get(t, 0) + 1
            self.frames += 1
            now = time.monotonic()
            self.first_at = self.first_at or now
            self.last_at = now
            found.append(t)
            del self.buf[: n + 6]
        return found


class Simulator:
    def __init__(self, args):
        self.args = args
        self.rtcm = RtcmCounter()
        self.start = time.monotonic()
        self.err_n = 0.0
        self.err_e = 0.0
        self.err_u = 0.0
        random.seed()
        # Stable sky: elevation/azimuth/SNR per satellite
        self.sky = {
            (t, s): (random.randint(10, 85), random.randint(0, 359), random.randint(30, 48))
            for t, _, _, sats in CONSTELLATIONS
            for s in sats
        }

    def correction_age(self) -> float | None:
        if self.rtcm.last_at is None:
            return None
        return time.monotonic() - self.rtcm.last_at

    def mode(self) -> str:
        if self.args.fix == "rtcm":
            age = self.correction_age()
            if age is None or age > 5:
                self.rtcm.first_at = None  # the next corrections start a new convergence
                return "autonomous"
            return "float" if time.monotonic() - self.rtcm.first_at < 10 else "fixed"
        if self.args.fix != "cycle":
            return self.args.fix
        t = time.monotonic() - self.start
        if t < 10:
            return "autonomous"
        if t < 25:
            return "float"
        return "fixed"

    def epoch(self) -> str:
        now = dt.datetime.now(dt.timezone.utc)
        mode = self.mode()
        quality, h_sigma, v_sigma = FIX_MODES[mode]

        # Random-walk error (correlated, like a real receiver), pulled back toward zero.
        k = 0.3
        self.err_n = (1 - k) * self.err_n + random.gauss(0, h_sigma * k)
        self.err_e = (1 - k) * self.err_e + random.gauss(0, h_sigma * k)
        self.err_u = (1 - k) * self.err_u + random.gauss(0, v_sigma * k)

        lat0, lon0 = self.args.lat, self.args.lon
        dn, de = 0.0, 0.0
        speed, course = 0.0, 0.0
        if self.args.walk:
            r = 50.0
            v = 1.2  # m/s
            ang = (time.monotonic() - self.start) * v / r
            dn, de = r * math.cos(ang), r * math.sin(ang)
            speed = v
            course = (math.degrees(ang) + 90) % 360

        m_per_deg_lat = 111132.954 - 559.822 * math.cos(2 * math.radians(lat0))
        m_per_deg_lon = 111412.84 * math.cos(math.radians(lat0))
        lat = lat0 + (dn + self.err_n) / m_per_deg_lat
        lon = lon0 + (de + self.err_e) / m_per_deg_lon
        alt = self.args.alt + self.err_u
        geoid = 38.5

        hhmmss = now.strftime("%H%M%S") + f".{now.microsecond // 10000:02d}"
        ddmmyy = now.strftime("%d%m%y")
        la, ns = fmt_lat(lat)
        lo, ew = fmt_lon(lon)

        used = [(t, sid, s) for t, sid, _, sats in CONSTELLATIONS for s in sats[: max(4, len(sats) - 2)]]
        n_used = len(used)
        hdop, vdop = (0.6, 1.0) if quality in (4, 5) else (0.9, 1.4)
        pdop = math.hypot(hdop, vdop)
        real_age = self.correction_age() if self.args.fix == "rtcm" else None
        if quality in (2, 4, 5):
            diff_age = f"{real_age:.1f}" if real_age is not None else f"{random.uniform(0.8, 1.6):.1f}"
        else:
            diff_age = ""
        station = "0001" if quality in (2, 4, 5) else ""
        rmc_mode = {1: "A", 2: "D", 4: "R", 5: "F"}[quality]

        out = []
        out.append(checksum(
            f"GNRMC,{hhmmss},A,{la},{ns},{lo},{ew},{speed / 0.514444:.3f},{course:.1f},{ddmmyy},,,{rmc_mode},V"))

        for talker, sysid, signal, sats in CONSTELLATIONS:
            ids = [f"{s:02d}" for s in sats[: max(4, len(sats) - 2)]][:12]
            ids += [""] * (12 - len(ids))
            out.append(checksum(f"GNGSA,A,3,{','.join(ids)},{pdop:.2f},{hdop:.2f},{vdop:.2f},{sysid}"))

        for talker, _, signal, sats in CONSTELLATIONS:
            total = (len(sats) + 3) // 4
            for i in range(total):
                group = sats[i * 4:(i + 1) * 4]
                fields = []
                for s in group:
                    el, az, snr = self.sky[(talker, s)]
                    snr = max(0, snr + random.randint(-2, 2))
                    fields.append(f"{s:02d},{el:02d},{az:03d},{snr:02d}")
                out.append(checksum(f"{talker}GSV,{total},{i + 1},{len(sats):02d},{','.join(fields)},{signal}"))

        out.append(checksum(
            f"GNGGA,{hhmmss},{la},{ns},{lo},{ew},{quality},{n_used:02d},{hdop:.2f},"
            f"{alt:.3f},M,{geoid:.3f},M,{diff_age},{station}"))

        lat_sd = abs(random.gauss(h_sigma, h_sigma * 0.1)) / math.sqrt(2)
        lon_sd = abs(random.gauss(h_sigma, h_sigma * 0.1)) / math.sqrt(2)
        out.append(checksum(
            f"GNGST,{hhmmss},{h_sigma * 2:.3f},{max(lat_sd, lon_sd):.3f},{min(lat_sd, lon_sd):.3f},"
            f"45.0,{lat_sd:.4f},{lon_sd:.4f},{v_sigma:.4f}"))

        return "".join(out)


class Connection(threading.Thread):
    def __init__(self, sock: socket.socket, device: str, args):
        super().__init__(daemon=True)
        self.sock = sock
        self.device = device
        self.args = args
        self.stop = threading.Event()
        self.rx_bytes = 0

    def run(self):
        sim = Simulator(self.args)
        period = 1.0 / self.args.rate
        self.sock.setblocking(False)
        last_mode = None
        last_report = 0.0
        print(f"[+] Connected: {self.device}", flush=True)
        try:
            next_t = time.monotonic()
            while not self.stop.is_set():
                data = sim.epoch().encode("ascii")
                self.sock.setblocking(True)
                self.sock.sendall(data)
                self.sock.setblocking(False)
                try:
                    while True:
                        chunk = self.sock.recv(4096)
                        if not chunk:
                            raise ConnectionResetError("closed by phone")
                        self.rx_bytes += len(chunk)
                        for t in sim.rtcm.push(chunk):
                            if sim.rtcm.types[t] == 1:
                                print(f"    RTCM {t}: first frame", flush=True)
                except BlockingIOError:
                    pass

                if sim.rtcm.frames and time.monotonic() - last_report >= 10:
                    r = sim.rtcm
                    print(f"    RTCM: {r.frames} frames, {self.rx_bytes} bytes, {r.crc_errors} CRC errors, "
                          f"age {sim.correction_age():.1f} s", flush=True)
                    last_report = time.monotonic()

                mode = sim.mode()
                if mode != last_mode:
                    print(f"    fix: {mode}", flush=True)
                    last_mode = mode
                if self.args.verbose:
                    print(data.decode().rstrip(), flush=True)

                next_t += period
                time.sleep(max(0.0, next_t - time.monotonic()))
        except (OSError, ConnectionResetError) as e:
            r = sim.rtcm
            types = ", ".join(f"{t}x{c}" for t, c in sorted(r.types.items())) or "none"
            print(f"[-] Disconnected: {self.device} ({e}); received {self.rx_bytes} bytes, "
                  f"{r.frames} RTCM frames ({types}), {r.crc_errors} CRC errors", flush=True)
        finally:
            try:
                self.sock.close()
            except OSError:
                pass


class Profile(dbus.service.Object):
    def __init__(self, bus, args):
        super().__init__(bus, PROFILE_PATH)
        self.args = args
        self.connections: dict[str, Connection] = {}

    @dbus.service.method("org.bluez.Profile1", in_signature="", out_signature="")
    def Release(self):
        print("[i] Profile released", flush=True)

    @dbus.service.method("org.bluez.Profile1", in_signature="oha{sv}", out_signature="")
    def NewConnection(self, device, fd, properties):
        fd = fd.take()
        sock = socket.socket(socket.AF_BLUETOOTH, socket.SOCK_STREAM, socket.BTPROTO_RFCOMM, fileno=fd)
        old = self.connections.pop(str(device), None)
        if old:
            old.stop.set()
        conn = Connection(sock, str(device), self.args)
        self.connections[str(device)] = conn
        conn.start()

    @dbus.service.method("org.bluez.Profile1", in_signature="o", out_signature="")
    def RequestDisconnection(self, device):
        conn = self.connections.pop(str(device), None)
        if conn:
            conn.stop.set()


class Agent(dbus.service.Object):
    """Accepts pairing without questions, only while the simulator runs."""

    @dbus.service.method("org.bluez.Agent1", in_signature="", out_signature="")
    def Release(self):
        pass

    @dbus.service.method("org.bluez.Agent1", in_signature="ou", out_signature="")
    def RequestConfirmation(self, device, passkey):
        print(f"[i] Pairing with {device}, passkey {passkey:06d}: accepted", flush=True)

    @dbus.service.method("org.bluez.Agent1", in_signature="o", out_signature="")
    def RequestAuthorization(self, device):
        print(f"[i] Pairing authorised for {device}", flush=True)

    @dbus.service.method("org.bluez.Agent1", in_signature="os", out_signature="")
    def AuthorizeService(self, device, uuid):
        pass

    @dbus.service.method("org.bluez.Agent1", in_signature="o", out_signature="s")
    def RequestPinCode(self, device):
        return "0000"

    @dbus.service.method("org.bluez.Agent1", in_signature="o", out_signature="u")
    def RequestPasskey(self, device):
        return dbus.UInt32(0)

    @dbus.service.method("org.bluez.Agent1", in_signature="", out_signature="")
    def Cancel(self):
        pass


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--lat", type=float, default=42.6977, help="latitude, default Sofia")
    p.add_argument("--lon", type=float, default=23.3219, help="longitude, default Sofia")
    p.add_argument("--alt", type=float, default=560.0, help="height above MSL, m")
    p.add_argument("--rate", type=float, default=1.0, help="epochs per second")
    p.add_argument("--fix", choices=["cycle", "rtcm", *FIX_MODES], default="cycle")
    p.add_argument("--walk", action="store_true", help="walk a 50 m circle")
    p.add_argument("--channel", type=int, default=1, help="RFCOMM channel")
    p.add_argument("--no-agent", action="store_true", help="do not register the auto-accept pairing agent")
    p.add_argument("--verbose", "-v", action="store_true", help="print every sentence sent")
    args = p.parse_args()

    DBusGMainLoop(set_as_default=True)
    bus = dbus.SystemBus()

    adapter_path = "/org/bluez/hci0"
    adapter = dbus.Interface(bus.get_object("org.bluez", adapter_path), "org.freedesktop.DBus.Properties")
    adapter.Set("org.bluez.Adapter1", "Powered", dbus.Boolean(True))
    adapter.Set("org.bluez.Adapter1", "Pairable", dbus.Boolean(True))
    adapter.Set("org.bluez.Adapter1", "DiscoverableTimeout", dbus.UInt32(0))
    adapter.Set("org.bluez.Adapter1", "Discoverable", dbus.Boolean(True))
    name = adapter.Get("org.bluez.Adapter1", "Alias")

    agent_manager = dbus.Interface(bus.get_object("org.bluez", "/org/bluez"), "org.bluez.AgentManager1")
    if not args.no_agent:
        Agent(bus, AGENT_PATH)
        agent_manager.RegisterAgent(AGENT_PATH, "NoInputNoOutput")
        agent_manager.RequestDefaultAgent(AGENT_PATH)

    profile = Profile(bus, args)
    manager = dbus.Interface(bus.get_object("org.bluez", "/org/bluez"), "org.bluez.ProfileManager1")
    manager.RegisterProfile(PROFILE_PATH, SPP_UUID, {
        "Name": "GeoMap NMEA Simulator",
        "Role": "server",
        "Channel": dbus.UInt16(args.channel),
        "RequireAuthentication": dbus.Boolean(False),
        "RequireAuthorization": dbus.Boolean(False),
        "AutoConnect": dbus.Boolean(False),
    })

    print(f"[i] '{name}' is discoverable and offers SPP on RFCOMM channel {args.channel}.", flush=True)
    print(f"[i] Position {args.lat}, {args.lon}, fix {args.fix}, {args.rate} Hz{', walking' if args.walk else ''}.", flush=True)
    print("[i] Waiting for the phone... (Ctrl+C to stop)", flush=True)

    loop = GLib.MainLoop()
    # Clean up (discoverable off, profile removed) on SIGTERM as well as on Ctrl+C.
    signal.signal(signal.SIGTERM, lambda *_: loop.quit())
    try:
        loop.run()
    except KeyboardInterrupt:
        pass
    finally:
        for c in profile.connections.values():
            c.stop.set()
        try:
            manager.UnregisterProfile(PROFILE_PATH)
        except dbus.DBusException:
            pass
        if not args.no_agent:
            try:
                agent_manager.UnregisterAgent(AGENT_PATH)
            except dbus.DBusException:
                pass
        try:
            adapter.Set("org.bluez.Adapter1", "Discoverable", dbus.Boolean(False))
        except dbus.DBusException:
            pass
        print("[i] Stopped.", flush=True)


if __name__ == "__main__":
    main()
