"""Makes the fictional disk images shown in the README screenshots. Usage: python tests/demo_make.py <folder>"""
import math
import os
import struct
import sys
import zlib

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import apfs_uret as au  # noqa: E402


def manzara(tohum, en=960, boy=600):
    """A small generated landscape (sky, sun, three ridges) as PNG bytes."""
    gok = [((250, 190, 120), (70, 110, 160)), ((170, 215, 235), (60, 130, 190)), ((90, 70, 130), (20, 25, 60))][tohum % 3]
    gunes = (en * (0.25 + 0.2 * (tohum % 3)), boy * 0.33)
    sirt = [[boy * (0.52 + 0.13 * k) + 34 * math.sin(x / (95 - 18 * k) + tohum * 2 + k) + 16 * math.sin(x / 31 + k * 3)
             for x in range(en)] for k in range(3)]
    renk = [tuple(int(c * (0.62 - 0.17 * k)) for c in gok[1]) for k in range(3)]
    satirlar = []
    for y in range(boy):
        t = min(1, y / (boy * 0.6))
        s = bytearray(b"\0")
        for x in range(en):
            c = tuple(int(a * t + b * (1 - t)) for a, b in zip(*gok))
            if (x - gunes[0]) ** 2 + (y - gunes[1]) ** 2 < 46 ** 2:
                c = (255, 240, 205)
            for k in range(3):
                if y > sirt[k][x]:
                    c = renk[k]
            s += bytes(c)
        satirlar.append(bytes(s))

    def parca(ad, v):
        return struct.pack(">I", len(v)) + ad + v + struct.pack(">I", zlib.crc32(ad + v))
    return (b"\x89PNG\r\n\x1a\n" + parca(b"IHDR", struct.pack(">IIBBBBB", en, boy, 8, 2, 0, 0, 0))
            + parca(b"IDAT", zlib.compress(b"".join(satirlar), 9)) + parca(b"IEND", b""))


def uret(d):
    os.makedirs(d, exist_ok=True)
    k = au.Kap()
    v = au.Birim(k, "Travel Archive")
    for ad in ("Clients", "Invoices", "Music"):
        no = v.klasor(2, ad)
        for i in range(3):
            v.dosya(no, f"{ad} {i + 1}.pdf", b"%PDF-1.4 demo " + bytes(3000 * (i + 1)))
    f = v.klasor(2, "Photos 2026")
    for i, ad in enumerate(("Coast at noon.png", "Night ridge.png", "Sunset valley.png")):
        v.dosya(f, ad, manzara((1, 2, 0)[i]))
    v.dosya(f, "Contact sheet.pdf", b"%PDF-1.4 demo " + bytes(84000))
    v.dosya(f, "Route notes.txt", ("Day 1: ferry, then the coast road.\nDay 2: ridge walk, start before 06:00.\n"
                                    "Day 3: valley viewpoint, back by train.\n").encode())
    v.dosya(f, "Timelapse.mov", bytes(3_100_000))
    v.dosya(2, "Budget.xlsx", bytes(48000))
    v.dosya(2, "Read me first.txt", b"Backup of the travel archive.\n")
    with open(f"{d}/Travel Archive.img", "wb") as o:
        o.write(k.bitir())


if __name__ == "__main__":
    uret(sys.argv[1])
