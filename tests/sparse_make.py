"""Writes buyuk.sparse: an HFS+ volume larger than 4 GB whose files lie beyond the 4 GB mark.

Only pages that hold data are stored: "SPARSE01", length (8 bytes), then (offset, 4096 bytes) pages.
Usage: python tests/sparse_make.py <folder>
"""
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import denetle  # noqa: E402
import hfs_make  # noqa: E402

SAYFA = 4096


class Seyrek:
    """Behaves like a huge bytearray for the slices that the generator and the checker use."""

    def __init__(self, boy):
        self.boy, self.s = boy, {}

    def __len__(self):
        return self.boy

    def _aralik(self, k):
        return k.indices(self.boy)[:2]

    def __setitem__(self, k, v):
        bas, son = self._aralik(k)
        assert son - bas == len(v)
        i = 0
        while i < len(v):
            no, o = divmod(bas + i, SAYFA)
            n = min(SAYFA - o, len(v) - i)
            p = self.s.setdefault(no, bytearray(SAYFA))
            p[o:o + n] = v[i:i + n]
            i += n

    def __getitem__(self, k):
        if isinstance(k, int):
            return self[k:k + 1][0]
        bas, son = self._aralik(k)
        b = bytearray()
        while bas < son:
            no, o = divmod(bas, SAYFA)
            n = min(SAYFA - o, son - bas)
            b += self.s[no][o:o + n] if no in self.s else bytes(n)
            bas += n
        return bytes(b)


def yaz(yol, d):
    with open(yol, "wb") as f:
        f.write(b"SPARSE01" + struct.pack("<q", len(d)))
        for no in sorted(d.s):
            if any(d.s[no]):
                f.write(struct.pack("<q", no * SAYFA) + d.s[no])


def oku(yol):
    with open(yol, "rb") as f:
        b = f.read()
    d = Seyrek(struct.unpack_from("<q", b, 8)[0])
    for i in range(16, len(b), 8 + SAYFA):
        d.s[struct.unpack_from("<q", b, i)[0] // SAYFA] = bytearray(b[i + 8:i + 8 + SAYFA])
    return d


def uret(yol):
    u = hfs_make.Kayitli(blok_sayisi=8)
    u.toplam = 1_150_000                    # 4.4 GB in 4 KB blocks
    u.alan = Seyrek(u.toplam * SAYFA)
    u.dolu = {0, u.toplam - 1}
    u.sonraki = 1_060_000                   # beyond 4 GB
    hfs_make.doldur(u, 200)
    u.bitir(ham=True)
    s = denetle.birim_denetle(u.alan)
    if s:
        sys.exit(f"the generator made a damaged image: {s[:3]}")
    yaz(yol, u.alan)


if __name__ == "__main__":
    os.makedirs(sys.argv[1], exist_ok=True)
    uret(os.path.join(sys.argv[1], "buyuk.sparse"))
