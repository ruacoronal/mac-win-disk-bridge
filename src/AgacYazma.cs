// Dizin ağacına (B-ağacı) kayıt ekleme, silme ve ağacın tam denetimi.
// Yazmalar doğrudan diske değil, kaynağın bellekteki katmanına gider.
using System;
using System.Collections.Generic;

namespace MacWinDiskBridge
{
    partial class BAgaci
    {
        class DugumY
        {
            public uint No, Ileri, Geri;
            public int Tur, Yukseklik;
            public List<byte[]> K = new List<byte[]>();
        }

        class HaritaParcasi
        {
            public long Konum;      // ağaç dosyasındaki bayt konumu
            public int Boy;
        }

        /// <summary>Ağaç dosyasını büyütür ve yeni okuyucuyu döndürür.</summary>
        public Func<int, CatalOkuyucu> Buyutucu;
        List<HaritaParcasi> harita;
        uint sonHaritaDugumu;

        static Exception Bozuk(string ne)
        {
            return new DiskHatasi("Dizin ağacı tutarsız: " + ne + ".");
        }

        // --- düğüm okuma ve yazma ---

        DugumY Al(uint no)
        {
            int n = dugumBoyu;
            if (no == 0 || no >= toplam) throw Bozuk("geçersiz düğüm " + no);
            var b = o.Oku((long)no * n, n);
            if (b.Length != n) throw Bozuk("düğüm " + no + " okunamadı");
            var d = new DugumY
            {
                No = no, Ileri = Coz.U32(b, 0), Geri = Coz.U32(b, 4), Tur = (sbyte)b[8], Yukseklik = b[9]
            };
            int adet = Coz.U16(b, 10);
            if (d.Tur != 0 && d.Tur != -1 || 14 + 2 * (adet + 1) > n) throw Bozuk("düğüm " + no);
            int bas = Coz.U16(b, n - 2);
            for (int i = 0; i < adet; i++)
            {
                int son = Coz.U16(b, n - 2 * (i + 2));
                if (bas < 14 || son <= bas || son > n - 2 * (adet + 1) || (bas & 1) != 0)
                    throw Bozuk("düğüm " + no);
                var k = Coz.Kes(b, bas, son - bas);
                int boy = Coz.U16(k, 0);
                if (boy < 6 || boy > enUzun || GovdeKonumu(k, d.Tur) + 4 > k.Length)
                    throw Bozuk("düğüm " + no);
                d.K.Add(k);
                bas = son;
            }
            return d;
        }

        bool Sigar(List<byte[]> k, int bas, int adet)
        {
            int t = 14 + 2 * (adet + 1);
            for (int i = bas; i < bas + adet; i++) t += k[i].Length;
            return t <= dugumBoyu;
        }

        void Koy(DugumY d)
        {
            if (!Sigar(d.K, 0, d.K.Count)) throw Bozuk("düğüm taştı");
            var b = new byte[dugumBoyu];
            Yaz.U32(b, 0, d.Ileri);
            Yaz.U32(b, 4, d.Geri);
            b[8] = (byte)d.Tur;
            b[9] = (byte)d.Yukseklik;
            Yaz.U16(b, 10, d.K.Count);
            int k = 14;
            for (int i = 0; i < d.K.Count; i++)
            {
                Yaz.U16(b, dugumBoyu - 2 * (i + 1), k);
                Buffer.BlockCopy(d.K[i], 0, b, k, d.K[i].Length);
                k += d.K[i].Length;
            }
            Yaz.U16(b, dugumBoyu - 2 * (d.K.Count + 1), k);
            o.Yaz((long)d.No * dugumBoyu, b);
        }

        void BaslikYaz()
        {
            var b = new byte[30];
            Yaz.U16(b, 0, derinlik);
            Yaz.U32(b, 2, kok);
            Yaz.U32(b, 6, yaprakKaydi);
            Yaz.U32(b, 10, ilkYaprak);
            Yaz.U32(b, 14, sonYaprak);
            Yaz.U16(b, 18, dugumBoyu);
            Yaz.U16(b, 20, enUzun);
            Yaz.U32(b, 22, toplam);
            Yaz.U32(b, 26, bosDugum);
            o.Yaz(14, b);
        }

        // --- anahtarlar ---

        int GovdeKonumu(byte[] k, int tur)
        {
            int boy = tur == 0 && (oznitelik & 4) == 0 ? enUzun : Coz.U16(k, 0);
            return 2 + boy + (boy & 1);
        }

        uint Cocuk(byte[] k) { return Coz.U32(k, GovdeKonumu(k, 0)); }

        byte[] DizinKaydi(byte[] ilk, uint no)
        {
            int govde = GovdeKonumu(ilk, 0);
            var k = new byte[govde + 4];
            Buffer.BlockCopy(ilk, 0, k, 0, 2 + Coz.U16(ilk, 0));
            Yaz.U32(k, govde, no);
            return k;
        }

        /// <summary>Anahtarı aranandan büyük olmayan son kaydın sırası (dizin düğümü için).</summary>
        int DalSec(DugumY d, byte[] anahtar)
        {
            int alt = 0, ust = d.K.Count - 1;
            while (alt < ust)
            {
                int orta = (alt + ust + 1) / 2;
                if (karsilastir(d.K[orta], anahtar) <= 0) alt = orta; else ust = orta - 1;
            }
            return alt;
        }

        static void DerinlikDenetle(int kat)
        {
            if (kat > 16) throw Bozuk("çok derin");
        }

        public byte[] Bul(byte[] anahtar)
        {
            if (kok == 0) return null;
            uint no = kok;
            for (int kat = 0; ; kat++)
            {
                DerinlikDenetle(kat);
                var d = Al(no);
                if (d.K.Count == 0) throw Bozuk("boş düğüm");
                int i = DalSec(d, anahtar);
                if (d.Tur == 0) { no = Cocuk(d.K[i]); continue; }
                return karsilastir(d.K[i], anahtar) == 0 ? d.K[i] : null;
            }
        }

        public byte[] Govde(byte[] kayit)
        {
            int g = GovdeKonumu(kayit, -1);
            return Coz.Kes(kayit, g, kayit.Length - g);
        }

        public static byte[] KayitYap(byte[] anahtar, byte[] govde)
        {
            var k = new byte[anahtar.Length + govde.Length];
            anahtar.CopyTo(k, 0);
            govde.CopyTo(k, anahtar.Length);
            return k;
        }

        // --- değiştirme ---

        /// <summary>Aynı anahtarlı kaydın gövdesini aynı boyda yenisiyle değiştirir.</summary>
        public void Degistir(byte[] kayit)
        {
            uint no = kok;
            for (int kat = 0; ; kat++)
            {
                DerinlikDenetle(kat);
                var d = Al(no);
                int i = DalSec(d, kayit);
                if (d.Tur == 0) { no = Cocuk(d.K[i]); continue; }
                if (karsilastir(d.K[i], kayit) != 0 || d.K[i].Length != kayit.Length)
                    throw Bozuk("değiştirilecek kayıt bulunamadı");
                d.K[i] = kayit;
                Koy(d);
                return;
            }
        }

        public void Ekle(byte[] kayit)
        {
            if (kok == 0)
            {
                var d = new DugumY { No = DugumAyir(), Tur = -1, Yukseklik = 1 };
                d.K.Add(kayit);
                Koy(d);
                kok = ilkYaprak = sonYaprak = d.No;
                derinlik = 1;
            }
            else KokGuncelle(EkleIc(kok, kayit, 0));
            yaprakKaydi++;
            BaslikYaz();
        }

        public void Sil(byte[] anahtar)
        {
            if (kok == 0) throw Bozuk("silinecek kayıt yok");
            KokGuncelle(SilIc(kok, anahtar, 0));
            yaprakKaydi--;
            BaslikYaz();
        }

        void KokGuncelle(List<byte[]> r)
        {
            if (r.Count == 0)
            {
                kok = ilkYaprak = sonYaprak = 0;
                derinlik = 0;
                return;
            }
            if (r.Count > 1)
            {
                var d = new DugumY { No = DugumAyir(), Tur = 0, Yukseklik = derinlik + 1 };
                d.K.AddRange(r);
                Koy(d);
                kok = d.No;
                derinlik++;
                return;
            }
            while (true)            // tek çocuklu kökü kaldır
            {
                var d = Al(kok);
                if (d.Tur != 0 || d.K.Count > 1) return;
                uint cocuk = Cocuk(d.K[0]);
                DugumBirak(kok);
                kok = cocuk;
                derinlik--;
            }
        }

        // Her iki işlev, düğümün üst düğümdeki yeni kayıtlarını döndürür (0, 1 veya 2 tane).

        List<byte[]> EkleIc(uint no, byte[] kayit, int kat)
        {
            DerinlikDenetle(kat);
            var d = Al(no);
            int i = DalSec(d, kayit);
            if (d.Tur == 0)
            {
                var r = EkleIc(Cocuk(d.K[i]), kayit, kat + 1);
                d.K.RemoveAt(i);
                d.K.InsertRange(i, r);
            }
            else
            {
                int c = karsilastir(d.K[i], kayit);
                if (c == 0) throw Bozuk("kayıt zaten var");
                d.K.Insert(c < 0 ? i + 1 : i, kayit);
            }
            return Yerlestir(d);
        }

        List<byte[]> SilIc(uint no, byte[] anahtar, int kat)
        {
            DerinlikDenetle(kat);
            var d = Al(no);
            int i = DalSec(d, anahtar);
            if (d.Tur == 0)
            {
                var r = SilIc(Cocuk(d.K[i]), anahtar, kat + 1);
                d.K.RemoveAt(i);
                d.K.InsertRange(i, r);
            }
            else
            {
                if (karsilastir(d.K[i], anahtar) != 0) throw Bozuk("silinecek kayıt bulunamadı");
                d.K.RemoveAt(i);
            }
            if (d.K.Count > 0) return Yerlestir(d);
            if (d.Geri != 0) { var g = Al(d.Geri); g.Ileri = d.Ileri; Koy(g); }
            if (d.Ileri != 0) { var s = Al(d.Ileri); s.Geri = d.Geri; Koy(s); }
            if (d.Tur == -1)
            {
                if (ilkYaprak == no) ilkYaprak = d.Ileri;
                if (sonYaprak == no) sonYaprak = d.Geri;
            }
            DugumBirak(no);
            return new List<byte[]>();
        }

        List<byte[]> Yerlestir(DugumY d)
        {
            var r = new List<byte[]>();
            int n = d.K.Count;
            if (!Sigar(d.K, 0, n))
            {
                int toplamBoy = 0, sol = 0, secilen = -1, enIyi = int.MaxValue;
                foreach (var k in d.K) toplamBoy += k.Length;
                for (int i = 1; i < n; i++)
                {
                    sol += d.K[i - 1].Length;
                    int fark = Math.Abs(toplamBoy - 2 * sol);
                    if (fark < enIyi && Sigar(d.K, 0, i) && Sigar(d.K, i, n - i))
                    {
                        enIyi = fark;
                        secilen = i;
                    }
                }
                if (secilen < 0) throw Bozuk("düğüm bölünemedi");
                var y = new DugumY
                {
                    No = DugumAyir(), Tur = d.Tur, Yukseklik = d.Yukseklik, Ileri = d.Ileri, Geri = d.No,
                    K = d.K.GetRange(secilen, n - secilen)
                };
                d.K.RemoveRange(secilen, n - secilen);
                d.Ileri = y.No;
                if (y.Ileri != 0) { var s = Al(y.Ileri); s.Geri = y.No; Koy(s); }
                else if (y.Tur == -1) sonYaprak = y.No;
                Koy(y);
                r.Add(DizinKaydi(y.K[0], y.No));
            }
            Koy(d);
            r.Insert(0, DizinKaydi(d.K[0], d.No));
            return r;
        }

        // --- düğüm haritası ---

        void HaritaYukle()
        {
            harita = new List<HaritaParcasi>();
            int n = dugumBoyu;
            uint no = 0;
            for (int tur = 0; ; tur++)
            {
                if (tur > 100000) throw Bozuk("harita döngüsü");
                var b = o.Oku((long)no * n, n);
                if (b.Length != n || b[8] != (no == 0 ? 1 : 2)) throw Bozuk("düğüm haritası");
                int s = no == 0 ? 2 : 0;        // başlık düğümünde üçüncü kayıt
                int bas = Coz.U16(b, n - 2 * (s + 1)), son = Coz.U16(b, n - 2 * (s + 2));
                if (bas < 14 || son <= bas || son > n) throw Bozuk("düğüm haritası");
                harita.Add(new HaritaParcasi { Konum = (long)no * n + bas, Boy = son - bas });
                sonHaritaDugumu = no;
                no = Coz.U32(b, 0);
                if (no == 0) return;
                if (no >= toplam) throw Bozuk("düğüm haritası");
            }
        }

        long HaritaBit()
        {
            long t = 0;
            foreach (var h in harita) t += h.Boy * 8L;
            return t;
        }

        void Isaretle(uint no, bool dolu)
        {
            long bit = no;
            foreach (var h in harita)
            {
                if (bit >= h.Boy * 8L) { bit -= h.Boy * 8L; continue; }
                var b = o.Oku(h.Konum + bit / 8, 1);
                byte m = (byte)(0x80 >> (int)(bit % 8));
                if ((b[0] & m) != 0 == dolu) throw Bozuk("düğüm haritası");
                b[0] ^= m;
                o.Yaz(h.Konum + bit / 8, b);
                return;
            }
            throw Bozuk("düğüm haritası");
        }

        uint DugumAyir()
        {
            if (harita == null) HaritaYukle();
            if (bosDugum == 0) Buyu();
            long taban = 0;
            foreach (var h in harita)
            {
                var b = o.Oku(h.Konum, h.Boy);
                for (int i = 0; i < b.Length; i++)
                {
                    if (b[i] == 0xFF) continue;
                    int j = 0;
                    while ((b[i] & 0x80 >> j) != 0) j++;
                    long no = taban + i * 8L + j;
                    if (no >= toplam) throw Bozuk("boş düğüm sayısı");
                    Isaretle((uint)no, true);
                    bosDugum--;
                    return (uint)no;
                }
                taban += h.Boy * 8L;
            }
            throw Bozuk("boş düğüm sayısı");
        }

        void DugumBirak(uint no)
        {
            if (harita == null) HaritaYukle();
            o.Yaz((long)no * dugumBoyu, new byte[dugumBoyu]);   // macOS boş düğümü sıfırlı bekler
            Isaretle(no, false);
            bosDugum++;
        }

        void Buyu()
        {
            if (Buyutucu == null) throw Bozuk("ağaç dolu");
            uint yeni = toplam;
            o = Buyutucu(dugumBoyu);
            toplam = (uint)(o.Boyut / dugumBoyu);
            bosDugum += toplam - yeni;
            while (HaritaBit() < toplam)        // yeni düğümler haritaya sığmıyor
            {
                var b = new byte[dugumBoyu];
                Yaz.U32(b, 4, sonHaritaDugumu);
                b[8] = 2;
                Yaz.U16(b, 10, 1);
                Yaz.U16(b, dugumBoyu - 2, 14);
                Yaz.U16(b, dugumBoyu - 4, dugumBoyu - 6);
                o.Yaz((long)yeni * dugumBoyu, b);
                var bag = new byte[4];
                Yaz.U32(bag, 0, yeni);
                o.Yaz((long)sonHaritaDugumu * dugumBoyu, bag);
                harita.Add(new HaritaParcasi { Konum = (long)yeni * dugumBoyu + 14, Boy = dugumBoyu - 20 });
                sonHaritaDugumu = yeni;
                Isaretle(yeni, true);
                bosDugum--;
                yeni++;
            }
        }

        // --- denetim ---

        /// <summary>Ağacın tamamını gezer; tutarsızlıkta hata verir. Her yaprak kaydını bildirir.</summary>
        public void Denetle(Action<byte[]> yaprak)
        {
            if ((oznitelik & 2) == 0) throw Bozuk("anahtar türü");
            if ((long)toplam * dugumBoyu > o.Boyut) throw Bozuk("düğüm sayısı");
            HaritaYukle();
            if (HaritaBit() < toplam) throw Bozuk("düğüm haritası");
            var dolu = new List<byte[]>();
            foreach (var h in harita) dolu.Add(o.Oku(h.Konum, h.Boy));
            Func<uint, bool> doluMu = no =>
            {
                long bit = no;
                foreach (var b in dolu)
                {
                    if (bit < b.Length * 8L) return (b[bit / 8] & 0x80 >> (int)(bit % 8)) != 0;
                    bit -= b.Length * 8L;
                }
                return false;
            };
            uint isaretli = 0;
            for (uint i = 0; i < toplam; i++) if (doluMu(i)) isaretli++;
            if (toplam - isaretli != bosDugum) throw Bozuk("boş düğüm sayısı");
            if (kok == 0)
            {
                if (derinlik != 0 || yaprakKaydi != 0) throw Bozuk("boş ağaç başlığı");
                return;
            }
            if (derinlik == 0 || derinlik > 16) throw Bozuk("derinlik");
            var onceki = new DugumY[derinlik + 1];
            uint ilk = 0;
            long kayit = 0, dugum = harita.Count;
            Action<uint, int, byte[], byte[]> gez = null;
            gez = (no, yukseklik, alt, ust) =>
            {
                var d = Al(no);
                dugum++;
                if (d.Yukseklik != yukseklik || d.Tur != (yukseklik == 1 ? -1 : 0) || d.K.Count == 0
                    || !doluMu(no)) throw Bozuk("düğüm " + no);
                var e = onceki[yukseklik];
                if (d.Geri != (e == null ? 0 : e.No) || e != null && e.Ileri != no)
                    throw Bozuk("düğüm bağları");
                onceki[yukseklik] = d;
                for (int i = 1; i < d.K.Count; i++)
                    if (karsilastir(d.K[i - 1], d.K[i]) >= 0) throw Bozuk("kayıt sırası");
                if (alt != null && karsilastir(alt, d.K[0]) > 0
                    || ust != null && karsilastir(d.K[d.K.Count - 1], ust) >= 0)
                    throw Bozuk("kayıt sırası");
                if (yukseklik == 1)
                {
                    if (ilk == 0) ilk = no;
                    kayit += d.K.Count;
                    foreach (var k in d.K) yaprak(k);
                    return;
                }
                for (int i = 0; i < d.K.Count; i++)
                    gez(Cocuk(d.K[i]), yukseklik - 1, d.K[i], i + 1 < d.K.Count ? d.K[i + 1] : ust);
            };
            gez(kok, derinlik, null, null);
            for (int i = 1; i <= derinlik; i++)
                if (onceki[i].Ileri != 0) throw Bozuk("düğüm bağları");
            if (ilk != ilkYaprak || onceki[1].No != sonYaprak || kayit != yaprakKaydi)
                throw Bozuk("başlık bilgisi");
            if (dugum != isaretli) throw Bozuk("düğüm haritası");
        }
    }
}
