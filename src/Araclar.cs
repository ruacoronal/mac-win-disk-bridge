// Araçlar: yinelenen dosyalar, fotoğraf ve video toplama, kopya doğrulama, dosya listesi. Mac diskini yalnızca okurlar.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    /// <summary>Klasörü ve altını gezer. Döngüye girmez, okunamayan klasörleri atlayıp sayar.</summary>
    public class Gezgin
    {
        readonly CancellationToken iptal;
        public int Okunamayan { get; private set; }
        public string Son { get; private set; }

        public Gezgin(CancellationToken iptal) { this.iptal = iptal; Son = ""; }

        /// <summary>girilsin false dönerse klasör ve altı atlanır.</summary>
        public IEnumerable<Bulunan> Gez(Konum kok, Func<Konum, Oge, bool> girilsin = null)
        {
            var gezilen = new HashSet<uint> { kok.Cnid };
            var sira = new Stack<Konum>();
            sira.Push(kok);
            while (sira.Count > 0)
            {
                iptal.ThrowIfCancellationRequested();
                var k = sira.Pop();
                List<Oge> l;
                try { l = k.B.Listele(k.Cnid); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { Okunamayan++; continue; }
                Son = k.Yol;
                foreach (var o in l)
                {
                    yield return new Bulunan { O = o, Yer = k };
                    if (o.Klasor && (girilsin == null || girilsin(k, o)) && gezilen.Add(o.Cnid)) sira.Push(k.Alt(o));
                }
            }
        }
    }

    public static class Ozet
    {
        /// <summary>Dosyanın ilk boy baytının SHA-256 özeti.</summary>
        public static byte[] Mac(Birim b, Oge o, long boy, CancellationToken iptal, Action<int> okundu)
        {
            using (var h = SHA256.Create())
            {
                long n = 0;
                foreach (var x in b.Icerik(o, 0, boy))
                {
                    iptal.ThrowIfCancellationRequested();
                    h.TransformBlock(x, 0, x.Length, null, 0);
                    n += x.Length;
                    okundu(x.Length);
                }
                if (n != boy) throw new DiskHatasi("Dosya eksik okundu.");
                h.TransformFinalBlock(new byte[0], 0, 0);
                return h.Hash;
            }
        }

        public static byte[] Bilgisayar(string yol, CancellationToken iptal)
        {
            using (var h = SHA256.Create())
            using (var f = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            {
                var b = new byte[1 << 20];
                for (int n; (n = f.Read(b, 0, b.Length)) > 0; h.TransformBlock(b, 0, n, null, 0)) iptal.ThrowIfCancellationRequested();
                h.TransformFinalBlock(b, 0, 0);
                return h.Hash;
            }
        }
    }

    // --- yinelenen dosyalar ---

    public class Yinelenen
    {
        const int Bas = 64 << 10;

        /// <summary>İçeriği aynı dosyalar; en çok yer kaplayandan başlar.</summary>
        public readonly List<List<Bulunan>> Gruplar = new List<List<Bulunan>>();
        public int Okunamayan { get; private set; }
        /// <summary>Her gruptan bir dosya kalsa boşalacak yer.</summary>
        public long Fazla { get { return Gruplar.Aggregate(0L, (n, g) => Kullanim.Topla(n, Artan(g))); } }
        public long Taranan { get; private set; }
        public long Okunacak { get; private set; }
        public long Okunan { get; private set; }

        static long Artan(List<Bulunan> g)
        {
            long n = 0;
            for (int i = 1; i < g.Count; i++) n = Kullanim.Topla(n, g[0].O.Boyut);
            return n;
        }

        /// <summary>Önce boyutlar, sonra dosyaların başı, en son bütün içerik karşılaştırılır; tek kalan dosyalar hiç okunmaz.</summary>
        public void Bul(Konum kok, CancellationToken iptal)
        {
            var g = new Gezgin(iptal);
            var boylar = new Dictionary<long, List<Bulunan>>();
            var baglar = new HashSet<uint>();
            foreach (var x in g.Gez(kok))
            {
                if (x.O.Klasor || x.O.Sembolik || x.O.Boyut <= 0 || x.O.Bag && !baglar.Add(x.O.Cnid)) continue;     // sabit bağ ayrı yer kaplamaz
                Taranan++;
                List<Bulunan> l;
                if (!boylar.TryGetValue(x.O.Boyut, out l)) boylar[x.O.Boyut] = l = new List<Bulunan>();
                l.Add(x);
            }
            Okunamayan = g.Okunamayan;
            var aday = boylar.Values.Where(l => l.Count > 1).ToList();
            Okunacak = aday.SelectMany(l => l).Aggregate(0L, (n, x) => Kullanim.Topla(n, x.O.Boyut));
            foreach (var l in aday)
            {
                long boy = l[0].O.Boyut;
                var bas = Ayir(l, Math.Min(boy, Bas), iptal);
                Okunan = Kullanim.Topla(Okunan, bas.Elendi * Math.Max(0, boy - Bas));
                Gruplar.AddRange(boy <= Bas ? bas.Gruplar : bas.Gruplar.SelectMany(x => Ayir(x, boy, iptal).Gruplar));
            }
            Gruplar.Sort((a, b) => Artan(b).CompareTo(Artan(a)));
        }

        struct Ayrilan
        {
            public List<List<Bulunan>> Gruplar;
            public long Elendi;
        }

        Ayrilan Ayir(List<Bulunan> l, long boy, CancellationToken iptal)
        {
            var s = new Dictionary<string, List<Bulunan>>();
            foreach (var x in l)
            {
                string oz;
                try { oz = Convert.ToBase64String(Ozet.Mac(x.Yer.B, x.O, boy, iptal, n => Okunan = Kullanim.Topla(Okunan, n))); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { Okunamayan++; continue; }
                List<Bulunan> g;
                if (!s.TryGetValue(oz, out g)) s[oz] = g = new List<Bulunan>();
                g.Add(x);
            }
            var kalan = s.Values.Where(x => x.Count > 1).ToList();
            return new Ayrilan { Gruplar = kalan, Elendi = l.Count - kalan.Sum(x => x.Count) };
        }
    }

    // --- fotoğraf ve videolar ---

    /// <summary>Bir klasörün altındaki bütün fotoğraf ve videoları bilgisayarda yıl\ay klasörlerine kopyalar.</summary>
    public class FotoToplama
    {
        static readonly HashSet<string> Foto = new HashSet<string>(
            "jpg jpeg heic heif png gif tif tiff bmp webp cr2 cr3 nef arw dng raf orf rw2".Split(' '), StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Video = new HashSet<string>(
            "mov mp4 m4v avi mkv mts m2ts mpg mpeg webm wmv 3gp".Split(' '), StringComparer.OrdinalIgnoreCase);
        const int BasBoyu = 1 << 20;

        readonly Birim birim;
        readonly string hedef;
        readonly CancellationToken iptal;
        readonly Kopyalayici kopya;
        readonly List<Bulunan> bulunan = new List<Bulunan>();

        public int Fotograf { get; private set; }
        public int VideoSayisi { get; private set; }
        public int Okunamayan { get; private set; }
        /// <summary>Çekim tarihi bulunamayıp dosya tarihine göre yerleştirilenler.</summary>
        public int TarihiDosyadan { get; private set; }
        public long Toplam { get; private set; }
        public Sonuc Sonuc { get { return kopya.Sonuc; } }

        public FotoToplama(Birim birim, string hedef, bool dogrula, CancellationToken iptal, Action<string> ilerleme)
        {
            this.birim = birim;
            this.iptal = iptal;
            HedefYeri.Denetle(hedef, -1);
            this.hedef = Kopyalayici.UzunYol(hedef);
            kopya = new Kopyalayici(birim, iptal, ilerleme) { Dogrula = dogrula };
        }

        static string Uzanti(string ad)
        {
            int i = ad.LastIndexOf('.');
            return i > 0 ? ad.Substring(i + 1) : "";
        }

        /// <summary>Mac'in fotoğraf arşivinde yalnızca özgün dosyalara girilir; küçük resimler ve ara dosyalar alınmaz.</summary>
        static bool Girilsin(Konum k, Oge o)
        {
            return !Uzanti(k.Ad ?? "").Equals("photoslibrary", StringComparison.OrdinalIgnoreCase)
                || o.Ad.Equals("originals", StringComparison.OrdinalIgnoreCase) || o.Ad.Equals("Masters", StringComparison.OrdinalIgnoreCase);
        }

        public void Tara(Konum kok)
        {
            var g = new Gezgin(iptal);
            var baglar = new HashSet<uint>();
            foreach (var x in g.Gez(kok, Girilsin))
            {
                if (x.O.Klasor || x.O.Ad.StartsWith("._", StringComparison.Ordinal)) continue;
                string u = Uzanti(x.O.Ad);
                bool foto = Foto.Contains(u);
                if (!foto && !Video.Contains(u) || x.O.Bag && !baglar.Add(x.O.Cnid)) continue;
                if (x.O.Sembolik || x.O.Boyut <= 0)
                {
                    bool icerik;
                    string ek = x.O.Sembolik ? null : Kopyalayici.EkKaybi(birim, x.O, hedef, Kopyalayici.GuvenliAd(x.O.Ad), out icerik);
                    Sonuc.Atlanan.Add(new KeyValuePair<string, string>(x.Yer.Yol + "/" + x.O.Ad, x.O.Sembolik ? "sembolik bağ" : ek ?? "boş dosya"));
                    continue;
                }
                if (foto) Fotograf++; else VideoSayisi++;
                bulunan.Add(x);
                Toplam = Kullanim.Topla(Toplam, x.O.Boyut);
            }
            Okunamayan = g.Okunamayan;
        }

        public void Kopyala()
        {
            foreach (var x in bulunan)
            {
                iptal.ThrowIfCancellationRequested();
                string yol = x.Yer.Yol + "/" + x.O.Ad;
                try { Yerlestir(x.O, yol); }
                catch (OperationCanceledException) { throw; }
                catch (DiskAyrildiHatasi) { throw; }
                catch (Exception e)
                {
                    int kod = e.HResult & 0xFFFF;
                    if (e is IOException && (kod == 112 || kod == 39)) throw new DiskHatasi("Hedef diskte yer kalmadı.");
                    Sonuc.Hatalar.Add(new KeyValuePair<string, string>(yol, e.Message));
                }
            }
        }

        void Yerlestir(Oge o, string yol)
        {
            DateTime? t = null;
            if (Foto.Contains(Uzanti(o.Ad)))
            {
                var bas = new MemoryStream();
                foreach (var p in birim.Icerik(o, 0, Math.Min(o.Boyut, BasBoyu))) bas.Write(p, 0, p.Length);
                t = CekimTarihi(bas.ToArray());
            }
            if (t == null)
            {
                TarihiDosyadan++;
                if (o.Degisme != null) t = o.Degisme.Value.ToLocalTime();
            }
            string klasor = t == null ? Klasor(hedef, Dil.C("Tarihsiz"))
                : Klasor(Klasor(hedef, t.Value.ToString("yyyy", CultureInfo.InvariantCulture)), t.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            string ad = Kopyalayici.GuvenliAd(o.Ad), uz = Path.GetExtension(ad), kok = ad.Substring(0, ad.Length - uz.Length);
            byte[] ozet = null;
            for (int n = 2; ; n++)
            {
                string tam = Path.Combine(klasor, ad);
                var f = new FileInfo(tam);
                if (!f.Exists && !Directory.Exists(tam))
                {
                    kopya.GeciciyeYaz(o, klasor, yol, g => File.Move(g, tam));
                    Sonuc.Dosya++;
                    EkBak(o, klasor, ad, yol);
                    return;
                }
                if (f.Exists && f.Length == o.Boyut)        // aynı fotoğraf daha önce alınmış olabilir
                {
                    ozet = ozet ?? Ozet.Mac(birim, o, o.Boyut, iptal, x => { });
                    if (ozet.SequenceEqual(Ozet.Bilgisayar(tam, iptal)))
                    {
                        Sonuc.Ayni++;
                        EkBak(o, klasor, ad, yol);
                        return;
                    }
                }
                ad = kok + " (" + n + ")" + uz;
            }
        }

        void EkBak(Oge o, string klasor, string ad, string yol)
        {
            bool icerik;
            string kayip = Kopyalayici.EkKaybi(birim, o, klasor, ad, out icerik);
            if (kayip != null) Sonuc.EkKayip.Add(new KeyValuePair<string, string>(yol, kayip));
        }

        static string Klasor(string ust, string ad)
        {
            string tam = Path.Combine(ust, ad);
            Directory.CreateDirectory(tam);
            if ((File.GetAttributes(tam) & FileAttributes.ReparsePoint) != 0)
                throw new DiskHatasi("Hedefteki klasör başka bir yeri gösteren bir bağlantı.");
            return tam;
        }

        /// <summary>EXIF'teki çekim tarihi (makinenin yerel saati). JPEG ve HEIC'te "Exif" işaretinden sonra, TIFF tabanlı ham
        /// fotoğraflarda dosyanın başında durur. Bulunamazsa null.</summary>
        public static DateTime? CekimTarihi(byte[] b)
        {
            int bas = Tiff(b, 0) ? 0 : -1;
            for (int i = 0; bas < 0 && i < b.Length - 14; i++)
                if (b[i] == 'E' && b[i + 1] == 'x' && b[i + 2] == 'i' && b[i + 3] == 'f' && b[i + 4] == 0 && b[i + 5] == 0 && Tiff(b, i + 6)) bas = i + 6;
            if (bas < 0) return null;
            bool buyuk = b[bas] == 'M';
            long exif = Alan(b, bas, Sayi(b, bas + 4, 4, buyuk), 0x8769, buyuk);
            long yer = exif < 0 ? -1 : Alan(b, bas, exif, 0x9003, buyuk);
            if (yer < 0) yer = Alan(b, bas, Sayi(b, bas + 4, 4, buyuk), 0x0132, buyuk);
            if (yer < 0 || yer > b.Length - bas - 19) return null;
            DateTime t;
            return DateTime.TryParseExact(Encoding.ASCII.GetString(b, bas + (int)yer, 19), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out t) && t.Year >= 1900 && t.Year <= 2100 ? t : (DateTime?)null;
        }

        static bool Tiff(byte[] b, int o)
        {
            return o <= b.Length - 8 && (b[o] == 'I' && b[o + 1] == 'I' && b[o + 2] == 42 && b[o + 3] == 0
                || b[o] == 'M' && b[o + 1] == 'M' && b[o + 2] == 0 && b[o + 3] == 42);
        }

        /// <summary>Dizinin dışına çıkarsa -1.</summary>
        static long Sayi(byte[] b, long o, int boy, bool buyuk)
        {
            if (o < 0 || o > b.Length - boy) return -1;
            long x = 0;
            for (int i = 0; i < boy; i++) x = x << 8 | b[o + (buyuk ? i : boy - 1 - i)];
            return x;
        }

        /// <summary>TIFF dizinindeki alanın 4 baytlık değeri (burada hep bir konum); yoksa -1.</summary>
        static long Alan(byte[] b, int bas, long dizin, int etiket, bool buyuk)
        {
            if (dizin < 8) return -1;
            long adet = Sayi(b, bas + dizin, 2, buyuk);
            for (long i = 0; i < adet; i++)
            {
                long o = bas + dizin + 2 + i * 12, e = Sayi(b, o, 2, buyuk);
                if (e < 0) return -1;
                if (e == etiket) return Sayi(b, o + 8, 4, buyuk);
            }
            return -1;
        }
    }

    // --- kopya doğrulama ---

    /// <summary>Mac'teki klasörün bilgisayardaki kopyasıyla aynı olup olmadığını içeriklerine bakarak denetler.</summary>
    public class KopyaDenetimi
    {
        readonly CancellationToken iptal;
        readonly Action<string> ilerleme;

        public long Ayni { get; private set; }
        public long Bayt { get; private set; }
        public readonly List<KeyValuePair<string, string>> Farkli = new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, string>> Eksik = new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, string>> Okunamayan = new List<KeyValuePair<string, string>>();
        /// <summary>İçeriği aynı olup kopyada Mac bilgisi bulunmayanlar.</summary>
        public readonly List<KeyValuePair<string, string>> EkEksik = new List<KeyValuePair<string, string>>();
        /// <summary>Sembolik bağlar ve girilmeyen klasörler.</summary>
        public readonly List<KeyValuePair<string, string>> Karsilastirilmayan = new List<KeyValuePair<string, string>>();
        bool girilmeyen;
        /// <summary>Bütün dosyaların içeriği karşılaştırıldı ve aynı çıktı. Mac bilgileri ve bağlar için ayrı listelere bakılır.</summary>
        public bool Tam { get { return Farkli.Count + Eksik.Count + Okunamayan.Count == 0 && !girilmeyen; } }

        public KopyaDenetimi(CancellationToken iptal, Action<string> ilerleme)
        {
            this.iptal = iptal;
            this.ilerleme = ilerleme ?? (x => { });
        }

        /// <summary>Kopya, seçilen klasörün kendisi veya içindeki aynı adlı klasör olabilir.</summary>
        public static string KopyaYeri(Konum k, string secilen)
        {
            if (k.Ust == null) return secilen;
            string ad = Kopyalayici.GuvenliAd(k.Ad), alt = Path.Combine(secilen, ad);
            return Directory.Exists(alt) && !k.B.Listele(k.Cnid).Any(x => Kopyalayici.GuvenliAd(x.Ad).Equals(ad, StringComparison.OrdinalIgnoreCase))
                ? alt : secilen;
        }

        public void Denetle(Konum k, string kopya)
        {
            HedefYeri.Denetle(kopya, -1);
            Gez(k.B, k.Cnid, "", Kopyalayici.UzunYol(kopya), new HashSet<uint>());
        }

        static void Ekle(List<KeyValuePair<string, string>> l, string yol, string neden) { l.Add(new KeyValuePair<string, string>(yol, neden)); }

        void Gez(Birim b, uint cnid, string yol, string kopya, HashSet<uint> atalar)
        {
            iptal.ThrowIfCancellationRequested();
            if (atalar.Contains(cnid)) { Ekle(Karsilastirilmayan, yol, "kendi içine dönen klasör bağı"); return; }
            if (atalar.Count > Kopyalayici.EnDerin)
            {
                Ekle(Karsilastirilmayan, yol, Kopyalayici.CokDerin);
                girilmeyen = true;
                return;
            }
            atalar.Add(cnid);
            List<Oge> l;
            try { l = b.Listele(cnid); }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi e) { Ekle(Okunamayan, yol == "" ? "/" : yol, e.Message); atalar.Remove(cnid); return; }
            var kullanilan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in l.OrderBy(x => x.HamAd ?? x.Ad, StringComparer.Ordinal))      // eşitleme ile aynı sıra ve adlar
            {
                iptal.ThrowIfCancellationRequested();
                string y = yol + "/" + o.Ad;
                if (o.Sembolik) { Ekle(Karsilastirilmayan, y, "sembolik bağ"); continue; }
                string ad = Esitleyici.TekAd(Kopyalayici.GuvenliAd(o.Ad), kullanilan), tam = Path.Combine(kopya, ad);
                bool icerik;
                if (o.Klasor)
                {
                    if (!Directory.Exists(tam)) { Ekle(Eksik, y, "klasör kopyada yok"); continue; }
                    string k = Kopyalayici.EkKaybi(b, o, kopya, ad, out icerik);
                    if (k != null) Ekle(EkEksik, y, k);
                    Gez(b, o.Cnid, y, tam, atalar);
                    continue;
                }
                ilerleme(y);
                try
                {
                    var f = new FileInfo(tam);
                    if (!f.Exists) { Ekle(Eksik, y, "dosya kopyada yok"); continue; }
                    if (f.Length != o.Boyut) { Ekle(Farkli, y, "boyutu farklı"); continue; }
                    var oz = Ozet.Mac(b, o, o.Boyut, iptal, n => { Bayt += n; ilerleme(y); });
                    if (!oz.SequenceEqual(Ozet.Bilgisayar(tam, iptal))) { Ekle(Farkli, y, "içeriği farklı"); continue; }
                    string ek = Kopyalayici.EkKaybi(b, o, kopya, ad, out icerik);
                    if (icerik) { Ekle(Farkli, y, ek); continue; }
                    Ayni++;
                    if (ek != null) Ekle(EkEksik, y, ek);
                }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi e) { Ekle(Okunamayan, y, e.Message); }
                catch (IOException e) { Ekle(Okunamayan, y, e.Message); }
                catch (UnauthorizedAccessException e) { Ekle(Okunamayan, y, e.Message); }
            }
            atalar.Remove(cnid);
        }
    }

    // --- dosya listesi ---

    public static class DosyaListesi
    {
        /// <summary>Bütün dosya ve klasörleri CSV olarak yazar; yazılan satır sayısını döndürür. Dosya ancak bitince yerine konur.</summary>
        public static long Yaz(Konum kok, string yol, CancellationToken iptal, Action<long, string> ilerleme, out int okunamayan)
        {
            HedefYeri.Denetle(Path.GetDirectoryName(Path.GetFullPath(yol)), -1);
            yol = Kopyalayici.UzunYol(yol);
            string gecici = yol + "." + Guid.NewGuid().ToString("N") + ".part", ayrac = CultureInfo.CurrentCulture.TextInfo.ListSeparator;     // Excel bölge ayarındakini bekler
            var g = new Gezgin(iptal);
            long n = 0;
            try
            {
                using (var w = new StreamWriter(gecici, false, new UTF8Encoding(true)))
                {
                    w.WriteLine(string.Join(ayrac, new[] { "Yol", "Tür", "Boyut (bayt)", "Değiştirilme" }.Select(x => Hucre(Dil.C(x)))));
                    foreach (var x in g.Gez(kok))
                    {
                        // Yol hep "/" ile başlar: "=" ile başlayan bir dosya adı tabloda formül sayılmaz.
                        w.WriteLine(string.Join(ayrac, new[]
                        {
                            Hucre(x.Yer.Yol + "/" + x.O.Ad), Hucre(Dil.C(x.O.Klasor ? "Klasör" : x.O.Sembolik ? "Bağlantı" : DosyaTuru.Bul(x.O.Ad).Ad)),
                            x.O.Klasor ? "" : x.O.Boyut.ToString(CultureInfo.InvariantCulture),
                            x.O.Degisme == null ? "" : x.O.Degisme.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        }));
                        if (++n % 256 == 0) ilerleme(n, g.Son);
                    }
                }
                if (File.Exists(yol)) File.Replace(gecici, yol, null); else File.Move(gecici, yol);
            }
            catch
            {
                try { File.Delete(gecici); } catch (Exception) { }
                throw;
            }
            okunamayan = g.Okunamayan;
            return n;
        }

        static string Hucre(string s)
        {
            return "\"" + Satir.Goster(s).Replace("\"", "\"\"").Replace('\r', ' ').Replace('\n', ' ') + "\"";
        }
    }
}
