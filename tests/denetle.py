"""HFS+ biriminin yapısını baştan sona denetler (fsck benzeri, salt okunur).

Bilerek ne diskkopru paketini ne de C# kodunu kullanır; yazma testlerinin hakemidir.
Kullanım: python denetle.py imaj.img [bölüm başlangıcı, bayt]
"""
import struct
import sys
from collections import Counter

u16 = lambda b, o: int.from_bytes(b[o:o + 2], "big")
u32 = lambda b, o: int.from_bytes(b[o:o + 4], "big")
u64 = lambda b, o: int.from_bytes(b[o:o + 8], "big")

YOKSAY = {*range(0x200C, 0x2010), *range(0x202A, 0x202F), *range(0x206A, 0x2070), 0xFEFF}
OZEL = {0xC6, 0xD0, 0xD8, 0xDE}
TEK = {0x110, 0x126, 0x132, 0x13F, 0x141, 0x14A, 0x152, 0x166}


def katla(ad):
    s = []
    for i in range(0, len(ad), 2):
        c = u16(ad, i)
        if c in YOKSAY:
            continue
        if c == 0:
            c = 0xFFFF
        elif 0x41 <= c <= 0x5A or c in OZEL or 0x391 <= c <= 0x3A9 or 0x410 <= c <= 0x42F:
            c += 0x20
        elif c in TEK:
            c += 1
        elif 0x402 <= c <= 0x40F:
            c += 0x50
        elif 0x531 <= c <= 0x556:
            c += 0x30
        s.append(c)
    return s


def birim_denetle(d, bas=0):
    """Sorunların listesini döndürür; boş liste = sağlam."""
    s = []
    h = d[bas + 1024:bas + 1536]
    if h[:2] not in (b"H+", b"HX"):
        return ["başlık yok"]
    blok, toplam, bos = u32(h, 40), u32(h, 44), u32(h, 48)
    boyut = blok * toplam
    oz = u32(h, 4)
    if not oz & 1 << 8:
        s.append("düzgün çıkarıldı işareti yok")
    yedek = d[bas + boyut - 1024:bas + boyut - 512]
    if yedek[:2] != h[:2]:
        s.append("yedek başlık yok")
    if yedek[112:512] != h[112:512]:
        s.append("yedek başlığın çatalları eski")
    sahip = {}

    def isle(parcalar, kim):
        for b, a in parcalar:
            for i in range(b, b + a):
                if i >= toplam:
                    s.append(f"{kim}: birim dışı blok"); return
                if i in sahip:
                    s.append(f"{kim}: {i} bloğu {sahip[i]} ile çakışıyor")
                sahip[i] = kim

    def parca(b, o):
        p = [(u32(b, o + 8 * i), u32(b, o + 8 * i + 4)) for i in range(8)]
        n = next((i for i, x in enumerate(p) if not x[1]), 8)
        if any(x != (0, 0) for x in p[n:]):
            s.append("parça listesinde boşluk var")
        return p[:n]

    oku = lambda p: b"".join(d[bas + b * blok:bas + (b + a) * blok] for b, a in p)
    for i in range(-(-1536 // blok)):
        sahip[i] = "başlık"
    for i in range((boyut - 1024) // blok, toplam):
        sahip[i] = "yedek başlık"

    def agac(ofs, ad, anahtar, sabit=False):
        boy, tb = u64(h, ofs), u32(h, ofs + 12)
        if not boy:
            return []
        p = parca(h, ofs + 16)
        isle(p, ad)
        if sum(a for _, a in p) != tb or tb * blok != boy:
            s.append(f"{ad}: çatal boyu tutmuyor")
        t = oku(p)
        n = u16(t, 32)
        der, kok, yaprak, ilk, son = u16(t, 14), *(u32(t, 16 + 4 * i) for i in range(4))
        dt, db = u32(t, 36), u32(t, 40)
        if dt * n != boy:
            s.append(f"{ad}: düğüm sayısı {dt} dosya boyuna uymuyor")
        bitler, no, harita, once = b"", 0, set(), 0
        while True:
            x = t[no * n:(no + 1) * n]
            harita.add(no)
            if x[8] != (2 if no else 1) or (no and (u32(x, 4) != once or x[10:12] != b"\0\1")):
                s.append(f"{ad}: harita düğümü {no} bozuk")
            r = 0 if no else 2
            bitler += x[u16(x, n - 2 * r - 2):u16(x, n - 2 * r - 4)]
            once, no = no, u32(x, 0)
            if not no:
                break
        dolu = {i for i in range(len(bitler) * 8) if bitler[i >> 3] & 0x80 >> (i & 7)}
        gorulen, sonuc, duzey = set(harita), [], {}

        def gez(no, yuk, beklenen):
            x = t[no * n:(no + 1) * n]
            if no in gorulen or not x:
                s.append(f"{ad}: düğüm {no} yinelenmiş/dışarıda"); return
            gorulen.add(no)
            if x[8] != (0xFF if yuk == 1 else 0) or x[9] != yuk:
                s.append(f"{ad}: düğüm {no} türü/yüksekliği yanlış")
            duzey.setdefault(yuk, []).append((no, u32(x, 0), u32(x, 4)))
            adet = u16(x, 10)
            of = [u16(x, n - 2 * i - 2) for i in range(adet + 1)]
            if not adet or of[0] != 14 or of != sorted(set(of)) or of[-1] > n - 2 * (adet + 1) \
                    or any(o & 1 for o in of):
                s.append(f"{ad}: düğüm {no} ofsetleri bozuk"); return
            for i in range(adet):
                k = x[of[i]:of[i + 1]]
                kb = 2 + u16(k, 0)
                a = k[2:kb]
                g = k[kb + (kb & 1):]
                if i == 0 and beklenen is not None and a != beklenen:
                    s.append(f"{ad}: dizin anahtarı çocuğun ilk anahtarı değil ({no})")
                if yuk > 1:
                    if len(g) != 4:
                        s.append(f"{ad}: dizin kaydı boyu {len(g)}")
                    gez(u32(g, 0), yuk - 1, a)
                else:
                    sonuc.append((a, g))
        if kok:
            gez(kok, der, None)
            for yuk, l in duzey.items():
                for i, (no, il, ge) in enumerate(l):
                    if il != (l[i + 1][0] if i + 1 < len(l) else 0) or ge != (l[i - 1][0] if i else 0):
                        s.append(f"{ad}: düğüm {no} bağları yanlış")
            if (duzey[1][0][0], duzey[1][-1][0]) != (ilk, son):
                s.append(f"{ad}: ilk/son yaprak yanlış")
        elif (der, ilk, son) != (0, 0, 0):
            s.append(f"{ad}: boş ağaç başlığı yanlış")
        if len(sonuc) != yaprak:
            s.append(f"{ad}: yaprak kaydı {yaprak} yazıyor, {len(sonuc)} var")
        if dolu != gorulen:
            s.append(f"{ad}: düğüm haritası farklı {sorted(dolu ^ gorulen)[:5]}")
        if db != dt - len(gorulen):
            s.append(f"{ad}: boş düğüm sayısı {db} yazıyor, {dt - len(gorulen)} olmalı")
        for i in set(range(dt)) - gorulen:
            if any(t[i * n:(i + 1) * n]):
                s.append(f"{ad}: boş düğüm {i} sıfırlı değil"); break
        a = [anahtar(k) for k, _ in sonuc]
        for x, y in zip(a, a[1:]):
            if not x < y:
                s.append(f"{ad}: sıra bozuk {x} >= {y}"[:200]); break
        return sonuc

    ikili = h[:2] == b"HX" and d[bas + u32(h, 272 + 16) * blok + 51] == 0xBC
    sira = (lambda b: [u16(b, i) for i in range(0, len(b), 2)]) if ikili else katla
    p = parca(h, 128)
    isle(p, "harita")
    harita = oku(p)
    tas = agac(192, "taşma", lambda k: (u32(k, 2), k[0], u32(k, 6)))
    kat = agac(272, "katalog", lambda k: (u32(k, 0), sira(k[6:])))
    ozt = agac(352, "öznitelik", lambda k: (u32(k, 2), k[12:], u32(k, 6)))
    tasma = {}
    for k, g in tas:
        tasma.setdefault((u32(k, 2), k[0]), []).append((u32(k, 6), parca(g, 0)))
    oge, bag, cocuk, enb = {}, {}, Counter(), 15
    altk = Counter()
    for k, g in kat:
        ust, ad = u32(k, 0), k[6:]
        if u16(k, 4) * 2 != len(ad):
            s.append("katalog: ad boyu yanlış")
        tur = u16(g, 0)
        if tur in (3, 4):
            if len(g) != 10 + 2 * u16(g, 8) or ad:
                s.append("katalog: bağ kaydı boyu yanlış")
            bag[ust] = (tur - 2, u32(g, 4), g[10:])
            continue
        if len(g) != {1: 88, 2: 248}.get(tur):
            s.append(f"katalog: kayıt boyu {tur}/{len(g)}"); continue
        cnid = u32(g, 8)
        enb = max(enb, cnid)
        if cnid in oge:
            s.append(f"katalog: {cnid} iki kez")
        oge[cnid] = (tur, ust, ad, g)
        cocuk[ust] += 1
        altk[ust] += tur == 1
        if tur == 2:
            for o, ct in ((88, 0), (168, 255)):
                p = parca(g, o + 16)
                n = sum(a for _, a in p)
                for sb, pp in sorted(tasma.pop((cnid, ct), [])):
                    if sb != n or len(p) % 8:
                        s.append(f"{cnid}: taşma kaydı sırası yanlış")
                    p += pp
                    n += sum(a for _, a in pp)
                if n != u32(g, o + 12) or n != -(-u64(g, o) // blok):
                    s.append(f"{cnid}: blok sayısı tutmuyor")
                isle(p, f"dosya {cnid}")
    if tasma:
        s.append(f"sahipsiz taşma kayıtları {list(tasma)[:3]}")
    for c, (tur, ust, ad, g) in oge.items():
        if ust != 1 and oge.get(ust, (0,))[0] != 1:
            s.append(f"{c}: üst klasörü yok")
        if bag.get(c) != (tur, ust, ad):
            s.append(f"{c}: bağ kaydı yanlış")
        if tur == 1 and u32(g, 4) != cocuk[c]:
            s.append(f"klasör {c}: {u32(g, 4)} öğe yazıyor, {cocuk[c]} var")
        if tur == 1 and u16(g, 2) & 0x10 and u32(g, 84) != altk[c]:
            s.append(f"klasör {c}: alt klasör sayısı yanlış")
    if set(bag) - set(oge):
        s.append("sahipsiz bağ kaydı")
    for k, g in ozt:
        if u32(k, 2) not in oge:
            s.append(f"sahipsiz öznitelik {u32(k, 2)}")
        if u32(g, 0) == 0x20:
            isle(parca(g, 24), "öznitelik verisi")
    tur = Counter(x[0] for x in oge.values())
    if (u32(h, 32), u32(h, 36)) != (tur[2], tur[1] - 1):
        s.append(f"dosya/klasör sayısı {u32(h, 32)}/{u32(h, 36)}, gerçek {tur[2]}/{tur[1] - 1}")
    if u32(h, 64) <= enb:
        s.append("sonraki CNID küçük")
    isaret = {i for i in range(toplam) if harita[i >> 3] & 0x80 >> (i & 7)}
    if isaret != set(sahip):
        f, e = sorted(isaret - set(sahip)), sorted(set(sahip) - isaret)
        s.append(f"doluluk haritası: {len(f)} fazla {f[:4]}, {len(e)} eksik {e[:4]}")
    if bos != toplam - len(isaret):
        s.append(f"boş blok {bos} yazıyor, {toplam - len(isaret)} olmalı")
    return s


if __name__ == "__main__":
    with open(sys.argv[1], "rb") as f:
        sorun = birim_denetle(f.read(), int(sys.argv[2]) if len(sys.argv) > 2 else 0)
    print("\n".join(sorun) or "Sorun bulunmadı.")
    sys.exit(bool(sorun))
