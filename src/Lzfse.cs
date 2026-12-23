// macOS'in saydam sıkıştırmada kullandığı LZVN ve LZFSE biçimlerinin çözücüsü.
// Veri güvenilmez sayılır: her okuma, her geçmiş başvurusu ve her bloğun boyu denetlenir.
using System;

namespace MacWinDiskBridge
{
    static class Lzfse
    {
        static Exception Bozuk() { return new DiskHatasi("Sıkıştırılmış veri açılamadı."); }

        /// <summary>Çıktı: boyu baştan belli, geçmişine başvurulabilen dizi.</summary>
        class Cikti
        {
            public readonly byte[] B;
            public int N;
            public Cikti(int boy) { B = new byte[boy]; }

            public void Duz(byte[] k, int o, int n)
            {
                if (n > B.Length - N || o < 0 || o > k.Length - n) throw Bozuk();
                Buffer.BlockCopy(k, o, B, N, n);
                N += n;
            }

            public void Geriden(int uzaklik, int n)
            {
                if (n == 0) return;
                if (uzaklik <= 0 || uzaklik > N || n > B.Length - N) throw Bozuk();
                for (; n > 0; n--, N++) B[N] = B[N - uzaklik];      // kaynak ile hedef örtüşebilir
            }
        }

        // --- LZVN ---

        public static byte[] LzvnAc(byte[] b, int bas, int boy)
        {
            var c = new Cikti(boy);
            Lzvn(b, bas, b.Length, c);
            if (c.N != boy) throw Bozuk();
            return c.B;
        }

        /// <summary>Komutlar: önce L düz bayt, sonra D geriden M bayt. Bitiş komutunun ardındaki konumu döndürür.</summary>
        static int Lzvn(byte[] b, int o, int son, Cikti c)
        {
            int uzaklik = 0;
            while (true)
            {
                if (o >= son) throw Bozuk();
                int k = b[o], l = k >> 6, m = (k >> 3 & 7) + 3, alt = k & 7;
                Func<int, int> ek = i => { if (o + i >= son) throw Bozuk(); return b[o + i]; };
                if (k >= 0xF0)                              // yalnızca eşleşme
                {
                    m = k == 0xF0 ? ek(1) + 16 : k & 15;
                    c.Geriden(uzaklik, m);
                    o += k == 0xF0 ? 2 : 1;
                    continue;
                }
                if (k >= 0xE0)                              // yalnızca düz bayt
                {
                    l = k == 0xE0 ? ek(1) + 16 : k & 15;
                    o += k == 0xE0 ? 2 : 1;
                    if (o + l > son) throw Bozuk();
                    c.Duz(b, o, l);
                    o += l;
                    continue;
                }
                if (k >= 0xD0 || k >= 0x70 && k < 0x80) throw Bozuk();
                if (k >= 0xA0 && k < 0xC0)                  // orta uzaklık: 14 bit
                {
                    int x = ek(1) | ek(2) << 8;
                    l = k >> 3 & 3;
                    m = (alt << 2 | x & 3) + 3;
                    uzaklik = x >> 2;
                    o += 3;
                }
                else if (alt == 7)                          // uzun uzaklık: 16 bit
                {
                    uzaklik = ek(1) | ek(2) << 8;
                    o += 3;
                }
                else if (alt == 6)                          // önceki uzaklık; düz baytsız olanlar özel komuttur
                {
                    if (k == 0x06)
                    {
                        if (son - o < 8) throw Bozuk();
                        return o + 8;
                    }
                    if (k == 0x0E || k == 0x16) { o++; continue; }
                    if (l == 0) throw Bozuk();
                    o++;
                }
                else                                        // kısa uzaklık: 11 bit
                {
                    uzaklik = alt << 8 | ek(1);
                    o += 2;
                }
                if (o + l > son) throw Bozuk();
                c.Duz(b, o, l);
                o += l;
                c.Geriden(uzaklik, m);
            }
        }

        // --- LZFSE ---

        const int LDurum = 64, MDurum = 64, DDurum = 256, HDurum = 1024;
        static readonly int[] LEk = Ekler(16, 2, 3, 5, 8), MEk = Ekler(16, 3, 5, 8, 11), DEk = Uzakliklar();
        static readonly int[] LTaban = Tabanlar(LEk), MTaban = Tabanlar(MEk), DTaban = Tabanlar(DEk);

        static int[] Ekler(int sifir, params int[] son)
        {
            var s = new int[sifir + son.Length];
            son.CopyTo(s, sifir);
            return s;
        }

        static int[] Uzakliklar()
        {
            var s = new int[64];
            for (int i = 0; i < 64; i++) s[i] = i / 4;
            return s;
        }

        static int[] Tabanlar(int[] ek)     // her simge, bir öncekinin bittiği yerden başlar
        {
            var s = new int[ek.Length];
            for (int i = 1; i < s.Length; i++) s[i] = s[i - 1] + (1 << ek[i - 1]);
            return s;
        }

        /// <summary>Bitleri akışın sonundan başına doğru verir.</summary>
        class BitOkuyucu
        {
            readonly byte[] b;
            readonly long bas;
            long yer;

            public BitOkuyucu(byte[] b, int bas, int boy, int bos)      // bos: son baytta kullanılmayan bit
            {
                if (bas < 0 || boy < 0 || bas > b.Length - boy || bos < 0 || bos > 7) throw Bozuk();
                this.b = b;
                this.bas = bas * 8L;
                yer = (bas + (long)boy) * 8 - bos;
            }

            public int Al(int n)
            {
                yer -= n;
                if (yer < bas) throw Bozuk();
                int s = 0;
                for (int i = 0; i < n; )
                {
                    int ic = (int)(yer + i & 7), al = Math.Min(8 - ic, n - i);
                    s |= (b[(yer + i) >> 3] >> ic & (1 << al) - 1) << i;
                    i += al;
                }
                return s;
            }
        }

        /// <summary>Sonlu durum tablosu: durum -> simge, okunacak bit sayısı, sonraki durumun tabanı.</summary>
        class Tablo
        {
            readonly byte[] simge, bit;
            readonly short[] fark;
            public int Durum;

            public Tablo(int[] siklik, int ilk, int simgeSayisi, int durumSayisi, int baslangic)
            {
                simge = new byte[durumSayisi];
                bit = new byte[durumSayisi];
                fark = new short[durumSayisi];
                int d = 0;
                for (int s = 0; s < simgeSayisi; s++)
                {
                    int f = siklik[ilk + s];
                    if (f == 0) continue;
                    if (f > durumSayisi - d) throw Bozuk();
                    int k = 0;
                    while (f << k < durumSayisi) k++;       // f * 2^k tabloyu dolduran en küçük k
                    int sinir = (durumSayisi * 2 >> k) - f;
                    for (int j = 0; j < f; j++, d++)
                    {
                        simge[d] = (byte)s;
                        bit[d] = (byte)(j < sinir ? k : k - 1);
                        fark[d] = (short)(j < sinir ? (f + j << k) - durumSayisi : j - sinir << k - 1);
                    }
                }
                if (d != durumSayisi && d != 0 || baslangic >= durumSayisi) throw Bozuk();
                bos = d == 0;
                Durum = baslangic;
            }

            readonly bool bos;

            public int Sonraki(BitOkuyucu o)
            {
                if (bos) throw Bozuk();
                int s = simge[Durum];
                Durum = fark[Durum] + o.Al(bit[Durum]);
                return s;
            }
        }

        public static byte[] Ac(byte[] b, int bas, int boy)
        {
            var c = new Cikti(boy);
            for (int o = bas; ; )
            {
                uint tur = Coz.K32(b, o);
                if (tur == 0x24787662) break;                       // bvx$ : son
                uint ham = Coz.K32(b, o + 4);
                int once = c.N;
                if (ham > boy - c.N) throw Bozuk();
                if (tur == 0x2D787662)                              // bvx- : sıkıştırılmamış
                {
                    c.Duz(b, o + 8, (int)ham);
                    o += 8 + (int)ham;
                }
                else if (tur == 0x6E787662)                         // bvxn : LZVN
                {
                    uint n = Coz.K32(b, o + 8);
                    if (n > b.Length - o - 12) throw Bozuk();
                    if (Lzvn(b, o + 12, o + 12 + (int)n, c) > o + 12 + n) throw Bozuk();
                    o += 12 + (int)n;
                }
                else if (tur == 0x32787662) o = Blok(b, o, c);      // bvx2 : LZFSE
                else throw Bozuk();
                if (c.N - once != ham) throw Bozuk();
            }
            if (c.N != boy) throw Bozuk();
            return c.B;
        }

        static int Alan(ulong v, int yer, int n) { return (int)(v >> yer & (1UL << n) - 1); }

        static int Blok(byte[] b, int o, Cikti c)
        {
            ulong v0 = Coz.K64(b, o + 8), v1 = Coz.K64(b, o + 16), v2 = Coz.K64(b, o + 24);
            int hSayi = Alan(v0, 0, 20), hBoy = Alan(v0, 20, 20), esSayi = Alan(v0, 40, 20), hBos = 7 - Alan(v0, 60, 3);
            int esBoy = Alan(v1, 40, 20), esBos = 7 - Alan(v1, 60, 3), baslik = (int)Math.Min(1 << 16, v2 & 0xFFFFFFFF);
            if (hSayi > 40000 || hSayi % 4 != 0 || esSayi > 10000 || baslik < 32 || baslik > b.Length - o) throw Bozuk();

            var siklik = Sikliklar(b, o + 32, o + baslik);
            var h = new Tablo[4];
            for (int i = 0; i < 4; i++) h[i] = new Tablo(siklik, 104, 256, HDurum, Alan(v1, i * 10, 10));
            var harf = new byte[hSayi];
            var okur = new BitOkuyucu(b, o + baslik, hBoy, hBos);
            for (int i = 0; i < hSayi; i++) harf[i] = (byte)h[i & 3].Sonraki(okur);
            if (hSayi > 0) foreach (var x in h) if (x.Durum != 0) throw Bozuk();

            var l = new Tablo(siklik, 0, 20, LDurum, Alan(v2, 32, 10));
            var m = new Tablo(siklik, 20, 20, MDurum, Alan(v2, 42, 10));
            var d = new Tablo(siklik, 40, 64, DDurum, Alan(v2, 52, 10));
            okur = new BitOkuyucu(b, o + baslik + hBoy, esBoy, esBos);
            int yer = 0, uzaklik = 0;
            for (int i = 0; i < esSayi; i++)
            {
                int boy = Deger(l, okur, LTaban, LEk), es = Deger(m, okur, MTaban, MEk), yeni = Deger(d, okur, DTaban, DEk);
                if (yeni != 0) uzaklik = yeni;                      // 0: önceki uzaklık
                c.Duz(harf, yer, boy);
                yer += boy;
                c.Geriden(uzaklik, es);
            }
            if (esSayi > 0 && (l.Durum | m.Durum | d.Durum) != 0) throw Bozuk();
            return o + baslik + hBoy + esBoy;
        }

        static int Deger(Tablo t, BitOkuyucu o, int[] taban, int[] ek)
        {
            int s = t.Sonraki(o);           // durum bitleri önce, değerin ek bitleri sonra gelir
            return taban[s] + o.Al(ek[s]);
        }

        /// <summary>360 simge sıklığı (L 20, M 20, D 64, harf 256), değişken boylu kodlarla, düşük bitten başlayarak.</summary>
        static int[] Sikliklar(byte[] b, int o, int son)
        {
            var s = new int[360];
            if (o == son) return s;
            uint birikim = 0;
            int var_ = 0;
            for (int i = 0; i < 360; i++)
            {
                while (var_ <= 24 && o < son) { birikim |= (uint)b[o++] << var_; var_ += 8; }
                int x = (int)(birikim & 31), n;
                if ((x & 3) == 0) { n = 2; s[i] = 0; }
                else if ((x & 3) == 2) { n = 2; s[i] = 1; }
                else if ((x & 7) == 1) { n = 3; s[i] = 2; }
                else if ((x & 7) == 5) { n = 3; s[i] = 3; }
                else if ((x & 7) == 3) { n = 5; s[i] = 4 + (x >> 3); }
                else if ((x & 15) == 7) { n = 8; s[i] = 8 + (int)(birikim >> 4 & 15); }
                else { n = 14; s[i] = 24 + (int)(birikim >> 4 & 0x3FF); }
                if (n > var_) throw Bozuk();
                birikim >>= n;
                var_ -= n;
            }
            if (var_ >= 8 || o != son) throw Bozuk();
            return s;
        }
    }
}
