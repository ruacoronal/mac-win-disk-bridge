"""APFS test imajı üretici. Okuyucudan bağımsız yazıldı; yalnızca sınama içindir."""
import hashlib
import json
import os
import random
import struct
import sys
import unicodedata

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from imaj_uret import zlib_kaynak, gpt_sar

B = 4096
ESKI, YENI = 5, 9           # işlem numaraları
NS = 1600000000 * 10**9


def saglama(b):
    """Fletcher-64, mod 2^32-1."""
    m = 0xFFFFFFFF
    x = y = 0
    for (w,) in struct.iter_unpack("<I", b[8:]):
        x = (x + w) % m
        y = (y + x) % m
    c1 = m - (x + y) % m
    c2 = m - (x + c1) % m
    return struct.pack("<II", c1, c2)


def nesne(no, islem, tur, alt, govde):
    b = bytearray(B)
    struct.pack_into("<QQII", b, 8, no, islem, tur, alt)
    b[32:32 + len(govde)] = govde
    assert len(b) == B
    b[:8] = saglama(bytes(b))
    return bytes(b)


def dugum(no, islem, tur, alt, kat, kok, kayitlar, sabit=None, bilgi=None):
    """kayitlar: (anahtar, değer). sabit: (anahtar boyu, değer boyu)."""
    son = B - (40 if kok else 0)
    n = len(kayitlar)
    toc_boy = (n * (4 if sabit else 8) + 63) // 64 * 64
    toc, a, d = b"", b"", b""
    for k, v in kayitlar:
        d = v + d
        if sabit:
            toc += struct.pack("<HH", len(a), len(d))
        else:
            toc += struct.pack("<HHHH", len(a), len(k), len(d), len(v))
        a += k
    govde = bytearray(B - 32)
    bayrak = (1 if kok else 0) | (2 if kat == 0 else 0) | (4 if sabit else 0)
    struct.pack_into("<HHIHHHHHHHH", govde, 0, bayrak, kat, n, 0, toc_boy, len(a), 0, 0xFFFF, 0, 0xFFFF, 0)
    x = 24
    govde[x:x + len(toc)] = toc
    x += toc_boy
    assert x + len(a) + len(d) <= son - 32, "düğüm taştı"
    govde[x:x + len(a)] = a
    govde[son - 32 - len(d):son - 32] = d
    if kok:
        struct.pack_into("<IIIIIIQQ", govde, B - 32 - 40, *bilgi)
    return nesne(no, islem, tur, alt, bytes(govde))


class Kap:
    def __init__(self, blok_sayisi=8192):
        self.n = blok_sayisi
        self.b = {}
        self.sonraki = 64           # 0..63: üst blok, denetim alanı ve yönetici
        self.no = 1024
        self.birimler = []

    def yer(self, adet=1):
        s = self.sonraki
        self.sonraki += adet
        assert self.sonraki <= self.n, "imaj doldu"
        return s

    def yeni_no(self):
        self.no += 1
        return self.no

    def koy(self, blok, veri):
        self.b[blok] = veri

    def harita(self, girdiler):
        """Fiziksel nesne haritası; girdiler: (no, islem, bayrak, blok)."""
        kay = [(struct.pack("<QQ", n, x), struct.pack("<IIQ", f, B, p)) for n, x, f, p in sorted(girdiler)]
        yaprak = [kay[i:i + 100] for i in range(0, len(kay), 100)] or [[]]
        bilgi = lambda dugumler: (0x10, B, 16, 16, 16, 16, len(kay), dugumler)
        kok = self.yer()
        if len(yaprak) == 1:
            self.koy(kok, dugum(kok, YENI, 0x40000002, 0x0B, 0, True, yaprak[0], (16, 16), bilgi(1)))
        else:
            ust = []
            for y in yaprak:
                p = self.yer()
                self.koy(p, dugum(p, YENI, 0x40000003, 0x0B, 0, False, y, (16, 16)))
                ust.append((y[0][0], struct.pack("<Q", p)))
            self.koy(kok, dugum(kok, YENI, 0x40000002, 0x0B, 1, True, ust, (16, 16), bilgi(len(yaprak) + 1)))
        p = self.yer()
        self.koy(p, nesne(p, YENI, 0x4000000B, 0, struct.pack("<IIIIQQQIIQQ", 1, 0, 0x40000002, 0x40000002, kok,
                                                              0, 0, 0, 0, 0, 0)))
        return p

    def bitir(self, bos=1234, bozuk_yeni=False, uyumsuz=2):
        giris = []
        for v in self.birimler:
            no = self.yeni_no()
            v.no = no
            p = self.yer()
            self.koy(p, v.ust_blok(no))
            giris.append((no, YENI, 0, p))
            # aynı nesnenin eski ve gelecekteki sürümleri: seçilmemeli
            giris.append((no, ESKI, 0, 1))
        h = self.harita(giris)
        yon = 1030000
        s = bytearray(B - 32)
        struct.pack_into("<IIIIQQIIQ", s, 0, B, 32768, 126, 507, self.n, 1, 1, 0, bos)
        self.koy(40, nesne(yon, YENI, 0x80000005, 0, bytes(s)))

        def ust(islem, harita, indeks):
            u = bytearray(B - 32)
            u[:4] = b"NXSB"
            struct.pack_into("<IQQQQ", u, 4, B, self.n, 0, 0, uyumsuz)
            u[40:56] = bytes(range(16))
            struct.pack_into("<QQIIQQIIIIII", u, 56, self.no + 1, islem + 1, 8, 24, 1, 9, 4, 1, indeks, 2, 0, 1)
            struct.pack_into("<QQQII", u, 120, yon, harita, 0, 0, 100)
            for i, v in enumerate(self.birimler):
                struct.pack_into("<Q", u, 152 + 8 * i, v.no)
            return nesne(1, islem, 0x80000001, 0, bytes(u))

        def esleme(islem, blok):
            return nesne(blok, islem, 0x4000000C, 0, struct.pack("<II", 1, 1)
                         + struct.pack("<IIIIQQQ", 0x80000005, 0, B, 0, 0, yon, 40))
        # Denetim alanı 1..8: eski çift 1-2, yeni çift 3-4
        self.koy(1, esleme(ESKI, 1))
        self.koy(2, ust(ESKI, 63, 0))           # eski haritanın yeri çöp: kullanılırsa hata verir
        self.koy(3, esleme(YENI, 3))
        self.koy(4, ust(YENI, h, 2))
        self.koy(0, ust(ESKI, 63, 0))
        if bozuk_yeni:                          # yarım yazılmış daha yeni nokta atlanmalı
            y = bytearray(ust(YENI + 5, 63, 4))
            y[2000] ^= 1
            self.koy(6, bytes(y))
        imaj = bytearray(self.n * B)
        for p, v in self.b.items():
            imaj[p * B:p * B + len(v)] = v
        return bytes(imaj)


class Birim:
    def __init__(self, kap, ad, karmali=True, rol=0, sifreli=False, muhurlu=False, ilk_no=16, parcali_agac=False):
        self.kap, self.ad, self.karmali, self.rol = kap, ad, karmali, rol
        self.sifreli, self.muhurlu, self.parcali_agac = sifreli, muhurlu, parcali_agac
        self.kay = []
        self.sayac = ilk_no
        self.beklenen = {}
        self.yollar = {2: ""}
        kap.birimler.append(self)
        self._dugum(1, 1, 0o40755, 0)
        self._dugum(2, 1, 0o40755, 0)

    def _k(self, no, tur, ek, deger, sira=()):
        self.kay.append(((no, tur) + tuple(sira), struct.pack("<Q", tur << 60 | no) + ek, deger))

    def _dugum(self, no, ust, kip, akis, boyut=None, bsd=0, ic=0, bagli=1):
        d = struct.pack("<QQQQQQQiIIIIIHHQ", ust, akis or no, NS, NS + 5 * 10**9, NS, NS, ic, bagli, 0, 0, bsd,
                        501, 20, kip, 0, 0)
        assert len(d) == 92
        alan = [(4, 2, "ad".encode() + b"\0")]      # ad alanı: hizalama sınanır
        if boyut is not None:
            alan.append((8, 0x20, struct.pack("<QQQQQ", boyut, (boyut + B - 1) // B * B, 0, 0, 0)))
        x = b"".join(struct.pack("<BBH", t, f, len(v)) for t, f, v in alan)
        v = b"".join(v + b"\0" * (-len(v) % 8) for _, _, v in alan)
        self._k(no, 3, b"", d + struct.pack("<HH", len(alan), len(v)) + x + v)

    def _girdi(self, ust, ad, no, tur):
        u = unicodedata.normalize("NFD", ad).encode() + b"\0"
        karma = int.from_bytes(hashlib.md5(u).digest()[:3], "little") & 0x3FFFFF
        if self.karmali:
            ek, sira = struct.pack("<I", karma << 10 | len(u)) + u, (karma, u)
        else:
            ek, sira = struct.pack("<H", len(u)) + u, (u,)
        self._k(ust, 9, ek, struct.pack("<QQH", no, NS, tur), sira)

    def _no(self):
        self.sayac += 1
        return self.sayac

    def klasor(self, ust, ad):
        no = self._no()
        self._dugum(no, ust, 0o40755, 0)
        self._girdi(ust, ad, no, 4)
        self.yollar[no] = self.yollar[ust] + "/" + ad
        self.beklenen[self.yollar[no] + "/"] = ""
        return no

    def _akis(self, no, veri, parca, seyrek=()):
        """Veriyi 'parca' blokluk uzantılara böler; 'seyrek' blokları yazmaz."""
        n = (len(veri) + B - 1) // B
        i = 0
        while i < n:
            if i in seyrek:
                j = i
                while j < n and j in seyrek:
                    j += 1
                if i % 2 == 0:              # boşluk kaydı; tek olanlar kayıtsız bırakılır
                    self._k(no, 8, struct.pack("<Q", i * B), struct.pack("<QQQ", (j - i) * B, 0, 0), (i,))
                i = j
                continue
            j = i
            while j < n and j - i < parca and j not in seyrek:
                j += 1
            p = self.kap.yer(j - i + (1 if parca < n else 0))
            d = veri[i * B:j * B]
            self.kap.koy(p, d + b"\xEE" * (-len(d) % B))    # artık baytlar içerikte görünmemeli
            self._k(no, 8, struct.pack("<Q", i * B), struct.pack("<QQQ", (j - i) * B, p, 0), (i,))
            i = j

    def dosya(self, ust, ad, veri=b"", parca=10**6, seyrek=(), ayri_akis=False, bsd=0, ozellik=(), beklenen=None):
        no = self._no()
        akis = self._no() if ayri_akis else no      # kopyalanmış (clone) dosyada akış numarası farklıdır
        if veri:
            self._akis(akis, veri, parca, seyrek)
        self._dugum(no, ust, 0o100644, akis, len(veri) if veri or not ozellik else None, bsd, 0x200 if seyrek else 0)
        for a, icerik, akista in ozellik:
            u = a.encode() + b"\0"
            if akista:
                x = self._no()
                self._akis(x, icerik, 3)
                v = struct.pack("<HHQQQQQQ", 1, 48, x, len(icerik), (len(icerik) + B - 1) // B * B, 0, 0, 0)
            else:
                v = struct.pack("<HH", 2, len(icerik)) + icerik
            self._k(no, 4, struct.pack("<H", len(u)) + u, v, (u,))
        self._girdi(ust, ad, no, 8)
        self._bekle(ust, ad, veri if beklenen is None else beklenen)
        return no

    def _bekle(self, ust, ad, veri):
        self.beklenen[self.yollar[ust] + "/" + unicodedata.normalize("NFC", ad)] = \
            veri if isinstance(veri, str) else "%d %s" % (len(veri), hashlib.sha256(veri).hexdigest())

    def bag(self, ust, ad, no, veri):
        self._girdi(ust, ad, no, 8)
        self._bekle(ust, ad, veri)

    def sembolik(self, ust, ad, hedef):
        no = self._no()
        self._dugum(no, ust, 0o120755, no)
        u = b"com.apple.fs.symlink\0"
        self._k(no, 4, struct.pack("<H", len(u)) + u, struct.pack("<HH", 6, len(hedef) + 1) + hedef.encode() + b"\0", (u,))
        self._girdi(ust, ad, no, 10)
        self.beklenen[self.yollar[ust] + "/" + ad] = "BAG"

    def agac(self):
        self.kay.sort(key=lambda x: x[0])
        kat, liste, giris, sayi = 0, [(k, v) for _, k, v in self.kay], [], 0
        while True:
            gruplar, g, boy = [], [], 0
            for k, v in liste:
                if g and boy + len(k) + len(v) + 8 > (B - 56 - 40 - 64) * (0.6 if self.parcali_agac else 1):
                    gruplar.append(g)
                    g, boy = [], 0
                g.append((k, v))
                boy += len(k) + len(v) + 8
            gruplar.append(g)
            kok = len(gruplar) == 1
            ust = []
            for g in gruplar:
                no, p = self.kap.yeni_no(), self.kap.yer()
                sayi += 1
                bilgi = (0, B, 0, 0, max(len(k) for k, _ in self_kay(self)), max(len(v) for _, v in self_kay(self)),
                         len(self.kay), sayi) if kok else None
                self.kap.koy(p, dugum(no, YENI, 2 if kok else 3, 0x0E, kat, kok, g, None, bilgi))
                giris.append((no, YENI, 0, p))
                if no % 3 == 0:
                    giris.append((no, ESKI, 0, 63))         # eski sürüm: seçilmemeli
                if no % 5 == 0:
                    giris.append((no, YENI + 3, 0, 63))     # gelecekteki sürüm: seçilmemeli
                ust.append((g[0][0], struct.pack("<Q", no)))
            if kok:
                self.kat = kat
                return no, self.kap.harita(giris)
            liste, kat = ust, kat + 1

    def ust_blok(self, no):
        kok, harita = (0, 0) if self.sifreli or self.muhurlu else self.agac()
        u = bytearray(B - 32)
        u[:4] = b"APSB"
        struct.pack_into("<IQQQ", u, 4, 0, 2, 0, (1 if self.karmali else 0) | (0x20 if self.muhurlu else 0))
        struct.pack_into("<IIIQQ", u, 84, 2, 0x40000002, 0x40000002, harita, kok)
        struct.pack_into("<Q", u, 232, 8 if self.sifreli else 1)
        a = self.ad.encode() + b"\0"
        u[672:672 + len(a)] = a
        struct.pack_into("<H", u, 932, self.rol)
        return nesne(no, YENI, 0x0D, 0, bytes(u))


def self_kay(b):
    return [(k, v) for _, k, v in b.kay]


def doldur(v, R, cok=1500):
    b = v.klasor(2, "Belgeler")
    v.dosya(b, "büyük.bin", R.randbytes(3000001), parca=100)
    v.dosya(b, "parçalı.bin", R.randbytes(200 * B + 7), parca=1)
    s = bytearray(R.randbytes(40 * B + 100))
    bosluk = set(range(4, 9)) | set(range(15, 21)) | {40}
    for i in bosluk:
        s[i * B:(i + 1) * B] = b"\0" * len(s[i * B:(i + 1) * B])
    v.dosya(b, "seyrek.dat", bytes(s), seyrek=bosluk)
    v.dosya(b, "boş.txt")
    v.dosya(b, "kopya.bin", R.randbytes(9000), ayri_akis=True)
    v.dosya(b, "tam blok", R.randbytes(2 * B))
    c = v.klasor(2, "Çok Dosya")
    for i in range(cok):
        v.dosya(c, f"Dosya {i:05d} {'x' * (i % 60)}.txt", b"y" * (i % 7 * 11))
    k = v.klasor(2, "Sıkışık")
    d = lambda y, n, ek=b"": ("com.apple.decmpfs", b"fpmc" + struct.pack("<IQ", y, n) + ek, False)
    import zlib
    v.dosya(k, "tür3", bsd=0x20, ozellik=[d(3, 5000, zlib.compress(b"s" * 5000))], beklenen=b"s" * 5000)
    v.dosya(k, "tür1", bsd=0x20, ozellik=[d(1, 5, b"selam")], beklenen=b"selam")
    veri = b"abcde" * 40000
    v.dosya(k, "tür4", bsd=0x20, ozellik=[("com.apple.ResourceFork", zlib_kaynak(veri), True), d(4, len(veri))],
            beklenen=veri)
    v.dosya(k, "tür8", bsd=0x20, ozellik=[("com.apple.ResourceFork", b"\0" * 600, True), d(8, 70000)], beklenen="HATA")
    v.dosya(k, "bulutta", bsd=0x40000000, beklenen="HATA")
    o = R.randbytes(500)
    no = v.dosya(2, "ortak1", o)
    v.bag(b, "ortak2", no, o)
    v.sembolik(2, "kısayol", "Belgeler")
    u = 2
    for i in range(12):
        u = v.klasor(u, f"iç {i} şĞİ 日本 😀")
    v.dosya(u, "derin.txt", b"derin")


def uret(dizin):
    os.makedirs(dizin, exist_ok=True)

    def yaz(ad, kap, sar=None, **k):
        v = kap.bitir(**k)
        with open(f"{dizin}/{ad}.img", "wb") as f:
            f.write(sar(v) if sar else v)
        with open(f"{dizin}/{ad}.json", "w", encoding="utf-8") as f:
            json.dump({b.ad: b.beklenen for b in kap.birimler
                       if not b.sifreli and not b.muhurlu and b.rol not in (4, 8, 16)}, f, ensure_ascii=False)
        print(ad, "agac katlari", [getattr(b, "kat", None) for b in kap.birimler])

    R = random.Random(7)
    k = Kap()
    doldur(Birim(k, "Mac Diski"), R)
    yaz("duz", k)
    k = Kap()
    doldur(Birim(k, "Duyarlı", karmali=False, parcali_agac=True), R)
    yaz("duyarli_gpt", k, gpt_sar, bozuk_yeni=True)
    k = Kap()
    Birim(k, "Preboot", rol=0x10)
    Birim(k, "Macintosh HD", rol=1, muhurlu=True)
    doldur(Birim(k, "Macintosh HD - Data", rol=0x40), R, 300)
    Birim(k, "VM", rol=8)
    Birim(k, "Gizli", sifreli=True)
    v = Birim(k, "İkinci", ilk_no=0x9_0000_0000)        # 32 bite sığmayan dosya numaraları
    doldur(v, R, 100)
    yaz("cok_birim", k)
    k = Kap(3000)
    v = Birim(k, "Yalnız")
    yaz("bos", k)


if __name__ == "__main__":
    uret(sys.argv[1])
