"""Wraps test images in compressed DMG (UDIF) files.

zlib, bzip2 and LZMA data comes from Python's own libraries, so those decoders are tested against an
independent encoder. The container, ADC and LZFSE data comes from this folder: no DMG made by a Mac was
available for these tests.
Usage: python tests/dmg_make.py <folder with .img + .json>
"""
import base64
import bz2
import json
import lzma
import os
import random
import shutil
import struct
import sys
import zlib

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import lzfse_make  # noqa: E402

ZERO, RAW, IGNORE, ADC, ZLIB, BZ2, LZFSE, LZMA = 0, 1, 2, 0x80000004, 0x80000005, 0x80000006, 0x80000007, 0x80000008
COMMENT, END = 0x7FFFFFFE, 0xFFFFFFFF


def adc(d):
    """Greedy encoder that uses all three opcodes."""
    out, lit, i, last = bytearray(), bytearray(), 0, {}

    def flush():
        while lit:
            out.append(0x80 | min(len(lit), 128) - 1)
            out.extend(lit[:128])
            del lit[:128]
    while i < len(d):
        j = last.get(d[i:i + 4], -1)
        n = 0
        if j >= 0 and i - j <= 65536:
            while n < 67 and i + n < len(d) and d[j + n] == d[i + n]:
                n += 1
        last[d[i:i + 4]] = i
        if n >= 4:
            flush()
            back = i - j - 1
            if n <= 18 and back < 1024:
                out += bytes([(n - 3) << 2 | back >> 8, back & 255])
            else:
                out += bytes([0x40 | n - 4, back >> 8, back & 255])
            i += n
        else:
            lit.append(d[i])
            i += 1
    flush()
    return bytes(out)


CODERS = {
    ADC: adc, ZLIB: lambda d: zlib.compress(d, 9), BZ2: bz2.compress, LZFSE: lzfse_make.lzfse,
    LZMA: lambda d: lzma.compress(d, format=lzma.FORMAT_XZ), RAW: lambda d: d,
}


def mish(first, count, chunks, crc):
    b = struct.pack(">4sIQQQII24x", b"mish", 1, first, count, 0, 2056, 0)
    b += struct.pack(">II", 2, 32) + struct.pack(">I", crc) + bytes(124) + struct.pack(">I", len(chunks))
    return b + b"".join(struct.pack(">IIQQQQ", *c) for c in chunks)


def dmg(image, coders, chunk=512, split=None, wrong_crc=False, lead=b"", ignore=False):
    """coders are used in turn; split gives the sector where a second table starts. wrong_crc may be given for each table.
    ignore stores empty parts as "ignore" instead of "zero"."""
    image += bytes(-len(image) % 512)
    total, fork, tables, i = len(image) // 512, bytearray(lead), [], 0
    for no, (first, last) in enumerate(((0, total),) if not split else ((0, split), (split, total))):
        chunks, s = [(COMMENT, 0x2B626567, 0, 0, 0, 0)], first
        while s < last:
            n = min(chunk, last - s)
            d = image[s * 512:(s + n) * 512]
            if not any(d):
                chunks.append((IGNORE if ignore else ZERO, 0, s - first, n, len(fork), 0))
            else:
                t = coders[i % len(coders)]
                i += 1
                c = CODERS[t](d)
                chunks.append((t, 0, s - first, n, len(fork), len(c)))
                fork += c
            s += n
        chunks.append((END, 0, last - first, 0, len(fork), 0))
        crc = zlib.crc32(image[first * 512:last * 512]) ^ (1 if (wrong_crc[no] if isinstance(wrong_crc, tuple) else wrong_crc) else 0)
        tables.append(mish(first, last - first, chunks, crc))
    entries = "".join(
        f"<dict><key>Attributes</key><string>0x0050</string><key>Data</key><data>\n{base64.encodebytes(t).decode()}</data>"
        f"<key>ID</key><string>{k}</string><key>Name</key><string>part {k}</string></dict>" for k, t in enumerate(tables))
    plist = ('<?xml version="1.0" encoding="UTF-8"?>\n<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" '
             '"http://www.apple.com/DTDs/PropertyList-1.0.dtd">\n<plist version="1.0"><dict><key>resource-fork</key><dict>'
             f"<key>blkx</key><array>{entries}</array><key>plst</key><array><dict><key>Data</key><data>AAAA</data></dict>"
             "</array></dict></dict></plist>").encode()
    k = bytearray(512)
    struct.pack_into(">4sIIIQQQQQII", k, 0, b"koly", 4, 512, 1, 0, 0, len(fork), 0, 0, 1, 1)
    struct.pack_into(">QQ", k, 216, len(fork), len(plist))
    struct.pack_into(">IQ", k, 488, 1, total)
    return bytes(fork) + plist + bytes(k)


def main(folder):
    def make(name, source, *a, **k):
        with open(os.path.join(folder, source + ".img"), "rb") as f:
            d = dmg(f.read(), *a, **k)
        with open(os.path.join(folder, name + ".dmg"), "wb") as f:
            f.write(d)
        shutil.copy(os.path.join(folder, source + ".json"), os.path.join(folder, name + ".json"))
        print(name, len(d))
    small = "kucuk" if os.path.exists(os.path.join(folder, "kucuk.img")) else "bos"
    big = "gunluk" if small == "kucuk" else "duz"
    make("dmg_zlib", big, [ZLIB], 2048)
    make("dmg_bzip2", big, [BZ2], 2048)
    make("dmg_lzma", big, [LZMA], 2048)
    make("dmg_lzfse", small, [LZFSE], 128)
    make("dmg_adc", small, [ADC], 200)
    make("dmg_mixed", small, [ZLIB, RAW, BZ2, LZMA, ADC], 77, split=333, lead=b"x" * 100)


if __name__ == "__main__":
    main(sys.argv[1])
