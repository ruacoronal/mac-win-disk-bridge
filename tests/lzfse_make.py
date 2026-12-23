"""LZVN and LZFSE encoders for the test images. Written for coverage of the formats, not for good compression.

The decoder in src/Lzfse.cs shares no code with this file, but both come from the same reading of the format;
data packed by Apple itself is tested by .github/workflows/macos.yml.
"""
import random
import struct

R = random.Random(9)


def eslesmeler(d, en_l, en_m, en_d, bas=0):
    """Greedy parse of d[bas:] into (literals, match length, distance); the last match length is 0."""
    s, son, i, harf = [], {}, 0, bas
    for i in range(max(0, bas - 5000), bas):
        son[d[i:i + 4]] = i
    i = bas
    while i < len(d):
        k = d[i:i + 4]
        j = son.get(k, -1) if len(k) == 4 else -1
        if j >= 0 and i - j <= en_d:
            n = 4
            while n < en_m and i + n < len(d) and d[j + n] == d[i + n]:
                n += 1
            s.append((d[harf:i], n, i - j))
            for x in range(i, min(i + n, i + 40)):
                son[d[x:x + 4]] = x
            i += n
            harf = i
        else:
            son[k] = i
            i += 1
            if i - harf == en_l:
                s.append((d[harf:i], 0, 1))
                harf = i
    if harf < len(d):
        s.append((d[harf:], 0, 1))
    return s


def lzvn(d):
    c, once = bytearray(), 0
    for harf, m, u in eslesmeler(d, 271, 271, 65535):
        while len(harf) > 3:                    # literals alone
            n = min(len(harf), 271 if R.random() < .5 else 15)
            c += (bytes([0xE0, n - 16]) if n >= 16 else bytes([0xE0 | n])) + harf[:n]
            harf = harf[n:]
        if not m:
            if harf:
                c += bytes([0xE0 | len(harf)]) + harf
            continue
        l, ilk = len(harf), min(m, 10)
        if m - ilk in (1, 2) and R.random() < .3:
            ilk = m - 3
        yollar = []
        if u == once and l:
            yollar.append(lambda: bytes([l << 6 | (ilk - 3) << 3 | 6]))
        if u < 1536 and not (l == 1 and ilk > 8) and not (l == 2 and ilk > 6) and not (l == 3 and ilk > 4):
            yollar.append(lambda: bytes([l << 6 | (ilk - 3) << 3 | u >> 8, u & 255]))
        if not (l == 1 and ilk > 8) and not (l == 2 and ilk > 6) and not (l == 3 and ilk > 4):
            yollar.append(lambda: bytes([l << 6 | (ilk - 3) << 3 | 7]) + struct.pack("<H", u))
        if u < 16384:
            orta = min(m, 34)
            yollar.append(lambda: bytes([0xA0 | l << 3 | (orta - 3) >> 2]) + struct.pack("<H", u << 2 | (orta - 3) & 3))
        gecerli = [y() for y in yollar]
        gecerli = [g for g in gecerli if not (g[0] & 7 == 6 and (0x70 <= g[0] < 0x80 or 0xA0 <= g[0] < 0xC0 or g[0] >= 0xD0))]
        if not gecerli:                         # this literal and match length only fit together separately
            c += bytes([0xE0 | l]) + harf
            harf, l = b"", 0
            gecerli = [bytes([(ilk - 3) << 3 | 7]) + struct.pack("<H", u)]
        g = R.choice(gecerli)
        ilk = (((g[0] & 7) << 2 | g[1] & 3) + 3) if 0xA0 <= g[0] < 0xC0 else (g[0] >> 3 & 7) + 3
        c += g + harf
        once, m = u, m - ilk
        while m:                                # the rest of the match with the same distance
            n = min(m, 271 if R.random() < .6 else 15)
            c += bytes([0xF0, n - 16]) if n >= 16 else bytes([0xF0 | n])
            m -= n
        if R.random() < .05:
            c.append(R.choice((0x0E, 0x16)))    # does nothing
    return bytes(c) + b"\x06" + bytes(7)


L_EK = [0] * 16 + [2, 3, 5, 8]
M_EK = [0] * 16 + [3, 5, 8, 11]
D_EK = [i // 4 for i in range(64)]


def taban(ek):
    s = [0]
    for e in ek[:-1]:
        s.append(s[-1] + (1 << e))
    return s


def simge(v, ek, tb):
    i = max(i for i, t in enumerate(tb) if t <= v)
    assert v - tb[i] < 1 << ek[i]
    return i, v - tb[i], ek[i]


def olcekle(sayi, durum):
    """Frequencies that add up to the number of states; every symbol in use gets at least one."""
    toplam = sum(sayi)
    if not toplam:
        return sayi
    f = [max(1, x * durum // toplam) if x else 0 for x in sayi]
    while sum(f) != durum:
        i = max(range(len(f)), key=lambda i: f[i])
        f[i] += 1 if sum(f) < durum else -1
    return f


def cozum(f, durum):
    """state -> (symbol, bits, base of the next state)"""
    t = []
    for s, n in enumerate(f):
        for x in range(n, 2 * n):               # the n states of a symbol cover n..2n-1 scaled up to the table
            k = 0
            while x << k < durum:
                k += 1
            t.append((s, k, (x << k) - durum))
    return t


class Bitler:
    def __init__(self):
        self.v, self.n = 0, 0

    def koy(self, v, n):
        self.v |= v << self.n
        self.n += n

    def bitir(self):
        boy = (self.n + 7) // 8
        return self.v.to_bytes(boy, "little"), boy * 8 - self.n


class Kodlayici:
    """Runs the state machine backwards: which state decodes this symbol and then continues in self.durum?"""

    def __init__(self, f, durum):
        self.durum, self.ters = 0, {}
        for i, (s, k, t) in enumerate(cozum(f, durum)):
            for x in range(1 << k):
                self.ters[s, t + x] = i, x, k

    def koy(self, s, c):
        i, x, k = self.ters[s, self.durum]
        c.koy(x, k)
        self.durum = i


def siklik_yaz(f):
    c = Bitler()
    for x in f:
        if x == 0: c.koy(0, 2)
        elif x == 1: c.koy(2, 2)
        elif x == 2: c.koy(1, 3)
        elif x == 3: c.koy(5, 3)
        elif x < 8: c.koy(3 | (x - 4) << 3, 5)
        elif x < 24: c.koy(7 | (x - 8) << 4, 8)
        else: c.koy(15 | (x - 24) << 4, 14)
    return c.bitir()[0]


def bvx2(d, bas, son):
    e = eslesmeler(d[:son], 315, 2359, 262139, bas)
    harf = b"".join(h for h, _, _ in e)
    harf += harf[-1:] * (-len(harf) % 4) if harf else b""
    lt, mt, dt = taban(L_EK), taban(M_EK), taban(D_EK)
    uclu, once = [], 0
    for h, m, u in e:
        uclu.append((simge(len(h), L_EK, lt), simge(m, M_EK, mt), simge(0 if u == once else u, D_EK, dt)))
        once = u
    f = []
    for j, (n, durum) in enumerate(((20, 64), (20, 64), (64, 256))):
        say = [0] * n
        for x in uclu:
            say[x[j][0]] += 1
        f.append(olcekle(say, durum))
    say = [0] * 256
    for x in harf:
        say[x] += 1
    f.append(olcekle(say, 1024))
    hk, hc = [Kodlayici(f[3], 1024) for _ in range(4)], Bitler()
    for i in range(len(harf) - 1, -1, -1):
        hk[i % 4].koy(harf[i], hc)
    ek, ec = [Kodlayici(f[0], 64), Kodlayici(f[1], 64), Kodlayici(f[2], 256)], Bitler()
    for x in reversed(uclu):
        for j in (2, 1, 0):
            s, v, n = x[j]
            ec.koy(v, n)
            ek[j].koy(s, ec)
    hb, hbos = hc.bitir()
    eb, ebos = ec.bitir()
    fb = siklik_yaz(f[0] + f[1] + f[2] + f[3])
    v0 = len(harf) | len(hb) << 20 | len(uclu) << 40 | (7 - hbos) << 60
    v1 = sum(k.durum << 10 * i for i, k in enumerate(hk)) | len(eb) << 40 | (7 - ebos) << 60
    v2 = 32 + len(fb) | ek[0].durum << 32 | ek[1].durum << 42 | ek[2].durum << 52
    return b"bvx2" + struct.pack("<IQQQ", son - bas, v0, v1, v2) + fb + hb + eb


def lzfse(d, tur=None):
    """Blocks of up to 20,000 bytes; matches reach back into earlier blocks. tur: only this kind of block."""
    c = b""
    for i, bas in enumerate(range(0, len(d), 20000)):
        son = min(len(d), bas + 20000)
        t = tur or ("bvx2", "bvx2", "bvx-", "bvxn")[i % 4]
        if t == "bvx2":
            c += bvx2(d, bas, son)
        elif t == "bvx-":
            c += b"bvx-" + struct.pack("<I", son - bas) + d[bas:son]
        else:
            z = lzvn(d[bas:son])
            c += b"bvxn" + struct.pack("<II", son - bas, len(z)) + z
    return c + b"bvx$"


def kaynak(d, sikistir, ham):
    """Resource fork of decmpfs types 8 and 12: a table of offsets, then one piece per 64 KB."""
    p = []
    for i in range(0, len(d), 65536):
        x = d[i:i + 65536]
        z = sikistir(x)
        p.append(z if len(z) < len(x) else ham + x)
    o = 4 * (len(p) + 1)
    tablo = [o]
    for z in p:
        o += len(z)
        tablo.append(o)
    return struct.pack(f"<{len(tablo)}I", *tablo) + b"".join(p)


def ornekler():
    """(name, decmpfs type, content, inline data, resource fork)"""
    r = random.Random(12)
    soz = [bytes(r.choices(b"abcdefghijkl", k=r.randint(2, 9))) for _ in range(300)]
    metin = b" ".join(r.choices(soz, k=40000))
    karisik = b"".join(r.randbytes(700) + b"q" * r.randint(1, 3000) for _ in range(60))
    s = []
    for ad, d in (("metin", metin), ("karisik", karisik), ("rastgele", r.randbytes(70000)), ("sifir", bytes(150000))):
        s.append((ad + "-lzvn", 8, d, b"", kaynak(d, lzvn, b"\x06")))
        s.append((ad + "-lzfse", 12, d, b"", kaynak(d, lzfse, b"\xFF")))
    kisa = metin[:3000]
    s += [("kisa-lzvn", 7, kisa, lzvn(kisa), b""), ("kisa-lzfse", 11, kisa, lzfse(kisa), b""),
          ("ham-lzvn", 7, b"selam", b"\x06selam", b""), ("ham-lzfse", 11, b"selam", b"\xFFselam", b""),
          ("tek-lzfse", 11, b"a" * 500, lzfse(b"a" * 500), b"")]
    return s
