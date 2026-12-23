// Mac'teki bir klasörü bilgisayardaki klasöre eşitler. Yön tektir: Mac diskine hiçbir şey yazılmaz.
// Bilgisayarda hiçbir şey silinmez; değişen dosyanın eskisi "_DiskBridge-old" klasöründe saklanır.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace MacWinDiskBridge
{
    public class EsitlemePlani
    {
        public class Dosya
        {
            public Oge O;
            public string Yol;          // Mac'teki yolu
            public string Hedef;        // hedefe göre Windows yolu
            public bool HedefYeni;      // bilgisayardaki dosya daha sonra değişmiş
        }

        public readonly List<string> Klasorler = new List<string>();
        public readonly List<Dosya> Yeni = new List<Dosya>(), Degisen = new List<Dosya>();
        public long Ayni;
        public long Bayt { get { return Yeni.Concat(Degisen).Aggregate(0L, (n, x) => Kullanim.Topla(n, x.O.Boyut)); } }
        /// <summary>Eşitlenemeyecekler ve nedenleri.</summary>
        public readonly List<KeyValuePair<string, string>> Sorunlar = new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, string>> Atlanan = new List<KeyValuePair<string, string>>();
        /// <summary>Kopyada bulunmayacak Mac bilgileri; zaten eşit olan dosyalar da içindedir.</summary>
        public readonly List<KeyValuePair<string, string>> EkKayip = new List<KeyValuePair<string, string>>();
    }

    public class Esitleyici
    {
        public const string EskiKlasoru = "_DiskBridge-old";
        readonly Birim birim;
        readonly string hedef;
        readonly CancellationToken iptal;
        readonly Action<string> ilerleme;
        readonly Kopyalayici kopya;
        readonly HashSet<string> guvenli = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string eskiler;

        public Sonuc Sonuc { get { return kopya.Sonuc; } }
        /// <summary>Bu çalışmada eskilerin konduğu klasör; hiçbiri değişmediyse null.</summary>
        public string Eskiler { get { return eskiler; } }

        public Esitleyici(Birim birim, string hedef, bool dogrula, CancellationToken iptal, Action<string> ilerleme)
        {
            this.birim = birim;
            this.iptal = iptal;
            this.ilerleme = ilerleme ?? (x => { });
            HedefYeri.Denetle(hedef, -1);
            this.hedef = Kopyalayici.UzunYol(hedef);
            kopya = new Kopyalayici(birim, iptal, this.ilerleme) { Dogrula = dogrula };
        }

        // --- önizleme ---

        /// <summary>İki tarafı karşılaştırır; hiçbir yere yazmaz.</summary>
        public EsitlemePlani Planla(uint klasor)
        {
            var p = new EsitlemePlani();
            Gez(p, klasor, "", "", new HashSet<uint>());
            return p;
        }

        void Gez(EsitlemePlani p, uint cnid, string yol, string goreli, HashSet<uint> atalar)
        {
            iptal.ThrowIfCancellationRequested();
            if (atalar.Contains(cnid)) { Ekle(p.Atlanan, yol, "kendi içine dönen klasör bağı"); return; }
            if (atalar.Count > Kopyalayici.EnDerin) { Ekle(p.Sorunlar, yol, Kopyalayici.CokDerin); return; }
            atalar.Add(cnid);
            ilerleme(yol);
            List<Oge> l;
            try { l = birim.Listele(cnid); }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi e) { Ekle(p.Sorunlar, yol == "" ? "/" : yol, e.Message); atalar.Remove(cnid); return; }
            var kullanilan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (goreli == "") kullanilan.Add(EskiKlasoru);
            // Windows'ta çakışan adlara verilen numaralar her çalışmada aynı olmalı: sıra yalnızca diskteki ada bağlıdır.
            foreach (var o in l.OrderBy(x => x.HamAd ?? x.Ad, StringComparer.Ordinal))
            {
                iptal.ThrowIfCancellationRequested();
                string y = yol + "/" + o.Ad;
                if (o.Sembolik) { Ekle(p.Atlanan, y, "sembolik bağ"); continue; }
                string ad = TekAd(Kopyalayici.GuvenliAd(o.Ad), kullanilan), g = goreli == "" ? ad : goreli + "\\" + ad;
                try
                {
                    if (o.Klasor) KlasorPlanla(p, o, y, g, atalar); else DosyaPlanla(p, o, y, g);
                }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi e) { Ekle(p.Sorunlar, y, e.Message); }
                catch (IOException e) { Ekle(p.Sorunlar, y, e.Message); }
                catch (UnauthorizedAccessException e) { Ekle(p.Sorunlar, y, e.Message); }
            }
            atalar.Remove(cnid);
        }

        static void Ekle(List<KeyValuePair<string, string>> l, string yol, string neden)
        {
            l.Add(new KeyValuePair<string, string>(yol, neden));
        }

        internal static string TekAd(string ad, HashSet<string> kullanilan)
        {
            string uz = Path.GetExtension(ad), kok = ad.Substring(0, ad.Length - uz.Length), s = ad;
            for (int n = 2; !kullanilan.Add(s); n++) s = kok + " (" + n + ")" + uz;
            return s;
        }

        static bool Baglanti(string yol) { return (File.GetAttributes(yol) & FileAttributes.ReparsePoint) != 0; }

        void KlasorPlanla(EsitlemePlani p, Oge o, string y, string g, HashSet<uint> atalar)
        {
            string tam = Path.Combine(hedef, g);
            if (File.Exists(tam)) { Ekle(p.Sorunlar, y, "hedefte aynı adda bir dosya var"); return; }
            if (!Directory.Exists(tam)) p.Klasorler.Add(g);
            else if (Baglanti(tam)) { Ekle(p.Sorunlar, y, "hedefteki klasör başka bir yeri gösteren bir bağlantı"); return; }
            EkBak(p, o, y, tam);
            Gez(p, o.Cnid, y, g, atalar);
        }

        void EkBak(EsitlemePlani p, Oge o, string y, string tam)
        {
            bool icerik;
            string kayip = Kopyalayici.EkKaybi(birim, o, Path.GetDirectoryName(tam), Path.GetFileName(tam), out icerik);
            if (kayip != null) Ekle(p.EkKayip, y, kayip);
        }

        void DosyaPlanla(EsitlemePlani p, Oge o, string y, string g)
        {
            string tam = Path.Combine(hedef, g);
            var d = new EsitlemePlani.Dosya { O = o, Yol = y, Hedef = g };
            if (Directory.Exists(tam)) { Ekle(p.Sorunlar, y, "hedefte aynı adda bir klasör var"); return; }
            var f = new FileInfo(tam);
            if (f.Exists && Baglanti(tam)) { Ekle(p.Sorunlar, y, "hedefteki dosya başka bir yeri gösteren bir bağlantı"); return; }
            EkBak(p, o, y, tam);
            if (!f.Exists) { p.Yeni.Add(d); return; }
            if (f.Length == o.Boyut)
            {
                if (o.Degisme == null ? AyniIcerik(o, tam) : Math.Abs((f.LastWriteTimeUtc - o.Degisme.Value).TotalSeconds) <= 2)
                {
                    p.Ayni++;
                    return;
                }
            }
            d.HedefYeni = o.Degisme != null && f.LastWriteTimeUtc > o.Degisme.Value.AddSeconds(2);
            p.Degisen.Add(d);
        }

        bool AyniIcerik(Oge o, string tam)
        {
            using (var h = SHA256.Create())
            using (var h2 = SHA256.Create())
            using (var f = new FileStream(tam, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                foreach (var x in birim.Icerik(o, 0, o.Boyut))
                {
                    iptal.ThrowIfCancellationRequested();
                    h.TransformBlock(x, 0, x.Length, null, 0);
                }
                h.TransformFinalBlock(new byte[0], 0, 0);
                return h.Hash.SequenceEqual(h2.ComputeHash(f));
            }
        }

        // --- uygulama ---

        /// <summary>Planı uygular. Yarıda kesilirse yeni bir plan kalanı bulur; tamamlanan dosyalar yeniden kopyalanmaz.</summary>
        public void Uygula(EsitlemePlani p)
        {
            foreach (string g in p.Klasorler) Dene(g, () => { KlasorHazirla(g); Sonuc.Klasor++; });
            foreach (var d in p.Yeni) Dene(d.Yol, () => Kopyala(d, false));
            foreach (var d in p.Degisen) Dene(d.Yol, () => Kopyala(d, File.Exists(Path.Combine(hedef, d.Hedef))));
            var kopyalanamayan = new HashSet<string>(Sonuc.Hatalar.Select(x => x.Key));
            Sonuc.EkKayip.AddRange(p.EkKayip.Where(x => !kopyalanamayan.Contains(x.Key)));
        }

        void Dene(string yol, Action is_)
        {
            iptal.ThrowIfCancellationRequested();
            try { is_(); }
            catch (OperationCanceledException) { throw; }
            catch (DiskAyrildiHatasi) { throw; }
            catch (Exception e)
            {
                int kod = e.HResult & 0xFFFF;
                if (e is IOException && (kod == 112 || kod == 39)) throw new DiskHatasi("Hedef diskte yer kalmadı.");
                Ekle(Sonuc.Hatalar, yol, e.Message);
            }
        }

        /// <summary>Hedefin altındaki klasörü oluşturur; yolun hiçbir basamağı başka yere gitmemelidir.</summary>
        string KlasorHazirla(string goreli)
        {
            string tam = hedef;
            if (goreli == "") return tam;
            foreach (string ad in goreli.Split('\\'))
            {
                tam = Path.Combine(tam, ad);
                if (guvenli.Contains(tam)) continue;
                Directory.CreateDirectory(tam);
                if (Baglanti(tam)) throw new DiskHatasi("Hedefteki klasör başka bir yeri gösteren bir bağlantı.");
                guvenli.Add(tam);
            }
            return tam;
        }

        void Kopyala(EsitlemePlani.Dosya d, bool degisen)
        {
            string goreliKlasor = Path.GetDirectoryName(d.Hedef), klasor = KlasorHazirla(goreliKlasor), tam = Path.Combine(hedef, d.Hedef);
            kopya.GeciciyeYaz(d.O, klasor, d.Yol, gecici =>
            {
                if (!degisen) { File.Move(gecici, tam); return; }       // arada oluşmuş dosya ezilmez, hata verir
                if (eskiler == null) eskiler = YeniEskiKlasoru();
                string saklanan = Path.Combine(KlasorHazirla(Path.Combine(eskiler, goreliKlasor)), Path.GetFileName(d.Hedef));
                File.Move(tam, saklanan);
                try { File.Move(gecici, tam); }
                catch
                {
                    File.Move(saklanan, tam);
                    throw;
                }
            });
            Sonuc.Dosya++;
        }

        string YeniEskiKlasoru()
        {
            string s = EskiKlasoru + "\\" + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"), a = s;
            for (int n = 2; Directory.Exists(Path.Combine(hedef, a)) || File.Exists(Path.Combine(hedef, a)); n++) a = s + " (" + n + ")";
            return a;
        }
    }
}
