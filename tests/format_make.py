"""Writes samples for FormatTests: name.raw is the content, name.<format> the compressed data.

bz2, xz and zlib samples come from Python's libraries, and so do the property list and the WAV file in "info";
the other media headers there are written by hand from the formats' public descriptions. Usage: python tests/format_make.py <folder>
"""
import bz2
import datetime
import lzma
import os
import plistlib
import random
import struct
import sys
import wave
import zlib

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dmg_make  # noqa: E402
import lzfse_make  # noqa: E402

R = random.Random(11)
words = [R.randbytes(R.randint(2, 9)) for _ in range(300)]
SAMPLES = {
    "one": b"x", "runs": b"a" * 3 + b"b" * 4 + b"c" * 5 + b"d" * 259 + b"e" * 260 + b"f" * 100000,
    "text": b" ".join(R.choice(words) for _ in range(30000)), "random": R.randbytes(70000),
    "mixed": b"".join(R.choice((R.randbytes(900), b"\0" * 3000, b"abcabcabd" * 200)) for _ in range(400)),
    "far": (lambda h: h + R.randbytes(400000) + h)(R.randbytes(5000)), "bytes": bytes(range(256)) * 40,
}


def xz(d, check=lzma.CHECK_CRC64, **k):
    return lzma.compress(d, format=lzma.FORMAT_XZ, check=check, filters=[{"id": lzma.FILTER_LZMA2, **k}])


def main(folder):
    os.makedirs(folder, exist_ok=True)

    def put(name, data):
        with open(os.path.join(folder, name), "wb") as f:
            f.write(data)
    for n, d in SAMPLES.items():
        put(n + ".raw", d)
        put(n + ".zlib", zlib.compress(d, 6))
        put(n + ".store.zlib", zlib.compress(d, 0))
        put(n + ".bz2", bz2.compress(d, 9))
        put(n + ".small.bz2", bz2.compress(d, 1))
        put(n + ".two.bz2", bz2.compress(d[:len(d) // 2 + 1]) + (bz2.compress(d[len(d) // 2 + 1:]) if len(d) > 1 else b""))
        put(n + ".xz", xz(d))
        put(n + ".sha.xz", xz(d, lzma.CHECK_SHA256, preset=9))
        put(n + ".odd.xz", xz(d, lzma.CHECK_CRC32, lc=0, lp=2, pb=0, dict_size=1 << 16))
        put(n + ".odd2.xz", xz(d, lzma.CHECK_NONE, lc=1, lp=3, pb=4, mode=lzma.MODE_FAST, mf=lzma.MF_HC4))
        put(n + ".adc", dmg_make.adc(d))
        if len(d) > 1000:
            put(n + ".lzfse", lzfse_make.lzfse(d[:65536]))
            put(n + ".lzfse.raw", d[:65536])


def box(kind, *parts):
    body = b"".join(parts)
    return struct.pack(">I", len(body) + 8) + kind + body


def info(folder):
    """name.<ext> and name.<ext>.txt: what the preview must say about it (in English)."""
    os.makedirs(folder, exist_ok=True)

    def put(name, data, text):
        with open(os.path.join(folder, name), "wb") as f:
            f.write(data)
        with open(os.path.join(folder, name + ".txt"), "w", encoding="utf-8", newline="") as f:
            f.write(text)
    p = os.path.join(folder, "a.wav")
    with wave.open(p, "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(48000)
        w.writeframes(bytes(4 * 48000 * 2))
    with open(p + ".txt", "w", encoding="utf-8", newline="") as f:
        f.write("Length: 0:02\nSound: PCM 16 bit, 48 kHz, 2 ch")
    put("a.aiff", b"FORM" + struct.pack(">I", 46) + b"AIFFCOMM" + struct.pack(">IHIH", 18, 1, 441000, 24) + bytes.fromhex("400eac44000000000000")
        + b"SSND" + bytes(12), "Length: 0:10\nSound: AIFF 24 bit, 44.1 kHz, 1 ch")
    x = 96000 << 44 | 1 << 41 | 23 << 36 | 96000 * 3725
    put("a.flac", b"fLaC\x80\0\0\x22" + bytes(10) + struct.pack(">Q", x) + bytes(16), "Length: 1:02:05\nSound: FLAC 24 bit, 96 kHz, 2 ch")
    frame = b"\xff\xfb\x90\x00" + bytes(413)                   # MPEG-1 layer 3, 128 kbit/s, 44.1 kHz
    put("a.mp3", b"ID3\3\0\0\0\0\1\0" + bytes(128) + frame * 383, "Length: 0:10\nSound: MP3, 44.1 kHz, 2 ch")
    def track(kind, w, h, entry):
        return box(b"trak", box(b"tkhd", bytes(76), struct.pack(">II", w << 16, h << 16)), box(b"mdia", box(b"hdlr", bytes(8), kind, bytes(12)),
                   box(b"minf", box(b"stbl", box(b"stsd", struct.pack(">II", 0, 1), entry)))))
    video = track(b"vide", 1920, 1080, box(b"hvc1", bytes(24), struct.pack(">HH", 1920, 1080), bytes(50)))
    audio = track(b"soun", 0, 0, box(b"mp4a", bytes(16), struct.pack(">HHHHI", 2, 16, 0, 0, 48000 << 16)))
    movie = box(b"moov", box(b"mvhd", bytes(12), struct.pack(">II", 600, 600 * 95), bytes(80)), video, audio)
    put("a.mov", box(b"ftyp", b"qt  ", bytes(4)) + box(b"mdat", bytes(5000)) + movie,
        "Length: 1:35\nPicture: 1920 × 1080, HEVC (H.265)\nSound: AAC, 48 kHz, 2 ch")
    for k in (b"mvhd", b"tkhd", b"hdlr", b"stsd"):                # an empty box at the very end
        put("empty-" + k.decode() + ".mov", box(b"ftyp", b"qt  ", bytes(4)) + box(b"moov", box(k)), "-")
    d = {"Name": "Çağrı 🎈", "Neg": -5, "Big": 2**40, "Half": 1.5, "Yes": True, "When": datetime.datetime(2024, 5, 1, 12),
         "Data": b"abc", "List": [1, "two", {}], "Empty": []}
    put("a.plist", plistlib.dumps(d, fmt=plistlib.FMT_BINARY), "Big: 1099511627776\nData: <61 62 63>\nEmpty: []\nHalf: 1.5\nList: \n  - 1\n  - two\n  - {}\n"
        "Name: Çağrı 🎈\nNeg: -5\nWhen: 2024-05-01 12:00:00Z\nYes: true")
    old = plistlib.dumps({"When": datetime.datetime(2024, 5, 1, 12)}, fmt=plistlib.FMT_BINARY)
    at = old.index(b"\x33") + 1
    put("years.plist", old[:at] + struct.pack(">d", -9e10) + old[at + 8:], "When: ?")     # before the year 1
    bomb = ["x" * 50]                                           # 2^60 lines if every reference were written out
    for _ in range(60):
        bomb = [bomb, bomb]
    objs = []

    def flat(v, seen):
        if id(v) in seen:
            return seen[id(v)]
        seen[id(v)] = n = len(objs)
        objs.append(None)
        objs[n] = b"\x5f\x10\x32" + v.encode() if isinstance(v, str) else bytes([0xA0 | len(v)]) + bytes(flat(q, seen) for q in v)
        return n
    flat(bomb, {})
    out, at = b"bplist00", []
    for o in objs:
        at.append(len(out))
        out += o
    put("bomb.plist", out + b"".join(struct.pack(">H", q) for q in at) + bytes(6) + b"\2\1" + struct.pack(">QQQ", len(objs), 0, len(out)), "*")

    n = 200000                                                  # a list of 200000 references to itself
    wide = b"bplist00\xAF\x12" + struct.pack(">I", n) + bytes(n)
    put("wide.plist", wide + bytes([8]) + bytes(6) + b"\1\1" + struct.pack(">QQQ", 1, 0, len(wide)), "*")


if __name__ == "__main__":
    main(sys.argv[1])
    info(os.path.join(sys.argv[1], "info"))
