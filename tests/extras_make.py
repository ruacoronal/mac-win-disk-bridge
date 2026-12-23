"""Images for things that must be reported rather than silently accepted. Kept apart from the other images because
those are also used by the random write tests.

Usage: python tests/extras_make.py <new folder> <hfs folder from hfs_make.py>
"""
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import denetle  # noqa: E402
import dmg_make  # noqa: E402
import hfs_make  # noqa: E402


def mac_data():
    """Files that lose something when only their contents are copied."""
    u = hfs_make.Kayitli(blok_sayisi=900)
    series = lambda n, k: bytes(i * k % 251 for i in range(n))
    u.dosya(2, "font", b"data", tip=b"FFILDMOV", kaynak=series(70000, 7), oz=[("com.example.note", b"merhaba", False)])
    u.dosya(2, "only-resource", b"", kaynak=series(5000, 3))          # everything is in the resource fork
    u.dosya(2, "photo.jpg", series(3000, 5), oz=[("com.apple.metadata:_kMDItemUserTags", b"red", False)])
    u.dosya(2, "plain.txt", b"nothing special", oz=[("com.apple.quarantine", b"0081;x", False)])
    u.dosya(2, "empty.txt", b"")
    u.dosya(2, "link.jpg", b"photo.jpg", kip=0o120777, tip=b"slnkrhap")
    s = u.klasor(2, "Sub")
    u.dosya(s, "tagged.txt", b"in a folder", oz=[("com.example.note", b"x", False)])
    return u.bitir()


def main(folder, hfs):
    os.makedirs(folder, exist_ok=True)

    def put(name, data):
        with open(os.path.join(folder, name), "wb") as f:
            f.write(data)
    v = mac_data()
    bad = denetle.birim_denetle(v)
    if bad:
        sys.exit(f"the generator made a damaged image: {bad[:3]}")
    put("macdata.img", v)
    dirty = bytearray(v)                                                # not ejected properly
    struct.pack_into(">I", dirty, 1024 + 4, struct.unpack_from(">I", dirty, 1024 + 4)[0] & ~(1 << 8))
    put("dirty.img", dirty)
    with open(os.path.join(hfs, "kucuk.img"), "rb") as f:
        small = f.read()
    z = [dmg_make.ZLIB]
    put("dmg_badcrc.dmg", dmg_make.dmg(small, z, wrong_crc=True))
    put("dmg_ignore.dmg", dmg_make.dmg(small, z, ignore=True))          # the checksum counts ignored parts as zeros
    put("dmg_unknown.dmg", dmg_make.dmg(small, z, ignore=True, wrong_crc=True))     # it does not: nothing can be said
    put("dmg_part.dmg", dmg_make.dmg(small, z, split=333, ignore=True, wrong_crc=(False, True)))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
