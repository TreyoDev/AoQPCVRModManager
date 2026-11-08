#!/usr/bin/env python3
"""Non-DLL fixture artifacts (deterministic): icons, zip packages, a dummy Quest .so.
Usage: make-assets.py <artifacts dir>   (the DLLs must already be there; build-fixtures.sh runs this)"""
import struct, sys, zlib, zipfile, os

art = sys.argv[1]
os.makedirs(os.path.join(art, "img"), exist_ok=True)

def png(path, w, h, color, accent):
    rows = b""
    for y in range(h):
        row = b"\x00"
        for x in range(w):
            edge = x < 3 or y < 3 or x >= w - 3 or y >= h - 3
            diag = abs(x - y) < 3 or abs(x - (w - 1 - y)) < 3
            row += bytes(accent if (edge or diag) else color)
        rows += row
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    data = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) \
        + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b"")
    open(path, "wb").write(data)

png(os.path.join(art, "img", "fixture-a.png"), 64, 64, (40, 90, 160), (230, 230, 240))
png(os.path.join(art, "img", "fixture-b.png"), 64, 64, (150, 60, 40), (240, 230, 220))

def zipit(path, entries):
    with zipfile.ZipFile(path, "w") as z:
        for name, data, method in entries:
            zi = zipfile.ZipInfo(name, date_time=(2026, 11, 7, 0, 0, 0))
            zi.compress_type = method
            zi.external_attr = 0o644 << 16
            zi.create_system = 0
            z.writestr(zi, data, compress_type=method, compresslevel=9 if method == zipfile.ZIP_DEFLATED else None)

a11 = open(os.path.join(art, "MMFixtureA-1.1.0.dll"), "rb").read()
readme = b"MM Fixture A 1.1.0 (zip package, Mod Manager v2 tests)\n"
# deflate DLL + stored readme, laid out like a release zip (strip "BepInEx/plugins/_MMFixtureA/")
zipit(os.path.join(art, "MMFixtureA-1.1.0.zip"), [
    ("BepInEx/plugins/_MMFixtureA/_MMFixtureA.dll", a11, zipfile.ZIP_DEFLATED),
    ("BepInEx/plugins/_MMFixtureA/README.txt", readme, zipfile.ZIP_STORED),
])
# zip-slip: an entry escaping the install root, plus a disallowed extension; the installer must refuse the whole zip
zipit(os.path.join(art, "MMFixtureZipSlip-1.0.0.zip"), [
    ("_MMFixtureZipSlip.txt", b"harmless\n", zipfile.ZIP_STORED),
    ("../../../zip-slip-escaped.dll", b"MZ not a real dll; must never be written\n", zipfile.ZIP_STORED),
    ("evil.exe", b"MZ must never be written\n", zipfile.ZIP_STORED),
])
open(os.path.join(art, "libmmfixture.so"), "wb").write(b"\x7fELF not a real library: Quest schema fixture\n")
print("assets ok")
