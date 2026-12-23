// Diskte neyin ne kadar yer tuttuğu: klasör boyutları, harita yerleşimi ve en büyük dosyalar.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;

namespace MacWinDiskBridge
{
    public class KullanimDugum
    {
        public string Ad;
        public Konum Yer;               // klasörün kendisi
        public KullanimDugum Ust;
        public long Boyut, Dosya;       // alt klasörler dahil
        public long Dogrudan;           // doğrudan içindeki dosyaların toplamı
        public readonly List<KullanimDugum> Alt = new List<KullanimDugum>();
    }

    public class Kullanim
    {
        public const int EnBuyukSayisi = 500;

        public KullanimDugum Kok;
        public List<Bulunan> Buyukler = new List<Bulunan>();
        public int Okunamayan;

        /// <summary>Klasörü ve altını gezer. Dosyaların kendi boyutlarını toplar; diskteki sıkıştırma ve ortak bloklar sayılmaz.</summary>
        public static Kullanim Topla(Konum kok, CancellationToken iptal, Action<long, string> ilerleme)
        {
            var s = new Kullanim { Kok = new KullanimDugum { Ad = kok.Ad, Yer = kok } };
            var gezilen = new HashSet<uint> { kok.Cnid };
            var baglar = new HashSet<uint>();
            var sira = new Stack<KullanimDugum>();
            var hepsi = new List<KullanimDugum>();
            long esik = 0, dosya = 0;
            sira.Push(s.Kok);
            while (sira.Count > 0)
            {
                iptal.ThrowIfCancellationRequested();
                var d = sira.Pop();
                hepsi.Add(d);
                List<Oge> l;
                try { l = d.Yer.B.Listele(d.Yer.Cnid); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { s.Okunamayan++; continue; }
                ilerleme(dosya, d.Yer.Yol);
                foreach (var o in l)
                {
                    if (o.Klasor)
                    {
                        if (!gezilen.Add(o.Cnid)) continue;
                        var alt = new KullanimDugum { Ad = o.Ad, Yer = d.Yer.Alt(o), Ust = d };
                        d.Alt.Add(alt);
                        sira.Push(alt);
                        continue;
                    }
                    if (o.Sembolik || o.Bag && !baglar.Add(o.Cnid)) continue;   // sabit bağın içeriği bir kez sayılır
                    dosya++;
                    d.Dosya++;
                    d.Dogrudan = Topla(d.Dogrudan, o.Boyut);
                    if (o.Boyut <= esik) continue;
                    s.Buyukler.Add(new Bulunan { O = o, Yer = d.Yer });
                    if (s.Buyukler.Count >= EnBuyukSayisi * 4) esik = s.Kisalt();
                }
            }
            s.Kisalt();
            for (int i = hepsi.Count - 1; i >= 0; i--)          // çocuklar listede her zaman üstlerinden sonradır
            {
                var d = hepsi[i];
                d.Boyut = Topla(d.Boyut, d.Dogrudan);
                d.Alt.Sort((a, b) => b.Boyut.CompareTo(a.Boyut));
                if (d.Ust == null) continue;
                d.Ust.Boyut = Topla(d.Ust.Boyut, d.Boyut);
                d.Ust.Dosya += d.Dosya;
            }
            return s;
        }

        /// <summary>Bozuk bir kayıttaki uydurma boyut toplamı taşırmasın.</summary>
        public static long Topla(long a, long b)
        {
            if (b <= 0) return a;
            return a > long.MaxValue - b ? long.MaxValue : a + b;
        }

        long Kisalt()
        {
            Buyukler = Buyukler.OrderByDescending(x => x.O.Boyut).Take(EnBuyukSayisi).ToList();
            return Buyukler.Count < EnBuyukSayisi ? 0 : Buyukler[Buyukler.Count - 1].O.Boyut;
        }

        /// <summary>Alanları boyutla orantılı, olabildiğince kareye yakın dikdörtgenler. boylar büyükten küçüğe sıralı ve pozitif olmalı.</summary>
        public static List<Rect> Yerlestir(IList<long> boylar, double en, double yuk)
        {
            var s = new List<Rect>();
            double toplam = boylar.Sum(x => (double)x), x0 = 0, y0 = 0;
            if (toplam <= 0 || en <= 0 || yuk <= 0) return s;
            double olcek = en * yuk / toplam;
            for (int i = 0; i < boylar.Count; )
            {
                double kisa = Math.Min(en - x0, yuk - y0), alan = 0, onceki = double.MaxValue;
                int j = i;
                while (j < boylar.Count)
                {
                    double yeni = alan + boylar[j] * olcek;
                    double buyuk = boylar[i] * olcek, kucuk = boylar[j] * olcek;
                    double oran = Math.Max(kisa * kisa * buyuk / (yeni * yeni), yeni * yeni / (kisa * kisa * kucuk));
                    if (oran > onceki) break;
                    onceki = oran;
                    alan = yeni;
                    j++;
                }
                if (j == i) { j = i + 1; alan = boylar[i] * olcek; }
                bool dik = en - x0 >= yuk - y0;                 // satır, boş alanın kısa kenarına dizilir
                // Çok ince bir artıkta yuvarlama hatası büyür; satır dışarı taşmasın.
                double kalin = kisa <= 0 ? 0 : Math.Min(alan / kisa, Math.Max(en - x0, yuk - y0)), o = 0;
                for (; i < j; i++)
                {
                    double boy = kalin <= 0 ? 0 : Math.Min(boylar[i] * olcek / kalin, Math.Max(0, kisa - o));
                    s.Add(dik ? new Rect(x0, y0 + o, kalin, boy) : new Rect(x0 + o, y0, boy, kalin));
                    o += boy;
                }
                if (dik) x0 = Math.Min(en, x0 + kalin); else y0 = Math.Min(yuk, y0 + kalin);
            }
            return s;
        }
    }
}
