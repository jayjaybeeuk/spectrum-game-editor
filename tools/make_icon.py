#!/usr/bin/env python3
"""Draws the app's icon, a knight on a 16x16 grid in the Spectrum's colours, for Windows and macOS.
usage: make_icon.py [preview.png]
Writes src/Studio.App/icon.ico and packaging/AppIcon.icns, which are both in git: run it only after changing the picture."""
import struct
import sys
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
KNIGHT = """
................
.....RRR.....K..
...RRRKKKK..KWK.
..RRKKWWWWK.KWK.
..RKWWWWWWWKKWK.
...KWKKKKKWKKWK.
...KWKYKYKWKKWK.
...KWKKKKKWKKWK.
...KWWWKWWWKKWK.
....KWWKWWKYYYYY
...KCKKKKKCKKYK.
..KCCCCCCCCWWYK.
..KWKCYYYCKKKK..
..KKKCCCCCK.....
...KWWKKWWWK....
...KKKKKKKKK....
""".split()
COLOURS = {"K": (0, 0, 0), "W": (255, 255, 255), "R": (255, 0, 0), "Y": (255, 255, 0), "C": (0, 255, 255)}
SKY = (0, 0, 215)


def cell(x, y):
    """The colour of one square. The background carries on outside the 16x16 that the knight stands in."""
    if 0 <= x < 16 and 0 <= y < 16 and KNIGHT[y][x] != ".":
        return COLOURS[KNIGHT[y][x]]
    return SKY


def draw(size, square, tile, radius):
    """RGBA rows: squares of that many pixels, centred, on a tile with round corners."""
    start, middle, rows = (size - 16 * square) // 2, size / 2, []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            dx = max(abs(x + .5 - middle) - tile / 2 + radius, 0)
            dy = max(abs(y + .5 - middle) - tile / 2 + radius, 0)
            cover = min(max(radius + .5 - (dx * dx + dy * dy) ** .5, 0), 1)
            row += bytes((*cell((x - start) // square, (y - start) // square), round(255 * cover)))
        rows.append(bytes(row))
    return rows


def halve(rows):
    """Half the size, each pixel the average of four."""
    def pixel(a, b, x):
        four = [a[x:x + 4], a[x + 4:x + 8], b[x:x + 4], b[x + 4:x + 8]]
        alpha = sum(p[3] for p in four)
        return bytes([*(sum(p[c] * p[3] for p in four) // max(alpha, 1) for c in range(3)), alpha // 4])
    return [b"".join(pixel(a, b, x) for x in range(0, len(a), 8)) for a, b in zip(rows[::2], rows[1::2])]


def png(rows):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    header = struct.pack(">IIBBBBB", len(rows[0]) // 4, len(rows), 8, 6, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
            + chunk(b"IDAT", zlib.compress(b"".join(b"\0" + r for r in rows), 9)) + chunk(b"IEND", b""))


def windows(size):
    """Fills the whole square. 24 is not a multiple of 16, so it is made from 48."""
    return halve(windows(size * 2)) if size % 16 else draw(size, size // 16, size, size / 8)


def ico(sizes):
    at, entries, images = 6 + 16 * len(sizes), b"", b""
    for size in sizes:
        image = png(windows(size))
        entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(image), at + len(images))
        images += image
    return struct.pack("<HHH", 0, 1, len(sizes)) + entries + images


def mac(size):
    """Apple's shape: a tile of 824 in 1024. The smallest two fill more of theirs, to stay readable."""
    if size <= 32:
        return draw(size, size // 16, size, size * .2)
    return draw(size, size * 3 // 64, round(size * 412 / 1024) * 2, size * 185 / 1024)


def argb(rows):
    """The packing that macOS wants at the smallest sizes: each channel by itself, here in runs that are never shortened."""
    data, out = b"".join(rows), b"ARGB"
    for channel in (3, 0, 1, 2):
        plane = data[channel::4]
        for i in range(0, len(plane), 128):
            run = plane[i:i + 128]
            out += bytes([len(run) - 1]) + run
    return out


def icns():
    images = {b"ic04": argb(mac(16)), b"ic05": argb(mac(32))}
    pngs = {size: png(mac(size)) for size in (32, 64, 128, 256, 512, 1024)}
    for kind, size in ((b"ic11", 32), (b"ic12", 64), (b"ic07", 128), (b"ic13", 256), (b"ic08", 256),
                       (b"ic14", 512), (b"ic09", 512), (b"ic10", 1024)):
        images[kind] = pngs[size]
    body = b"".join(kind + struct.pack(">I", len(data) + 8) + data for kind, data in images.items())
    return b"icns" + struct.pack(">I", len(body) + 8) + body


if __name__ == "__main__":
    if len(sys.argv) > 1:
        Path(sys.argv[1]).write_bytes(png(mac(512)))
    else:
        (ROOT / "src/Studio.App/icon.ico").write_bytes(ico([16, 24, 32, 48, 64, 128, 256]))
        (ROOT / "packaging/AppIcon.icns").write_bytes(icns())
