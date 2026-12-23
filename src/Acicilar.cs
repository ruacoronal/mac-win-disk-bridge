// Sıkıştırılmış disk imajlarında kullanılan genel biçimler: zlib, bzip2, LZMA2/XZ ve ADC.
// Veri güvenilmez sayılır. Çıktının boyu çağırandan gelir: çözücü ondan fazlasını üretmez ve dosyanın
// istediği sözlük boyu için bellek ayırmaz, çünkü geçmiş çıktının kendisidir.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace MacWinDiskBridge
{
    /// <summary>CRC-32 (zip, xz) ve CRC-64 (xz).</summary>
    static class Crc
    {
        static readonly uint[] T32 = new uint[256];
        static readonly ulong[] T64 = new ulong[256];

        static Crc()
        {
            for (uint i = 0; i < 256; i++)
            {
                uint a = i;
                ulong b = i;
                for (int j = 0; j < 8; j++)
                {
                    a = (a & 1) != 0 ? a >> 1 ^ 0xEDB88320 : a >> 1;
                    b = (b & 1) != 0 ? b >> 1 ^ 0xC96C5795D7870F42 : b >> 1;
                }
                T32[i] = a;
                T64[i] = b;
            }
        }

        /// <summary>Parça parça hesaplanabilir: ilk çağrıda onceki 0'dır.</summary>
        public static uint C32(uint onceki, byte[] b, int o, int n)
        {
            uint c = ~onceki;
            for (int i = o; i < o + n; i++) c = T32[(byte)c ^ b[i]] ^ c >> 8;
            return ~c;
        }

        public static ulong C64(byte[] b, int o, int n)
        {
            ulong c = ~0UL;
            for (int i = o; i < o + n; i++) c = T64[(byte)c ^ b[i]] ^ c >> 8;
            return ~c;
        }
    }

    static class Acici
    {
        internal static Exception Bozuk() { return new DiskHatasi("Sıkıştırılmış veri açılamadı."); }

        internal static Exception Saglamasiz()
        {
            return new DiskHatasi("Sıkıştırılmış verinin sağlaması tutmuyor (bozuk veri).");
        }

        public static byte[] Zlib(byte[] b, int boy)
        {
            if (b.Length < 6 || (b[0] & 0x0F) != 8 || (b[1] & 0x20) != 0 || (b[0] << 8 | b[1]) % 31 != 0) throw Bozuk();
            var s = new byte[boy];
            try
            {
                using (var z = new DeflateStream(new MemoryStream(b, 2, b.Length - 6), CompressionMode.Decompress))
                {
                    int n = 0, k;
                    while (n < boy && (k = z.Read(s, n, boy - n)) > 0) n += k;
                    if (n != boy || z.ReadByte() >= 0) throw Bozuk();
                }
            }
            catch (InvalidDataException) { throw Bozuk(); }
            uint x = 1, y = 0;
            for (int i = 0; i < boy; )
            {
                for (int son = Math.Min(boy, i + 3800); i < son; i++) { x += s[i]; y += x; }
                x %= 65521;
                y %= 65521;
            }
            if ((y << 16 | x) != Coz.U32(b, b.Length - 4)) throw Saglamasiz();
            return s;
        }

        /// <summary>Apple Data Compression: düz bayt, kısa ve uzun geri başvuru.</summary>
        public static byte[] Adc(byte[] b, int boy)
        {
            var s = new byte[boy];
            int o = 0, n = 0;
            while (n < boy)
            {
                if (o >= b.Length) throw Bozuk();
                int c = b[o];
                if ((c & 0x80) != 0)
                {
                    int adet = (c & 0x7F) + 1;
                    if (adet > b.Length - o - 1 || adet > boy - n) throw Bozuk();
                    Buffer.BlockCopy(b, o + 1, s, n, adet);
                    o += adet + 1;
                    n += adet;
                    continue;
                }
                bool uzun = (c & 0x40) != 0;
                if (o + (uzun ? 3 : 2) > b.Length) throw Bozuk();
                int kac = uzun ? (c & 0x3F) + 4 : (c >> 2 & 15) + 3;
                int uzak = 1 + (uzun ? b[o + 1] << 8 | b[o + 2] : (c & 3) << 8 | b[o + 1]);
                if (uzak > n || kac > boy - n) throw Bozuk();
                for (; kac > 0; kac--, n++) s[n] = s[n - uzak];
                o += uzun ? 3 : 2;
            }
            return s;
        }
    }

    static class Bzip2
    {
        const int EnUzunKod = 20;
        static readonly uint[] Tablo = TabloYap();

        static uint[] TabloYap()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i << 24;
                for (int j = 0; j < 8; j++) c = (c & 0x80000000) != 0 ? c << 1 ^ 0x04C11DB7 : c << 1;
                t[i] = c;
            }
            return t;
        }

        class Bitler
        {
            readonly byte[] b;
            int o, adet;
            uint t;
            public Bitler(byte[] b) { this.b = b; }

            public int Al(int n)
            {
                int s = 0;
                for (; n > 0; n--) s = s << 1 | Bir();
                return s;
            }

            public int Bir()
            {
                if (adet == 0)
                {
                    if (o >= b.Length) throw Acici.Bozuk();
                    t = b[o++];
                    adet = 8;
                }
                return (int)(t >> --adet & 1);
            }

            public void Hizala() { adet = 0; }
        }

        class Kodlar
        {
            readonly int[] sinir = new int[EnUzunKod + 2], ilk = new int[EnUzunKod + 2], yer = new int[EnUzunKod + 2];
            readonly int[] simge;

            public Kodlar(int[] boylar)
            {
                simge = new int[boylar.Length];
                int kod = 0, n = 0;
                for (int boy = 1; boy <= EnUzunKod; boy++)
                {
                    ilk[boy] = kod;
                    yer[boy] = n;
                    for (int i = 0; i < boylar.Length; i++)
                        if (boylar[i] == boy) { simge[n++] = i; kod++; }
                    if (kod > 1 << boy) throw Acici.Bozuk();
                    sinir[boy] = kod;
                    kod <<= 1;
                }
            }

            public int Coz(Bitler b)
            {
                int kod = 0;
                for (int boy = 1; boy <= EnUzunKod; boy++)
                {
                    kod = kod << 1 | b.Bir();
                    if (kod < sinir[boy]) return simge[yer[boy] + kod - ilk[boy]];
                }
                throw Acici.Bozuk();
            }
        }

        public static byte[] Ac(byte[] veri, int boy)
        {
            var b = new Bitler(veri);
            var s = new byte[boy];
            int n = 0;
            uint[] tt = null;
            while (n < boy)
            {
                if (b.Al(8) != 'B' || b.Al(8) != 'Z' || b.Al(8) != 'h') throw Acici.Bozuk();
                int kat = b.Al(8) - '0';
                if (kat < 1 || kat > 9) throw Acici.Bozuk();
                if (tt == null || tt.Length < kat * 100000) tt = new uint[kat * 100000];
                uint toplam = 0;
                while (true)
                {
                    int bas = b.Al(24), son = b.Al(24);
                    uint crc = (uint)b.Al(16) << 16 | (uint)b.Al(16);
                    if (bas == 0x177245 && son == 0x385090)
                    {
                        if (crc != toplam) throw Acici.Saglamasiz();
                        b.Hizala();
                        break;
                    }
                    if (bas != 0x314159 || son != 0x265359) throw Acici.Bozuk();
                    int once = n;
                    n = Blok(b, tt, kat * 100000, s, n);
                    if (n == once) throw Acici.Bozuk();         // boş blok yazılmaz; sonsuz döngü olmasın
                    uint c = 0xFFFFFFFF;
                    for (int i = once; i < n; i++) c = c << 8 ^ Tablo[c >> 24 ^ s[i]];
                    if (~c != crc) throw Acici.Saglamasiz();
                    toplam = (toplam << 1 | toplam >> 31) ^ crc;
                }
            }
            return s;
        }

        static int Blok(Bitler b, uint[] tt, int sinir, byte[] s, int n)
        {
            if (b.Bir() != 0) throw Acici.Bozuk();              // "rastgeleleştirme" 1990'lardan beri kullanılmıyor
            int kok = b.Al(24), adet = 0;
            var sira = new byte[256];
            int harita = b.Al(16);
            for (int i = 0; i < 16; i++)
            {
                if ((harita >> 15 - i & 1) == 0) continue;
                int alt = b.Al(16);
                for (int j = 0; j < 16; j++) if ((alt >> 15 - j & 1) != 0) sira[adet++] = (byte)(i * 16 + j);
            }
            int grup = b.Al(3), secici = b.Al(15), bitis = adet + 1;
            if (adet == 0 || grup < 2 || grup > 6 || secici == 0) throw Acici.Bozuk();
            var secim = new byte[secici];
            var mtf = Enumerable.Range(0, grup).Select(x => (byte)x).ToArray();
            for (int i = 0; i < secici; i++)
            {
                int j = 0;
                while (b.Bir() == 1) if (++j >= grup) throw Acici.Bozuk();
                secim[i] = OneAl(mtf, j);
            }
            var kodlar = new Kodlar[grup];
            for (int g = 0; g < grup; g++)
            {
                var boylar = new int[adet + 2];
                int l = b.Al(5);
                for (int i = 0; i < boylar.Length; i++)
                {
                    while (true)
                    {
                        if (l < 1 || l > EnUzunKod) throw Acici.Bozuk();
                        if (b.Bir() == 0) break;
                        l += b.Bir() == 0 ? 1 : -1;
                    }
                    boylar[i] = l;
                }
                kodlar[g] = new Kodlar(boylar);
            }

            // Simgeler: 0 ve 1 sıfırların sayısını ikili yazar, ötekiler öne alınan sıranın yeridir.
            var kac = new int[257];
            int dolu = 0, tekrar = 0, kuvvet = 1;
            for (int no = 0; ; no++)
            {
                if (no / 50 >= secici) throw Acici.Bozuk();
                int x = kodlar[secim[no / 50]].Coz(b);
                if (x < 2)
                {
                    if (kuvvet > 1 << 21) throw Acici.Bozuk();
                    tekrar += kuvvet << x;
                    kuvvet <<= 1;
                    continue;
                }
                if (tekrar > 0)
                {
                    if (tekrar > sinir - dolu) throw Acici.Bozuk();
                    kac[sira[0] + 1] += tekrar;
                    for (; tekrar > 0; tekrar--) tt[dolu++] = sira[0];
                    kuvvet = 1;
                }
                if (x == bitis) break;
                if (dolu >= sinir) throw Acici.Bozuk();
                byte v = OneAl(sira, x - 1);
                kac[v + 1]++;
                tt[dolu++] = v;
            }
            if (kok >= dolu) throw Acici.Bozuk();

            // Burrows-Wheeler dönüşümünün tersi: her girdinin üst 24 biti sonraki yeri tutar.
            for (int i = 1; i < 257; i++) kac[i] += kac[i - 1];
            for (int i = 0; i < dolu; i++) tt[kac[tt[i] & 0xFF]++] |= (uint)i << 8;
            uint p = tt[kok] >> 8;
            int ayni = 0, onceki = -1;
            for (int i = 0; i < dolu; i++)
            {
                p = tt[p];
                int v = (int)(p & 0xFF);
                p >>= 8;
                if (ayni == 4)                                  // dört aynı bayttan sonrası tekrar sayısıdır
                {
                    if (v > s.Length - n) throw Acici.Bozuk();
                    for (; v > 0; v--) s[n++] = (byte)onceki;
                    ayni = 0;
                    onceki = -1;
                    continue;
                }
                if (n >= s.Length) throw Acici.Bozuk();
                s[n++] = (byte)v;
                ayni = v == onceki ? ayni + 1 : 1;
                onceki = v;
            }
            return n;
        }

        static byte OneAl(byte[] l, int yer)
        {
            byte v = l[yer];
            Buffer.BlockCopy(l, 0, l, 1, yer);
            l[0] = v;
            return v;
        }
    }

    /// <summary>.xz kabı: tek akış, yalnızca LZMA2 süzgeci.</summary>
    static class Xz
    {
        public static byte[] Ac(byte[] b, int boy)
        {
            if (b.Length < 12 || b[0] != 0xFD || !Coz.Imza(b, 1, "7zXZ") || b[5] != 0 || b[6] != 0) throw Acici.Bozuk();
            if (Crc.C32(0, b, 6, 2) != Coz.K32(b, 8)) throw Acici.Saglamasiz();
            int tur = b[7], denetim = tur == 0 ? 0 : tur == 1 ? 4 : tur == 4 ? 8 : tur == 10 ? 32 : -1;
            if (denetim < 0) throw Acici.Bozuk();
            var s = new byte[boy];
            int o = 12, n = 0;
            while (n < boy)
            {
                if (o >= b.Length || b[o] == 0) throw Acici.Bozuk();
                int basBoy = (b[o] + 1) * 4, y = o + 2;
                if (basBoy > b.Length - o) throw Acici.Bozuk();
                if (Crc.C32(0, b, o, basBoy - 4) != Coz.K32(b, o + basBoy - 4)) throw Acici.Saglamasiz();
                int bayrak = b[o + 1];
                if ((bayrak & 0x3F) != 0) throw Acici.Bozuk();  // birden çok süzgeç
                if ((bayrak & 0x40) != 0) Sayi(b, ref y);
                if ((bayrak & 0x80) != 0) Sayi(b, ref y);
                if (Sayi(b, ref y) != 0x21 || Sayi(b, ref y) != 1) throw Acici.Bozuk();
                int bas = o + basBoy, once = n;
                o = bas;
                n = new Lzma2(b, s).Ac(ref o, n);
                while ((o - bas) % 4 != 0) if (o >= b.Length || b[o++] != 0) throw Acici.Bozuk();
                if (denetim > b.Length - o) throw Acici.Bozuk();
                bool ayni = true;
                if (tur == 1) ayni = Crc.C32(0, s, once, n - once) == Coz.K32(b, o);
                else if (tur == 4) ayni = Crc.C64(s, once, n - once) == Coz.K64(b, o);
                else if (tur == 10)
                    using (var h = SHA256.Create()) ayni = h.ComputeHash(s, once, n - once).SequenceEqual(Coz.Kes(b, o, 32));
                if (!ayni) throw Acici.Saglamasiz();
                o += denetim;
                if (n == once) throw Acici.Bozuk();
            }
            return s;
        }

        static ulong Sayi(byte[] b, ref int o)
        {
            ulong s = 0;
            for (int i = 0; i < 63; i += 7)
            {
                if (o >= b.Length) throw Acici.Bozuk();
                byte v = b[o++];
                s |= (ulong)(v & 0x7F) << i;
                if ((v & 0x80) == 0) return s;
            }
            throw Acici.Bozuk();
        }
    }

    class Lzma2
    {
        readonly byte[] b, s;
        int o, son, n, sozluk;          // sozluk: geri başvurunun inebileceği en eski konum

        public Lzma2(byte[] b, byte[] s) { this.b = b; this.s = s; }

        public int Ac(ref int konum, int n)
        {
            this.n = sozluk = n;
            o = konum;
            bool ilk = true, durumVar = false, ayarVar = false;
            while (true)
            {
                int k = Bayt();
                if (k == 0) break;
                if (k == 1 || k >= 0xE0) { sozluk = this.n; ilk = false; }
                else if (ilk) throw Acici.Bozuk();
                if (k < 0x80)
                {
                    if (k > 2) throw Acici.Bozuk();
                    int boy = (Bayt() << 8 | Bayt()) + 1;
                    if (boy > b.Length - o || boy > s.Length - this.n) throw Acici.Bozuk();
                    Buffer.BlockCopy(b, o, s, this.n, boy);
                    o += boy;
                    this.n += boy;
                    if (k == 1) durumVar = false;
                    continue;
                }
                int cikti = ((k & 0x1F) << 16 | Bayt() << 8 | Bayt()) + 1, girdi = (Bayt() << 8 | Bayt()) + 1;
                int sifirla = k >> 5 & 3;
                if (sifirla >= 2)
                {
                    int p = Bayt();
                    if (p >= 225) throw Acici.Bozuk();
                    lc = p % 9;
                    lp = p / 9 % 5;
                    pb = p / 45;
                    if (lc + lp > 4) throw Acici.Bozuk();
                    ayarVar = true;
                }
                if (sifirla >= 1) { Sifirla(); durumVar = true; }
                if (!ayarVar || !durumVar || girdi > b.Length - o || cikti > s.Length - this.n) throw Acici.Bozuk();
                son = o + girdi;
                Parca(this.n + cikti);
                if (o != son || kod != 0) throw Acici.Bozuk();
            }
            konum = o;
            return this.n;
        }

        int Bayt()
        {
            if (o >= b.Length) throw Acici.Bozuk();
            return b[o++];
        }

        // --- LZMA ---

        int lc, lp, pb, durum, r0, r1, r2, r3;
        uint aralik, kod;
        ushort[] harf;
        readonly ushort[] eslesme = new ushort[12 << 4], tekrarli = new ushort[12], tekrar0 = new ushort[12],
            tekrar1 = new ushort[12], tekrar2 = new ushort[12], uzunTekrar0 = new ushort[12 << 4],
            yuva = new ushort[4 << 6], uzaklik = new ushort[115], hiza = new ushort[16];
        readonly Uzunluk uzunluk = new Uzunluk(), tekrarUzunluk = new Uzunluk();

        class Uzunluk
        {
            public readonly ushort[] Secim = new ushort[2], Kisa = new ushort[16 << 3], Orta = new ushort[16 << 3],
                Uzun = new ushort[256];
        }

        static void Yarila(params ushort[][] l)
        {
            foreach (var x in l) for (int i = 0; i < x.Length; i++) x[i] = 1024;
        }

        void Sifirla()
        {
            durum = r0 = r1 = r2 = r3 = 0;
            harf = new ushort[0x300 << lc + lp];
            Yarila(harf, eslesme, tekrarli, tekrar0, tekrar1, tekrar2, uzunTekrar0, yuva, uzaklik, hiza);
            foreach (var u in new[] { uzunluk, tekrarUzunluk }) Yarila(u.Secim, u.Kisa, u.Orta, u.Uzun);
        }

        void Doldur()
        {
            if (aralik >= 1 << 24) return;
            if (o >= son) throw Acici.Bozuk();
            aralik <<= 8;
            kod = kod << 8 | b[o++];
        }

        int Bit(ushort[] p, int i)
        {
            Doldur();
            uint sinir = (aralik >> 11) * p[i];
            if (kod < sinir)
            {
                aralik = sinir;
                p[i] += (ushort)(2048 - p[i] >> 5);
                return 0;
            }
            aralik -= sinir;
            kod -= sinir;
            p[i] -= (ushort)(p[i] >> 5);
            return 1;
        }

        int Agac(ushort[] p, int bas, int bit)
        {
            int m = 1;
            for (int i = 0; i < bit; i++) m = m << 1 | Bit(p, bas + m);
            return m - (1 << bit);
        }

        int TersAgac(ushort[] p, int bas, int bit)
        {
            int m = 1, s = 0;
            for (int i = 0; i < bit; i++)
            {
                int x = Bit(p, bas + m);
                m = m << 1 | x;
                s |= x << i;
            }
            return s;
        }

        int UzunlukAl(Uzunluk u, int yer)
        {
            if (Bit(u.Secim, 0) == 0) return Agac(u.Kisa, yer << 3, 3);
            return Bit(u.Secim, 1) == 0 ? 8 + Agac(u.Orta, yer << 3, 3) : 16 + Agac(u.Uzun, 0, 8);
        }

        void Parca(int hedef)
        {
            if (Bayt() != 0) throw Acici.Bozuk();
            aralik = 0xFFFFFFFF;
            kod = 0;
            for (int i = 0; i < 4; i++) kod = kod << 8 | (uint)Bayt();
            if (o > son) throw Acici.Bozuk();
            while (n < hedef)
            {
                // Konum bitleri sözlüğün başından sayılır.
                int yer = n - sozluk & (1 << pb) - 1, x = durum << 4 | yer;
                if (Bit(eslesme, x) == 0) { Harf(); continue; }
                int boy;
                if (Bit(tekrarli, durum) == 0)
                {
                    r3 = r2; r2 = r1; r1 = r0;
                    boy = UzunlukAl(uzunluk, yer);
                    durum = durum < 7 ? 7 : 10;
                    r0 = Uzaklik(boy);
                }
                else
                {
                    if (Bit(tekrar0, durum) == 0)
                    {
                        if (Bit(uzunTekrar0, x) == 0)
                        {
                            durum = durum < 7 ? 9 : 11;
                            Kopyala(1, hedef);
                            continue;
                        }
                    }
                    else
                    {
                        int u;
                        if (Bit(tekrar1, durum) == 0) u = r1;
                        else
                        {
                            if (Bit(tekrar2, durum) == 0) u = r2;
                            else { u = r3; r3 = r2; }
                            r2 = r1;
                        }
                        r1 = r0;
                        r0 = u;
                    }
                    boy = UzunlukAl(tekrarUzunluk, yer);
                    durum = durum < 7 ? 8 : 11;
                }
                Kopyala(boy + 2, hedef);
            }
            Doldur();
        }

        void Harf()
        {
            int once = n > sozluk ? s[n - 1] : 0;
            int bas = 0x300 * (((n - sozluk & (1 << lp) - 1) << lc) + (once >> 8 - lc)), m = 1;
            if (durum >= 7)
            {
                if (r0 >= n - sozluk) throw Acici.Bozuk();
                int es = s[n - r0 - 1];
                while (m < 0x100)
                {
                    int bit = es >> 7 & 1;
                    es <<= 1;
                    int x = Bit(harf, bas + (1 + bit << 8) + m);
                    m = m << 1 | x;
                    if (bit != x) break;
                }
            }
            while (m < 0x100) m = m << 1 | Bit(harf, bas + m);
            s[n++] = (byte)m;
            durum = durum < 4 ? 0 : durum < 10 ? durum - 3 : durum - 6;
        }

        int Uzaklik(int boy)
        {
            int k = Agac(yuva, Math.Min(boy, 3) << 6, 6);
            if (k < 4) return k;
            int bit = (k >> 1) - 1;
            uint u = (uint)(2 | k & 1) << bit;
            if (k < 14) u += (uint)TersAgac(uzaklik, (int)u - k, bit);
            else
            {
                uint d = 0;
                for (int i = 0; i < bit - 4; i++)
                {
                    Doldur();
                    aralik >>= 1;
                    uint t = kod >= aralik ? 1u : 0;
                    if (t == 1) kod -= aralik;
                    d = d << 1 | t;
                }
                u += (d << 4) + (uint)TersAgac(hiza, 0, 4);
            }
            if (u > int.MaxValue) throw Acici.Bozuk();          // bitiş işareti LZMA2'de kullanılmaz
            return (int)u;
        }

        void Kopyala(int adet, int hedef)
        {
            if (r0 >= n - sozluk || adet > hedef - n) throw Acici.Bozuk();
            for (; adet > 0; adet--, n++) s[n] = s[n - r0 - 1];
        }
    }
}
