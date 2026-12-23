"""Testler için küçük HFS+ imajları üretir. Okuyucunun kodunu kullanmaz."""
import struct
import unicodedata
import zlib

BLOK = 4096
EPOCH = 2082844800
ZAMAN = 1_600_000_000


def u16(s):
    return s.encode("utf-16-be")


def katla(s):
    """HFS+ ad sıralaması: ASCII ve temel Kiril/Yunan büyük harfleri küçülür."""
    c = [ord(x) for x in s]
    return [0xFFFF if x == 0 else x + 32 if 65 <= x <= 90 or 0x410 <= x <= 0x42F
            or 0x391 <= x <= 0x3A9 else x for x in c]


def ad_alani(s):
    return struct.pack(">H", len(u16(s)) // 2) + u16(s)


def catal(boyut, parcalar):
    b = struct.pack(">QII", boyut, 0, sum(a for _, a in parcalar))
    for i in range(8):
        b += struct.pack(">II", *(parcalar[i] if i < len(parcalar) else (0, 0)))
    return b


def dugum(tur, yukseklik, kayitlar, ileri=0, geri=0, boy=BLOK):
    b = struct.pack(">IIbBHH", ileri, geri, tur, yukseklik, len(kayitlar), 0)
    ofs = []
    for k in kayitlar:
        ofs.append(len(b))
        b += k
    ofs.append(len(b))
    son = struct.pack(f">{len(ofs)}H", *reversed(ofs))
    assert len(b) + len(son) <= boy
    return b + bytes(boy - len(b) - len(son)) + son


def agac(kayitlar, en_uzun, oznitelik, bos=0, tur=0xCF):
    """kayitlar: sıralı [(anahtar_baytlari, govde)]"""
    def kayit(a, g):
        b = struct.pack(">H", len(a)) + a
        return b + bytes(len(b) & 1) + g + bytes(len(g) & 1)

    def grupla(liste):
        gruplar, boy = [[]], 14
        for a, g in liste:
            k = kayit(a, g)
            if gruplar[-1] and boy + len(k) + 2 * (len(gruplar[-1]) + 2) > BLOK:
                gruplar.append([])
                boy = 14
            gruplar[-1].append((a, k))
            boy += len(k)
        return gruplar

    dugumler, seviye, yukseklik, kok = [None], kayitlar, 1, 0
    ilk = son = 0
    while kayitlar:
        gruplar = grupla(seviye)
        bas = len(dugumler)
        for i, g in enumerate(gruplar):
            dugumler.append(dugum(-1 if yukseklik == 1 else 0, yukseklik,
                                  [k for _, k in g],
                                  bas + i + 1 if i + 1 < len(gruplar) else 0,
                                  bas + i - 1 if i else 0))
        if yukseklik == 1:
            ilk, son = bas, len(dugumler) - 1
        if len(gruplar) == 1:
            kok = bas
            break
        seviye = [(g[0][0], struct.pack(">I", bas + i)) for i, g in enumerate(gruplar)]
        yukseklik += 1
    baslik = struct.pack(">HIIIIHHIIHIBBI", yukseklik if kayitlar else 0, kok,
                         len(kayitlar), ilk, son, BLOK, en_uzun, len(dugumler) + bos, bos, 0,
                         len(dugumler + [0] * bos) * BLOK, 0, tur, oznitelik) + bytes(64)
    harita = bit_haritasi(range(len(dugumler)), BLOK - 14 - 106 - 128 - 8)
    dugumler[0] = dugum(1, 0, [baslik, bytes(128), harita])
    return b"".join(dugumler) + bytes(bos * BLOK), yukseklik


def bit_haritasi(dolu, boy):
    h = bytearray(boy)
    for i in dolu:
        h[i >> 3] |= 0x80 >> (i & 7)
    return bytes(h)


class Uretici:
    def __init__(self, ad="Test Diski", blok_sayisi=4096):
        self.ad = ad
        self.toplam = blok_sayisi
        self.alan = bytearray(blok_sayisi * BLOK)
        self.sonraki = 2            # ilk bloklar birim başlığına ait
        self.cnid = 16
        self.katalog, self.tasma, self.ozler = [], [], []
        self.dolu = {0, blok_sayisi - 1}
        self.sayi = {}              # klasör -> [öğe, alt klasör]
        self._klasor_kaydi(1, ad, 2)

    def yer_ayir(self, veri, parcali=False):
        parcalar = []
        for i in range(0, len(veri), BLOK):
            p = veri[i:i + BLOK]
            self.alan[self.sonraki * BLOK:self.sonraki * BLOK + len(p)] = p
            if parcalar and not parcali:
                parcalar[-1] = (parcalar[-1][0], parcalar[-1][1] + 1)
            else:
                parcalar.append((self.sonraki, 1))
            self.dolu.add(self.sonraki)
            self.sonraki += 2 if parcali else 1
        return parcalar

    def _ekle(self, ust, ad, govde):
        ad = unicodedata.normalize("NFD", ad)
        self.katalog.append(((ust, katla(ad), ad),
                             struct.pack(">I", ust) + ad_alani(ad), govde))
        if ad and ust > 1:
            n = self.sayi.setdefault(ust, [0, 0])
            n[0] += 1
            n[1] += govde[1] == 1

    def _ortak(self, tur, bayrak, cnid, sayi, kip, ozel, sahip_bayrak, tip):
        z = ZAMAN + EPOCH
        return (struct.pack(">hHIIIIIII", tur, bayrak, sayi, cnid, z, z, z, z, 0)
                + struct.pack(">IIBBHI", 501, 20, 0, sahip_bayrak, kip, ozel)
                + tip.ljust(16, b"\0") + bytes(16) + struct.pack(">II", 0, 0))

    def _klasor_kaydi(self, ust, ad, cnid):
        self._ekle(ust, ad, self._ortak(1, 0, cnid, 0, 0o040755, 0, 0, b""))
        self._ekle(cnid, "", struct.pack(">hHI", 3, 0, ust) + ad_alani(unicodedata.normalize("NFD", ad)))

    def klasor(self, ust, ad):
        cnid, self.cnid = self.cnid, self.cnid + 1
        self._klasor_kaydi(ust, ad, cnid)
        return cnid

    def dosya(self, ust, ad, veri=b"", parcali=False, kip=0o100644, ozel=1, tip=b"",
              kaynak=b"", decmpfs=None, oz=()):
        cnid, self.cnid = self.cnid, self.cnid + 1
        p = self.yer_ayir(veri, parcali)
        kp = self.yer_ayir(kaynak)
        self._ekle(ust, ad, self._ortak(2, 2, cnid, 0, kip, ozel, 0x20 if decmpfs else 0, tip)
                   + catal(len(veri), p) + catal(len(kaynak), kp))
        self._ekle(cnid, "", struct.pack(">hHI", 4, 0, ust) + ad_alani(unicodedata.normalize("NFD", ad)))
        blok = 8
        while blok < len(p):
            grup = p[blok:blok + 8]
            grup += [(0, 0)] * (8 - len(grup))
            self.tasma.append(((cnid, 0, blok), struct.pack(">BBII", 0, 0, cnid, blok),
                               b"".join(struct.pack(">II", *x) for x in grup)))
            blok += 8
        if decmpfs:
            yontem, boyut, ek = decmpfs
            d = b"fpmc" + struct.pack("<IQ", yontem, boyut) + ek
            # Aranan özniteliğin önüne başka bir öznitelik koy
            for oad, od in (("com.apple.FinderInfo", bytes(32)), ("com.apple.decmpfs", d)):
                self.ozler.append(((cnid, oad), struct.pack(">HII", 0, cnid, 0) + ad_alani(oad),
                                   struct.pack(">IIII", 0x10, 0, 0, len(od)) + od + bytes(len(od) & 1)))
        for oad, od, catalda in oz:
            g = struct.pack(">II", 0x20, 0) + catal(len(od), self.yer_ayir(od)) if catalda \
                else struct.pack(">IIII", 0x10, 0, 0, len(od)) + od + bytes(len(od) & 1)
            self.ozler.append(((cnid, oad), struct.pack(">HII", 0, cnid, 0) + ad_alani(oad), g))
        return cnid

    def bitir(self, kirli_gunluk=False, imza=b"H+", ikili=False, bos_dugum=0, temiz_gunluk=False, ham=False, gunluk_blok=1):
        kirli_gunluk = kirli_gunluk or temiz_gunluk
        if kirli_gunluk:        # Mac, günlüğü kökte iki gizli dosyada tutar
            gyer = self.sonraki
            self.dosya(2, ".journal_info_block",
                       struct.pack(">I32xQQ", 1, (gyer + 1) * BLOK, gunluk_blok * BLOK).ljust(BLOK, b"\0"))
            self.dosya(2, ".journal", struct.pack("<IIQQ", 0x4A4E4C78, 0x12345678, 512,
                                                  512 if temiz_gunluk else 1024).ljust(gunluk_blok * BLOK, b"\0"))
        dosya = klasor = 0
        for i, (s, a, g) in enumerate(self.katalog):
            if g[1] == 1:
                cnid, = struct.unpack_from(">I", g, 8)
                n = self.sayi.get(cnid, [0, 0])
                g = g[:4] + struct.pack(">I", n[0]) + g[8:]
                if ikili:       # HFSX alt klasör sayısını da tutar
                    g = g[:2] + struct.pack(">H", 0x10) + g[4:84] + struct.pack(">I", n[1])
                self.katalog[i] = (s, a, g)
            dosya, klasor = dosya + (g[1] == 2), klasor + (g[1] == 1)
        if ikili:
            self.katalog = [((s[0], u16(s[2])), a, g) for s, a, g in self.katalog]

        def yaz(liste, en_uzun, oz):
            b, derinlik = agac([(a, g) for _, a, g in sorted(liste, key=lambda x: x[0])],
                               en_uzun, oz, bos_dugum, 0xBC if ikili else 0xCF)
            return catal(len(b), self.yer_ayir(b)), derinlik
        kat, self.derinlik = yaz(self.katalog, 516, 6)
        tas, _ = yaz(self.tasma, 10, 2)
        oz, _ = yaz(self.ozler, 266, 6)
        oznitelik, gunluk = 1 << 8, 0
        if kirli_gunluk:
            oznitelik |= 1 << 13
            gunluk = gyer
        hb = -(-self.toplam // (8 * BLOK)) * BLOK
        hyer = self.yer_ayir(bytes(hb))
        self.alan[hyer[0][0] * BLOK:hyer[0][0] * BLOK + hb] = bit_haritasi(self.dolu, hb)
        assert self.sonraki < self.toplam - 1
        z = ZAMAN + EPOCH
        b = struct.pack(">2sHI4sI", imza, 4, oznitelik, b"10.0", gunluk)
        b += struct.pack(">IIIIII", z, z, 0, z, dosya, klasor - 1)
        b += struct.pack(">IIIIIIIIQ", BLOK, self.toplam, self.toplam - len(self.dolu), 0, 0, 0,
                         self.cnid, 1, 1) + bytes(24) + b"BIRIMKIM"
        b += catal(hb, hyer) + tas + kat + oz + catal(0, [])
        assert len(b) == 512
        self.alan[1024:1536] = b
        son = self.toplam * BLOK
        self.alan[son - 1024:son - 512] = b
        return None if ham else bytes(self.alan)


def zlib_kaynak(veri):
    """decmpfs tür 4: 64 KB'lık zlib blokları içeren kaynak çatalı."""
    bloklar = []
    for i in range(0, len(veri), 65536):
        p = veri[i:i + 65536]
        z = zlib.compress(p)
        bloklar.append(z if len(z) < len(p) else b"\xff" + p)
    ofs = 4 + 8 * len(bloklar)
    tablo = struct.pack("<I", len(bloklar))
    for z in bloklar:
        tablo += struct.pack("<II", ofs, len(z))
        ofs += len(z)
    govde = tablo + b"".join(bloklar)
    return (struct.pack(">IIII", 256, 260 + len(govde), 4 + len(govde), 50).ljust(256, b"\0")
            + struct.pack(">I", len(govde)) + govde + bytes(50))


def mbr_sar(birim, bas=2048):
    b = bytearray(512)
    b[446:462] = struct.pack("<4sB3sII", bytes(4), 0xAF, bytes(3), bas, len(birim) // 512)
    b[510:512] = b"\x55\xaa"
    return bytes(b).ljust(bas * 512, b"\0") + birim


def gpt_sar(birim, sektor=512, bas=64):
    import uuid
    b = bytearray(bas * sektor)
    b[sektor:sektor + 92] = struct.pack("<8sIIIIQQQQ16sQIII", b"EFI PART", 0x10000, 92, 0, 0, 1,
                                        0, 34, 0, bytes(16), 2, 128, 128, 0)
    tur = uuid.UUID("48465300-0000-11AA-AA11-00306543ECAC").bytes_le
    b[2 * sektor:2 * sektor + 128] = struct.pack(
        "<16s16sQQQ72s", tur, bytes(range(16)), bas, bas + len(birim) // sektor - 1, 0,
        "Yedek".encode("utf-16-le"))
    return bytes(b) + birim


def apm_sar(birim, bas=64):
    b = bytearray(bas * 512)
    b[:4] = b"ER\x02\x00"
    for i, (ilk, sayi, ad, tur) in enumerate((
            (1, 63, b"Apple", b"Apple_partition_map"),
            (bas, len(birim) // 512, b"Mac", b"Apple_HFS")), 1):
        b[i * 512:i * 512 + 80] = struct.pack(">2sHIII32s32s", b"PM", 0, 2, ilk, sayi, ad, tur)
    return bytes(b) + birim


def hfs_kabugu(birim):
    """HFS+ birimini eski HFS birimi içine gömer."""
    ilk, blok = 16, 4096
    b = bytearray(ilk * 512 + blok * 2)
    b[1024:1026] = b"BD"
    b[1024 + 20:1024 + 24] = struct.pack(">I", blok)
    b[1024 + 28:1024 + 30] = struct.pack(">H", ilk)
    b[1024 + 124:1024 + 130] = struct.pack(">2sHH", b"H+", 2, len(birim) // blok)
    return bytes(b) + birim
