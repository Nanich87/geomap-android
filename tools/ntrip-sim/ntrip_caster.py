#!/usr/bin/env python3
"""
Minimal NTRIP caster for testing GeoMap's NTRIP client on the local network.

Serves a sourcetable and two mountpoints that stream RTCM 3 frames with valid framing and CRC:
  SOFIA_TEST  single base (message 1006 with a position near Sofia), data starts at once
  VRS_TEST    network mountpoint: says nothing until the rover sends a GGA, then uses a base 0.5 km from it

The observation messages (1077/1087/1097/1127) carry filler, not real observations: they test the transport
(the phone, the NTRIP client, Bluetooth, nmea_sim.py --fix rtcm), not a real receiver. Do not feed them to one.

NTRIP 1.0 ("ICY 200 OK") and 2.0 (HTTP/1.1, chunked) are both answered, based on the Ntrip-Version header.

Usage:
    python3 ntrip_caster.py                       # port 2101, user test / password test
    python3 ntrip_caster.py --port 2102 --user a --password b
Then in GeoMap -> Приемник -> NTRIP: host = this laptop's IP, port 2101, the user and password above.

The port is open on every interface only while the script runs.
"""

import argparse
import base64
import math
import random
import socket
import threading
import time

A = 6378137.0
F = 1 / 298.257222101
E2 = F * (2 - F)

SOFIA_BASE = (42.6500, 23.3800, 600.0)  # about 7 km from the simulator's default position

MOUNTS = {
    "SOFIA_TEST": dict(network=False, ident="Sofia test base", nav="GPS+GLO+GAL+BDS", lat=SOFIA_BASE[0], lon=SOFIA_BASE[1]),
    "VRS_TEST": dict(network=True, ident="Test network VRS", nav="GPS+GLO+GAL+BDS", lat=0.0, lon=0.0),
}


def crc24q(data: bytes) -> int:
    crc = 0
    for b in data:
        crc ^= b << 16
        for _ in range(8):
            crc <<= 1
            if crc & 0x1000000:
                crc ^= 0x1864CFB
    return crc & 0xFFFFFF


class Bits:
    def __init__(self):
        self.v = 0
        self.n = 0

    def add(self, value: int, count: int):
        self.v = (self.v << count) | (value & ((1 << count) - 1))
        self.n += count
        return self

    def bytes(self) -> bytes:
        pad = (-self.n) % 8
        return (self.v << pad).to_bytes((self.n + pad) // 8, "big")


def frame(payload: bytes) -> bytes:
    head = bytes([0xD3, (len(payload) >> 8) & 3, len(payload) & 0xFF]) + payload
    return head + crc24q(head).to_bytes(3, "big")


def ecef(lat: float, lon: float, h: float):
    la, lo = math.radians(lat), math.radians(lon)
    n = A / math.sqrt(1 - E2 * math.sin(la) ** 2)
    return ((n + h) * math.cos(la) * math.cos(lo), (n + h) * math.cos(la) * math.sin(lo), (n * (1 - E2) + h) * math.sin(la))


def msg1006(station: int, lat: float, lon: float, h: float, antenna: float = 0.0) -> bytes:
    x, y, z = ecef(lat, lon, h)
    b = (Bits().add(1006, 12).add(station, 12).add(0, 6).add(1, 1).add(1, 1).add(1, 1).add(0, 1)
         .add(round(x / 0.0001), 38).add(0, 1).add(0, 1)
         .add(round(y / 0.0001), 38).add(0, 2)
         .add(round(z / 0.0001), 38)
         .add(round(antenna / 0.0001), 16))
    return frame(b.bytes())


def filler(msg_type: int, station: int, size: int) -> bytes:
    head = Bits().add(msg_type, 12).add(station, 12).bytes()
    return frame(head + bytes(random.getrandbits(8) for _ in range(size - len(head))))


def sourcetable(host: str, port: int) -> bytes:
    lines = [f"CAS;{host};{port};GeoMap test caster;GeoMap;0;BGR;42.70;23.32;0.0.0.0;0;none"]
    for name, m in MOUNTS.items():
        lines.append(
            f"STR;{name};{m['ident']};RTCM 3.3;1006(10),1077(1),1087(1),1097(1),1127(1);2;{m['nav']};TEST;BGR;"
            f"{m['lat']:.2f};{m['lon']:.2f};{1 if m['network'] else 0};{1 if m['network'] else 0};"
            f"ntrip_caster.py;none;B;N;3000;")
    return ("\r\n".join(lines) + "\r\nENDSOURCETABLE\r\n").encode()


def parse_gga(line: str):
    f = line.split(",")
    if len(f) < 10 or not f[0].endswith("GGA") or not f[2] or not f[4]:
        return None
    lat = int(f[2][:2]) + float(f[2][2:]) / 60
    lon = int(f[4][:3]) + float(f[4][3:]) / 60
    if f[3] == "S":
        lat = -lat
    if f[5] == "W":
        lon = -lon
    h = float(f[9] or 0) + float(f[11] or 0) if len(f) > 11 else 0.0
    return lat, lon, h


class Client(threading.Thread):
    def __init__(self, sock: socket.socket, addr, args):
        super().__init__(daemon=True)
        self.sock, self.addr, self.args = sock, addr, args
        self.gga = None
        self.gga_count = 0

    def log(self, text: str):
        print(f"[{self.addr[0]}] {text}", flush=True)

    def send(self, data: bytes, chunked: bool):
        if chunked:
            data = f"{len(data):X}\r\n".encode() + data + b"\r\n"
        self.sock.sendall(data)

    def read_lines(self, buf: bytearray):
        """GGA lines the rover sends during the stream."""
        while b"\n" in buf:
            line, _, rest = bytes(buf).partition(b"\n")
            buf[:] = rest
            text = line.decode("ascii", "replace").strip()
            if "GGA" in text:
                pos = parse_gga(text)
                self.gga_count += 1
                if pos:
                    self.gga = pos
                    self.log(f"GGA #{self.gga_count}: {pos[0]:.6f}, {pos[1]:.6f}")

    def run(self):
        try:
            self.serve()
        except (OSError, ValueError) as e:
            self.log(f"closed ({e})")
        finally:
            self.sock.close()

    def serve(self):
        self.sock.settimeout(10)
        raw = b""
        while b"\r\n\r\n" not in raw:
            chunk = self.sock.recv(4096)
            if not chunk:
                return
            raw += chunk
            if len(raw) > 16384:
                return
        head, _, rest = raw.partition(b"\r\n\r\n")
        lines = head.decode("latin-1").split("\r\n")
        method, path, _ = (lines[0].split(" ") + ["", "", ""])[:3]
        headers = {}
        for line in lines[1:]:
            k, _, v = line.partition(":")
            headers[k.strip().lower()] = v.strip()
        v2 = headers.get("ntrip-version", "").lower() == "ntrip/2.0"
        mount = path.lstrip("/")
        self.log(f"{method} /{mount} {'v2' if v2 else 'v1'} agent={headers.get('user-agent', '?')}")

        if mount not in MOUNTS:
            table = sourcetable(self.args.host_name, self.args.port)
            if v2:
                self.sock.sendall(b"HTTP/1.1 200 OK\r\nNtrip-Version: Ntrip/2.0\r\nContent-Type: gnss/sourcetable\r\n"
                                  + f"Content-Length: {len(table)}\r\nConnection: close\r\n\r\n".encode() + table)
            else:
                self.sock.sendall(b"SOURCETABLE 200 OK\r\nServer: GeoMap test caster\r\nContent-Type: text/plain\r\n"
                                  + f"Content-Length: {len(table)}\r\n\r\n".encode() + table)
            self.log(f"sourcetable{'' if not mount else f' (unknown mountpoint {mount})'}")
            return

        expected = "Basic " + base64.b64encode(f"{self.args.user}:{self.args.password}".encode()).decode()
        if headers.get("authorization") != expected:
            status = "HTTP/1.1 401 Unauthorized" if v2 else "HTTP/1.0 401 Unauthorized"
            self.sock.sendall(f"{status}\r\nWWW-Authenticate: Basic realm=\"{mount}\"\r\n\r\n".encode())
            self.log("401: wrong user or password")
            return

        if v2:
            self.sock.sendall(b"HTTP/1.1 200 OK\r\nNtrip-Version: Ntrip/2.0\r\nContent-Type: gnss/data\r\n"
                              b"Transfer-Encoding: chunked\r\nCache-Control: no-store\r\n\r\n")
        else:
            self.sock.sendall(b"ICY 200 OK\r\n")
        self.log(f"streaming {mount}")

        buf = bytearray(rest)
        if "ntrip-gga" in headers:
            buf += headers["ntrip-gga"].encode() + b"\r\n"
        self.read_lines(buf)

        network = MOUNTS[mount]["network"]
        station = 2401 if not network else 3001
        self.sock.settimeout(0.05)
        sent = 0
        epoch = 0
        next_t = time.monotonic()
        while True:
            try:
                chunk = self.sock.recv(4096)
                if not chunk:
                    self.log(f"rover closed; {sent} bytes sent, {self.gga_count} GGA received")
                    return
                buf += chunk
                self.read_lines(buf)
            except socket.timeout:
                pass

            if time.monotonic() < next_t:
                continue
            next_t += 1.0

            if network and self.gga is None:
                continue  # a VRS needs the rover's position first
            if network:
                lat, lon, h = self.gga
                base = (lat + 0.0045, lon, h)  # virtual base about 0.5 km north of the rover
            else:
                base = SOFIA_BASE

            data = b""
            if epoch % 10 == 0:
                data += msg1006(station, *base)
            for t, size in ((1077, 180), (1087, 140), (1097, 160), (1127, 170)):
                data += filler(t, station, size + random.randint(-10, 10))
            self.send(data, v2)
            sent += len(data)
            epoch += 1
            if epoch % 30 == 0:
                self.log(f"{sent} bytes sent, {self.gga_count} GGA received")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--port", type=int, default=2101)
    p.add_argument("--user", default="test")
    p.add_argument("--password", default="test")
    args = p.parse_args()
    args.host_name = socket.gethostname()

    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("0.0.0.0", args.port))
    srv.listen(8)
    ips = sorted({a[4][0] for a in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET)} - {"127.0.0.1", "127.0.1.1"})
    print(f"[i] NTRIP caster on port {args.port}, user {args.user!r}, mountpoints: {', '.join(MOUNTS)}", flush=True)
    if ips:
        print(f"[i] Addresses: {', '.join(ips)}", flush=True)
    try:
        while True:
            sock, addr = srv.accept()
            Client(sock, addr, args).start()
    except KeyboardInterrupt:
        pass
    finally:
        srv.close()


if __name__ == "__main__":
    main()
