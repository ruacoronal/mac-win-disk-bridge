"""Writes volumes that were not ejected: part of the catalog is only correct in the journal.

  journal_clean.img   the volume as it should look
  journal_le.img      the same, but some blocks and the header exist only in the journal, which wraps around
  journal_be.img      as above, written by a PowerPC Mac
  journal_old.img     as journal_bad, but the disk itself is complete: it must open without the journal
  journal_bad.img     as journal_le, with one damaged byte in the journal: nothing of it may be used
  extras.img          files with a resource fork, Finder information and extended attributes

Shares no code with the program. Usage: python tests/journal_make.py <folder>
"""
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import denetle  # noqa: E402
import hfs_make  # noqa: E402

BLOK, SEKTOR = 4096, 512


def saglama(b):
    c = 0
    for x in b:
        c = ((c << 8) & 0xFFFFFFFF) ^ ((c + x) & 0xFFFFFFFF)
    return ~c & 0xFFFFFFFF


def islem(e, bloklar, blhdr, denetli):
    """One transaction: a block list header and the data of its blocks. Number None is a cancelled block."""
    kayit = [struct.pack(e + "QII", 0, 0, 0)]
    for no, d in bloklar:
        kayit.append(struct.pack(e + "QII", 0xFFFFFFFFFFFFFFFF if no is None else no, len(d), saglama(d) if denetli else 0))
    veri = b"".join(d for _, d in bloklar)
    bas = struct.pack(e + "HHIII", (blhdr - 16) // 16, len(kayit), blhdr + len(veri), 0, 1 if denetli else 0) + b"".join(kayit)
    bas = bas.ljust(blhdr, b"\0")
    c = saglama(bas[:32])
    return bas[:8] + struct.pack(e + "I", c) + bas[12:] + veri


def yarim_birak(v, e="<", bozuk=False, eski=False):
    v = bytearray(v)
    u32 = lambda o: struct.unpack_from(">I", v, o)[0]
    bilgi = u32(1024 + 12) * BLOK
    yer, boy = struct.unpack_from(">QQ", v, bilgi + 36)
    kat, adet = u32(1024 + 272 + 16) * BLOK, u32(1024 + 272 + 20)
    secilen = [kat + i * BLOK for i in range(1, adet, max(1, adet // 9))]
    asil = [(k // SEKTOR, bytes(v[k:k + BLOK])) for k in secilen]
    baslik = (1024 // SEKTOR, bytes(v[1024:1536]))
    blhdr = 4096
    # First group: rubbish for blocks that the second group corrects; the order matters.
    t1 = islem(e, [(no, b"\xAA" * BLOK) for no, _ in asil[:3]] + [(None, b"\xBB" * BLOK)] + asil[3:5], blhdr, True)
    t2 = islem(e, asil[:3] + asil[5:] + [baslik], blhdr, False)
    akis, alan = t1 + t2, boy - SEKTOR
    assert len(akis) < alan
    bas = boy - 3 * SEKTOR                      # the first header already runs over the end
    g = bytearray(boy)
    for i in range(0, len(akis), SEKTOR):
        o = bas + i
        if o >= boy:
            o -= alan
        g[o:o + SEKTOR] = akis[i:i + SEKTOR]
    son = bas + len(akis) - alan
    h = struct.pack(e + "IIQQQIIII", 0x4A4E4C78, 0x12345678, bas, son, boy, blhdr, 0, SEKTOR, 7)
    h = h[:36] + struct.pack(e + "I", saglama(h[:36] + bytes(4) + h[40:44])) + h[40:]
    g[:len(h)] = h
    if bozuk:
        g[SEKTOR + 9000] ^= 1
    v[yer:yer + boy] = g
    for k in secilen if not eski else []:
        v[k:k + BLOK] = b"\0" * BLOK
    struct.pack_into(">I", v, 1024 + 4, u32(1024 + 4) & ~(1 << 8))
    struct.pack_into(">I", v, 1024 + 32, 1)
    return bytes(v)


def ekler():
    u = hfs_make.Kayitli(blok_sayisi=900)
    dizi = lambda n, k: bytes(i * k % 251 for i in range(n))
    u.dosya(2, "font", b"data", tip=b"FFILDMOV", kaynak=dizi(70000, 7),
            oz=[("com.example.big", dizi(9000, 3), True), ("com.example.note", b"merhaba", False),
                ("com.apple.quarantine", b"0081;x", False)])
    u.dosya(2, "plain", b"nothing special")
    return u.bitir()


def uret(d):
    os.makedirs(d, exist_ok=True)
    temiz = hfs_make.ornek(n=300, blok=1500, temiz_gunluk=True, gunluk_blok=40)[0]
    for ad, v in (("journal_clean", temiz), ("journal_le", yarim_birak(temiz)), ("journal_be", yarim_birak(temiz, ">")),
                  ("journal_bad", yarim_birak(temiz, bozuk=True)),
                  ("journal_old", yarim_birak(temiz, bozuk=True, eski=True)), ("extras", ekler())):
        if ad in ("journal_clean", "extras"):
            s = denetle.birim_denetle(v)
            if s:
                sys.exit(f"{ad}: the generator made a damaged image: {s[:3]}")
        with open(os.path.join(d, ad + ".img"), "wb") as f:
            f.write(v)


if __name__ == "__main__":
    uret(sys.argv[1])
