// Mac birimindeki öğeleri Windows klasörüne kopyalar.
// Hedefte var olan dosyaların üzerine yazmaz.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    public class Sonuc
    {
        public long Dosya, Klasor, Bayt, Ayni, Dogrulanan;
        public readonly List<KeyValuePair<string, string>> Atlanan =
            new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, string>> Hatalar =
            new List<KeyValuePair<string, string>>();
    }

    public class Kopyalayici
    {
        static readonly HashSet<string> Ayrilmis = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };

        static Kopyalayici()
        {
            foreach (char c in "123456789¹²³")
            {
                Ayrilmis.Add("COM" + c);
                Ayrilmis.Add("LPT" + c);
            }
        }

        readonly Birim birim;
        readonly CancellationToken iptal;
        readonly Action<string> ilerleme;
        public readonly Sonuc Sonuc = new Sonuc();
        /// <summary>Her dosyayı yazdıktan sonra hedeften geri okuyup SHA-256 ile karşılaştırır.</summary>
        public bool Dogrula;

        public Kopyalayici(Birim birim, CancellationToken iptal, Action<string> ilerleme)
        {
            this.birim = birim;
            this.iptal = iptal;
            this.ilerleme = ilerleme ?? (x => { });
        }

        /// <summary>Diskten gelen adı Windows'ta geçerli ve zararsız bir ada çevirir.</summary>
        public static string GuvenliAd(string ad)
        {
            var s = new StringBuilder(ad.Length);
            foreach (char c in ad)
                s.Append(c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0 ? '_' : c);
            ad = s.ToString().TrimEnd(' ', '.');
            if (ad == "") ad = "_";
            if (Ayrilmis.Contains(ad.Split('.')[0].TrimEnd())) ad = "_" + ad;
            if (ad.Length > 240)
            {
                int nokta = ad.LastIndexOf('.');
                string uz = nokta > 0 && ad.Length - nokta <= 20 ? ad.Substring(nokta) : "";
                int kes = 240 - uz.Length;
                if (char.IsHighSurrogate(ad[kes - 1])) kes--;
                ad = ad.Substring(0, kes).TrimEnd(' ', '.') + uz;
            }
            return ad;
        }

        internal static string UzunYol(string yol)
        {
            yol = Path.GetFullPath(yol);
            if (yol.StartsWith(@"\\?\", StringComparison.Ordinal)) return yol;
            return yol.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + yol.Substring(2) : @"\\?\" + yol;
        }

        static string BosAd(string klasor, string ad, HashSet<string> kullanilan)
        {
            string uz = Path.GetExtension(ad), kok = ad.Substring(0, ad.Length - uz.Length), aday = ad;
            for (int n = 2; kullanilan.Contains(aday) || File.Exists(Path.Combine(klasor, aday))
                    || Directory.Exists(Path.Combine(klasor, aday)); n++)
                aday = kok + " (" + n + ")" + uz;
            return aday;
        }

        /// <summary>Kopyalanacak toplam boyutu bulur. Okunamayanları saymaz.</summary>
        public long BoyutHesapla(IEnumerable<Oge> ogeler)
        {
            return Hesapla(ogeler, new HashSet<uint>());
        }

        long Hesapla(IEnumerable<Oge> ogeler, HashSet<uint> atalar)
        {
            long t = 0;
            foreach (var o in ogeler)
            {
                iptal.ThrowIfCancellationRequested();
                if (!o.Klasor) { if (!o.Sembolik) t += o.Boyut; continue; }
                if (atalar.Count > 200 || !atalar.Add(o.Cnid)) continue;
                try { t += Hesapla(birim.Listele(o.Cnid), atalar); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { }
                atalar.Remove(o.Cnid);
            }
            return t;
        }

        public void Kopyala(IEnumerable<Oge> ogeler, string hedef)
        {
            hedef = UzunYol(hedef);
            Directory.CreateDirectory(hedef);
            Grup(ogeler, hedef, "", new HashSet<uint>());
        }

        void Grup(IEnumerable<Oge> ogeler, string hedef, string yol, HashSet<uint> atalar)
        {
            var kullanilan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in ogeler)
            {
                iptal.ThrowIfCancellationRequested();
                string ogeYolu = yol + "/" + o.Ad;
                try
                {
                    if (o.Klasor) KlasorKopyala(o, hedef, ogeYolu, atalar, kullanilan);
                    else if (o.Sembolik) Atla(ogeYolu, "sembolik bağ");
                    else DosyaKopyala(o, hedef, ogeYolu, kullanilan);
                }
                catch (OperationCanceledException) { throw; }
                catch (DiskAyrildiHatasi) { throw; }
                catch (Exception e)     // tek bozuk dosya tüm kopyayı durdurmasın
                {
                    int kod = e.HResult & 0xFFFF;
                    if (e is IOException && (kod == 112 || kod == 39))
                        throw new DiskHatasi("Hedef diskte yer kalmadı.");
                    Sonuc.Hatalar.Add(new KeyValuePair<string, string>(ogeYolu, e.Message));
                }
            }
        }

        void Atla(string yol, string neden)
        {
            Sonuc.Atlanan.Add(new KeyValuePair<string, string>(yol, neden));
        }

        void KlasorKopyala(Oge o, string hedef, string yol, HashSet<uint> atalar,
            HashSet<string> kullanilan)
        {
            if (atalar.Count > 200 || atalar.Contains(o.Cnid))
            {
                Atla(yol, "kendi içine dönen klasör bağı");
                return;
            }
            string ad = GuvenliAd(o.Ad), tam = Path.Combine(hedef, ad);
            bool engel = File.Exists(tam) || Directory.Exists(tam)
                && (File.GetAttributes(tam) & FileAttributes.ReparsePoint) != 0;
            if (engel || kullanilan.Contains(ad))
            {
                ad = BosAd(hedef, ad, kullanilan);
                tam = Path.Combine(hedef, ad);
            }
            kullanilan.Add(ad);
            Directory.CreateDirectory(tam);
            Sonuc.Klasor++;
            atalar.Add(o.Cnid);
            try { Grup(birim.Listele(o.Cnid), tam, yol, atalar); }
            finally { atalar.Remove(o.Cnid); }
        }

        void GeriOku(string dosya, byte[] beklenen)
        {
            using (var h = SHA256.Create())
            using (var f = new FileStream(dosya, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                var b = new byte[1 << 20];
                for (int n; (n = f.Read(b, 0, b.Length)) > 0; h.TransformBlock(b, 0, n, null, 0))
                    iptal.ThrowIfCancellationRequested();
                h.TransformFinalBlock(b, 0, 0);
                if (!h.Hash.SequenceEqual(beklenen))
                    throw new DiskHatasi("Kopya doğrulanamadı: hedeften geri okunan içerik farklı.");
            }
            Sonuc.Dogrulanan++;
        }

        void DosyaKopyala(Oge o, string hedef, string yol, HashSet<string> kullanilan)
        {
            string ad = GuvenliAd(o.Ad), tam = Path.Combine(hedef, ad);
            if (!kullanilan.Contains(ad) && o.Degisme != null)
            {
                var f = new FileInfo(tam);
                if (f.Exists && f.Length == o.Boyut
                    && Math.Abs((f.LastWriteTimeUtc - o.Degisme.Value).TotalSeconds) <= 2)
                {
                    kullanilan.Add(ad);
                    Sonuc.Ayni++;
                    return;
                }
            }
            ad = BosAd(hedef, ad, kullanilan);
            tam = Path.Combine(hedef, ad);
            string gecici = Path.Combine(hedef, "~dk-" + Guid.NewGuid().ToString("N") + ".yarim");
            long yazilan = 0;
            ilerleme(yol);
            try
            {
                byte[] ozet = null;
                using (var h = Dogrula ? SHA256.Create() : null)
                using (var f = new FileStream(gecici, FileMode.CreateNew, FileAccess.Write))
                {
                    foreach (var p in birim.Icerik(o, 0, o.Boyut))
                    {
                        iptal.ThrowIfCancellationRequested();
                        f.Write(p, 0, p.Length);
                        if (h != null) h.TransformBlock(p, 0, p.Length, null, 0);
                        yazilan += p.Length;
                        Sonuc.Bayt += p.Length;
                        ilerleme(yol);
                    }
                    if (h != null)
                    {
                        h.TransformFinalBlock(new byte[0], 0, 0);
                        ozet = h.Hash;
                        f.Flush(true);
                    }
                }
                if (yazilan != o.Boyut) throw new DiskHatasi("Dosya eksik okundu.");
                if (ozet != null) GeriOku(gecici, ozet);
                if (o.Degisme != null) File.SetLastWriteTimeUtc(gecici, o.Degisme.Value);
                File.Move(gecici, tam);     // var olan dosyayı ezmez
            }
            catch
            {
                Sonuc.Bayt -= yazilan;
                try { File.Delete(gecici); } catch (Exception) { }
                throw;
            }
            kullanilan.Add(ad);
            Sonuc.Dosya++;
        }
    }
}
