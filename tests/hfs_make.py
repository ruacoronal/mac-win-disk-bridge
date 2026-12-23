"""Writes the HFS+ test images used by the write, mount and window tests.

Every image gets a .json file with its expected contents, so the program is compared with what the
generator put in, not with another reader. Usage: python tests/hfs_make.py <folder>
"""
import hashlib
import json
import os
import random
import sys
import unicodedata

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import denetle  # noqa: E402
import imaj_uret as iu  # noqa: E402
import lzfse_make  # noqa: E402

R = random.Random(3)


class Kayitli(iu.Uretici):
    """Uretici that also records what a correct reader must return."""

    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.yollar, self.beklenen = {2: ""}, {}

    def klasor(self, ust, ad):
        no = super().klasor(ust, ad)
        if ust in self.yollar and not ad.startswith("\0"):
            self.yollar[no] = self.yollar[ust] + "/" + unicodedata.normalize("NFC", ad)
            self.beklenen[self.yollar[no] + "/"] = ""
        return no

    def dosya(self, ust, ad, veri=b"", icerik=None, **k):
        no = super().dosya(ust, ad, veri, **k)
        if ust in self.yollar and not ad.startswith(".journal"):     # hidden from the comparison
            v = veri if icerik is None else icerik
            self.beklenen[self.yollar[ust] + "/" + unicodedata.normalize("NFC", ad)] = \
                f"{len(v)} {hashlib.sha256(v).hexdigest()}"
        return no


def ornek(n=700, blok=4000, **k):
    u = Kayitli(blok_sayisi=blok)
    doldur(u, n)
    return u.bitir(**k), u.beklenen


def doldur(u, n):
    b = u.klasor(2, "Belgeler")
    u.dosya(b, "büyük.bin", R.randbytes(900001))
    u.dosya(b, "parçalı.bin", R.randbytes(27 * 4096 + 5), parcali=True)
    c = u.klasor(2, "Çok Dosya")
    for i in range(n):
        u.dosya(c, f"Dosya {i:04d}.txt", b"x" * (i % 50))
    s = u.klasor(2, "Sıkışık")
    acik = b"abc" * 9000
    for i in range(40):
        u.dosya(s, f"sıkı{i}", kaynak=iu.zlib_kaynak(acik), decmpfs=(4, 27000, b""), icerik=acik)
    u.dosya(b, "delik.bin", R.randbytes(150 * 4096), parcali=True)      # leaves one-block holes
    oz = u.klasor(2, "\0\0\0\0HFS+ Private Data")
    u.dosya(oz, "iNode77", b"ortak", ozel=2)
    for ad in ("sabit1", "sabit2"):
        u.dosya(2, ad, ozel=77, tip=b"hlnkhfs+", icerik=b"ortak")


def sikisik():
    u = Kayitli(blok_sayisi=900)
    for ad, tur, veri, ek, kaynak in lzfse_make.ornekler():
        u.dosya(2, ad, kaynak=kaynak, decmpfs=(tur, len(veri), ek), icerik=veri)
    return u.bitir(), u.beklenen


def uret(d):
    os.makedirs(d, exist_ok=True)
    for ad, (v, bek), sar in (
            ("dolu_dugum", ornek(), None), ("bos_dugum", ornek(bos_dugum=30), None),
            ("hfsx", ornek(ikili=True, imza=b"HX", bos_dugum=3), None),
            ("gunluk", ornek(temiz_gunluk=True), None),
            ("mbr", ornek(n=20), iu.mbr_sar), ("gpt", ornek(n=20), iu.gpt_sar), ("kucuk", ornek(n=5, blok=900), None),
            ("sikisik", sikisik(), None)):
        sorun = denetle.birim_denetle(v)
        if sorun:
            sys.exit(f"{ad}: the generator made a damaged image: {sorun[:3]}")
        with open(f"{d}/{ad}.img", "wb") as f:
            f.write(sar(v) if sar else v)
        with open(f"{d}/{ad}.json", "w", encoding="utf-8") as f:
            json.dump({"Test Diski": bek}, f, ensure_ascii=False)


if __name__ == "__main__":
    uret(sys.argv[1])
