// Windows'un kendi açabildiği birimler (NTFS, FAT, exFAT, ReFS, disk). Bölüme ham erişilmez: okuma da yazma da
// Windows'un dosya sistemi üzerinden yapılır, bu yüzden Mac yazıcısının kuralları ve riskleri burada geçerli değildir.
//
// Program yönetici olarak çalışır; Windows burada sistem dosyaları için onay istemez. O sınırı Engel koyar.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    /// <summary>Windows'un gördüğü bir birim.</summary>
    public class WinBolum
    {
        /// <summary>@"\\?\Volume{...}\"</summary>
        public string Yol;
        /// <summary>Sürücü harfi; yoksa '\0'.</summary>
        public char Harf;
        public string Ad = "", Tur = "";
        public uint Seri;
        public int Disk;
        public bool Kilitli, Cikarilabilir, SaltOkunur;
    }

    public class WinOge : Oge { public string Yol; }

    public static class WinDisk
    {
        /// <summary>Fiziksel diski olmayan birimlerin (DVD, bağlı ISO, sanal birim) kenar çubuğundaki numarası bundan başlar.</summary>
        public const int Sanal = 1000;
        static readonly string[] Turler = { "NTFS", "FAT", "FAT32", "exFAT", "ReFS", "UDF", "CDFS" };

        /// <summary>Testler gerçek diskler yerine bunu kullanır.</summary>
        public static Func<List<WinBolum>> ListeKancasi;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstVolumeW(StringBuilder ad, int boy);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextVolumeW(IntPtr h, StringBuilder ad, int boy);
        [DllImport("kernel32")] static extern bool FindVolumeClose(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumePathNamesForVolumeNameW(string birim, [Out] char[] yollar, int boy, out int donen);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint GetDriveTypeW(string kok);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformationW(string kok, StringBuilder ad, int adBoy, out uint seri, out uint enUzun, out uint bayrak, StringBuilder tur, int turBoy);
        [DllImport("kernel32")] static extern bool SetThreadErrorMode(uint yeni, out uint eski);

        internal static bool Bilgi(WinBolum b)
        {
            var ad = new StringBuilder(261);
            var tur = new StringBuilder(261);
            uint seri, enUzun, bayrak, eski;
            SetThreadErrorMode(1, out eski);                // boş kart okuyucuda Windows "disk takın" demesin
            try
            {
                if (GetVolumeInformationW(b.Yol, ad, 261, out seri, out enUzun, out bayrak, tur, 261))
                {
                    b.Ad = ad.ToString();
                    b.Tur = tur.ToString();
                    b.Seri = seri;
                    b.SaltOkunur = (bayrak & 0x80000) != 0;
                    return Turler.Contains(b.Tur, StringComparer.OrdinalIgnoreCase);
                }
                b.Kilitli = Marshal.GetLastWin32Error() == unchecked((int)0x80310000);       // BitLocker
                return b.Kilitli;
            }
            finally { SetThreadErrorMode(eski, out eski); }
        }

        public static List<WinBolum> Listele()
        {
            if (ListeKancasi != null) return ListeKancasi();
            var l = new List<WinBolum>();
            var s = new StringBuilder(260);
            var h = FindFirstVolumeW(s, s.Capacity);
            if (h == new IntPtr(-1)) return l;
            try
            {
                do
                {
                    var b = new WinBolum { Yol = s.ToString() };
                    uint tip = GetDriveTypeW(b.Yol);
                    if (tip != 2 && tip != 3 && tip != 5) continue;         // çıkarılabilir, sabit, CD/DVD
                    b.Cikarilabilir = tip == 2;
                    var yollar = new char[2048];
                    int n;
                    if (GetVolumePathNamesForVolumeNameW(b.Yol, yollar, yollar.Length, out n))
                        foreach (string y in new string(yollar, 0, Math.Max(0, Math.Min(n, yollar.Length))).Split('\0'))
                            if (y.Length == 3 && y[1] == ':') b.Harf = char.ToUpperInvariant(y[0]);
                    if (!Bilgi(b)) continue;
                    if (tip == 5) b.SaltOkunur = true;
                    b.Disk = tip == 5 ? -1 : DiskKaynagi.AygitNo(b.Yol.TrimEnd('\\'));      // CD'lerin numarası ayrı sayılır
                    if (b.Disk < 0 && b.Harf == '\0') continue;
                    if (b.Disk < 0) b.Disk = Sanal + b.Harf - 'A';
                    l.Add(b);
                }
                while (FindNextVolumeW(h, s, s.Capacity));
            }
            finally { FindVolumeClose(h); }
            return l.OrderBy(x => x.Disk).ThenBy(x => x.Harf == '\0' ? '~' : x.Harf).ToList();
        }
    }

    /// <summary>Bir diskteki Windows birimleri. Diske ham erişmez ve hiçbir tutamacı açık bırakmaz.</summary>
    public class WinKaynagi : Kaynak
    {
        public readonly List<WinBirim> Birimler;

        public WinKaynagi(string ad, IEnumerable<WinBolum> bolumler)
        {
            Ad = ad;
            var l = bolumler.ToList();
            Birimler = l.Where(x => !x.Kilitli).Select(x => new WinBirim(x)).ToList();
            Boyut = Birimler.Sum(x => x.Boyut);
            if (Birimler.Count == 0)
                throw new DiskHatasi(l.Count > 0 ? "Bu disk BitLocker ile kilitli. Kilidini Gezgin'de açıp yeniden deneyin." : "Bu diskte Windows'un açabildiği bir birim yok.");
        }

        public override bool HalaAyni() { return Birimler.All(x => x.HalaAyni()); }

        static NotSupportedException Yok() { return new NotSupportedException(); }
        protected override int HamOku(long konum, byte[] tampon, int uzunluk) { throw Yok(); }
        protected override void HamYazmayaAc(long bas, long boyut) { throw Yok(); }
        protected override void HamYazmayiKapat() { }
        protected override void HamYaz(long konum, byte[] b, int uzunluk) { throw Yok(); }
        protected override void HamBosalt() { throw Yok(); }
        public override void Dispose() { }
    }

    public class WinBirim : Birim
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Bulunan
        {
            public uint Oznitelik;
            public System.Runtime.InteropServices.ComTypes.FILETIME Olusma, Erisim, Degisme;
            public uint BoyutUst, BoyutAlt, Etiket, Bos;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Ad;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Kisa;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileW(string yol, out Bulunan b);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFileW(IntPtr h, out Bulunan b);
        [DllImport("kernel32")] static extern bool FindClose(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceExW(string kok, out long kullanilabilir, out long toplam, out long bos);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string eski, string yeni, uint bayrak);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string yol, IntPtr guvenlik);

        readonly WinBolum bolum;
        /// <summary>Uzun yolları da açan kök: @"\\?\D:\" veya birimin kendi yolu. Sonunda \ vardır.</summary>
        readonly string kok;
        readonly Dictionary<uint, string> klasorler = new Dictionary<uint, string>();
        readonly Dictionary<string, uint> numaralar = new Dictionary<string, uint>(StringComparer.Ordinal);

        /// <summary>Değiştirilmesine izin verilmeyen klasörler; testler kendininkini koyar.</summary>
        public static Func<string[]> KorunanKancasi;

        public WinBirim(WinBolum b)
        {
            bolum = b;
            kok = b.Harf == '\0' ? b.Yol : @"\\?\" + b.Harf + @":\";
            if (WinDisk.ListeKancasi != null) kok = b.Yol;              // testte bir klasör
            Ad = (b.Ad != "" ? b.Ad : Dil.C(b.Harf == '\0' ? "Gizli bölüm" : "Yerel disk")) + (b.Harf == '\0' ? "" : " (" + b.Harf + ":)");
            long x, toplam, bos;
            if (GetDiskFreeSpaceExW(kok, out x, out toplam, out bos)) Boyut = toplam;
            klasorler[Kok] = kok;
            numaralar[kok] = Kok;
        }

        public override string Tur { get { return bolum.Tur; } }
        public char Harf { get { return bolum.Harf; } }
        /// <summary>Silinenler Geri Dönüşüm Kutusu'na gidebilir mi? Çıkarılabilir sürücülerde kutu yoktur.</summary>
        public bool KutuVar { get { return !bolum.Cikarilabilir; } }
        /// <summary>Harfi olmayan bölümler önyükleme ve kurtarma içindir; yalnızca okunur.</summary>
        public bool Yazilir { get { return bolum.Harf != '\0' && !bolum.SaltOkunur; } }

        public override long Bos
        {
            get
            {
                long x, toplam, bos;
                return GetDiskFreeSpaceExW(kok, out x, out toplam, out bos) ? x : -1;
            }
        }

        public bool HalaAyni()
        {
            if (WinDisk.ListeKancasi != null) return Directory.Exists(kok);
            var b = new WinBolum { Yol = kok };
            return WinDisk.Bilgi(b) && b.Seri == bolum.Seri && b.Tur == bolum.Tur;
        }

        static DiskHatasi Hata(int kod)
        {
            return new[] { 21, 55, 433, 1006, 1167 }.Contains(kod) ? new DiskAyrildiHatasi() : new DiskHatasi(new Win32Exception(kod).Message);
        }

        string KlasorYolu(uint cnid)
        {
            string y;
            lock (klasorler) if (!klasorler.TryGetValue(cnid, out y)) throw new DiskHatasi("Klasör bulunamadı.");
            return y;
        }

        uint Numara(string yol)
        {
            lock (klasorler)
            {
                uint n;
                if (numaralar.TryGetValue(yol, out n)) return n;
                n = (uint)klasorler.Count + Kok;
                klasorler[n] = yol;
                numaralar[yol] = n;
                return n;
            }
        }

        /// <summary>Dosyalar listede yalnızca seçimi korumak için numaralanır; klasörlerle çakışmaz.</summary>
        static uint DosyaNo(string yol)
        {
            uint h = 2166136261;
            foreach (char c in yol) h = (h ^ c) * 16777619;
            return h | 0x80000000;
        }

        WinOge Oku(string klasor, uint ust, Bulunan b)
        {
            // Bağ gibi davranan yeniden ayrıştırma noktaları (sembolik bağ, bağlantı noktası). OneDrive dosyaları bağ değildir.
            bool bag = (b.Oznitelik & 0x400) != 0 && (b.Etiket & 0x20000000) != 0, dizin = (b.Oznitelik & 0x10) != 0;
            string yol = klasor + b.Ad;
            long zaman = (long)b.Degisme.dwHighDateTime << 32 | (uint)b.Degisme.dwLowDateTime;
            return new WinOge
            {
                Ad = b.Ad, HamAd = b.Ad, Yol = yol, Ust = ust, Klasor = dizin && !bag, Kip = bag ? (ushort)0xA000 : (ushort)0,
                Cnid = dizin && !bag ? Numara(yol + "\\") : DosyaNo(yol),
                Boyut = dizin || bag ? 0 : (long)((ulong)b.BoyutUst << 32 | b.BoyutAlt),
                Degisme = zaman <= 0 || zaman > DateTime.MaxValue.ToFileTimeUtc() ? (DateTime?)null : DateTime.FromFileTimeUtc(zaman),
                Bayrak = (byte)((b.Oznitelik & 4) != 0 ? 1 : 0)         // sistem dosyası
            };
        }

        public override List<Oge> Listele(uint cnid)
        {
            string klasor = KlasorYolu(cnid);
            var l = new List<Oge>();
            Bulunan b;
            var h = FindFirstFileW(klasor + "*", out b);
            if (h == new IntPtr(-1))
            {
                int kod = Marshal.GetLastWin32Error();
                if (kod == 2 && cnid == Kok) return l;                  // boş birimin kökünde "." da yoktur
                throw Hata(kod);
            }
            try
            {
                do if (b.Ad != "." && b.Ad != "..") l.Add(Oku(klasor, cnid, b)); while (FindNextFileW(h, out b));
                int kod = Marshal.GetLastWin32Error();
                if (kod != 18) throw Hata(kod);
            }
            finally { FindClose(h); }
            Sirala(l);
            return l;
        }

        public override Oge Ara(uint ust, string ad)
        {
            if (ad.IndexOfAny(new[] { '*', '?', '\\', '/' }) >= 0) return null;
            string klasor = KlasorYolu(ust);
            Bulunan b;
            var h = FindFirstFileW(klasor + ad, out b);
            if (h == new IntPtr(-1)) return null;
            FindClose(h);
            return Oku(klasor, ust, b);
        }

        internal static bool BagMi(string klasor, string ad)
        {
            Bulunan b;
            var h = FindFirstFileW(klasor + ad, out b);
            if (h == new IntPtr(-1)) return true;
            FindClose(h);
            return (b.Oznitelik & 0x400) != 0 && (b.Etiket & 0x20000000) != 0;
        }

        public override IEnumerable<byte[]> Icerik(Oge o, long bas, long uzunluk)
        {
            if (o.Klasor || o.Sembolik) throw new DiskHatasi("Klasörün içeriği dosya olarak okunamaz.");
            long kalan = Math.Min(uzunluk, o.Boyut - bas);
            if (kalan <= 0) yield break;
            FileStream f;
            try { f = new FileStream(((WinOge)o).Yol, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); }
            catch (IOException e) { throw new DiskHatasi(e.Message); }
            catch (UnauthorizedAccessException e) { throw new DiskHatasi(e.Message); }
            using (f)
            {
                f.Position = bas;
                while (kalan > 0)
                {
                    var b = new byte[(int)Math.Min(1 << 20, kalan)];
                    int n;
                    try { n = f.Read(b, 0, b.Length); }
                    catch (IOException e) { throw new DiskHatasi(e.Message); }
                    if (n <= 0) throw new DiskHatasi("Dosya eksik okundu.");
                    if (n < b.Length) Array.Resize(ref b, n);
                    kalan -= n;
                    yield return b;
                }
            }
        }

        internal override List<EkVeri> EkVeriler(Oge o) { return new List<EkVeri>(); }

        public override void Denetle(CancellationToken iptal, Action<string> ilerleme)
        {
            throw new DiskHatasi("Windows disklerini Gezgin'deki Özellikler > Araçlar > Denetle ile denetleyin.");
        }

        // --- değiştirme ---

        static string Yalin(string yol) { return yol.StartsWith(@"\\?\", StringComparison.Ordinal) && yol.Length > 5 && yol[5] == ':' ? yol.Substring(4) : yol; }

        static string[] Korunan()
        {
            if (KorunanKancasi != null) return KorunanKancasi();
            return new[]
            {
                Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonApplicationData
            }.Select(Environment.GetFolderPath).Concat(new[] { Environment.GetEnvironmentVariable("ProgramW6432") }).Where(x => !string.IsNullOrEmpty(x)).ToArray();
        }

        static bool Icinde(string yol, string klasor)
        {
            return (yol.TrimEnd('\\') + "\\").StartsWith(klasor.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static DiskHatasi Korumali() { return new DiskHatasi("Windows'un ve programların klasörleri buradan değiştirilemez."); }

        /// <summary>Klasöre yeni bir şey eklenebilir mi?</summary>
        void EkleneBilir(string klasor)
        {
            if (!Yazilir) throw new DiskHatasi("Bu birim salt okunur.");
            string y = Yalin(klasor);
            if (Korunan().Any(k => Icinde(y, k))) throw Korumali();
        }

        /// <summary>Öğe silinemez veya adı değiştirilemezse nedeni.</summary>
        public override string Engel(Oge o)
        {
            if (!Yazilir) return "Bu birim salt okunur.";
            string y = Yalin(((WinOge)o).Yol), kullanicilar = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            // Korunan bir klasörü içeren klasör de taşınamaz; kullanıcı profillerinin kendisi de.
            if ((o.Bayrak & 1) != 0 || Korunan().Any(k => Icinde(y, k) || Icinde(k, y))
                || !string.IsNullOrEmpty(kullanicilar) && (Icinde(kullanicilar, y) || string.Equals(Path.GetDirectoryName(y), kullanicilar, StringComparison.OrdinalIgnoreCase)))
                return "Windows'un ve programların klasörleri buradan değiştirilemez.";
            return null;
        }

        static string AdDenetle(string ad)
        {
            if (ad.Length > 255 || Kopyalayici.GuvenliAd(ad) != ad) throw new DiskHatasi("Bu ad Windows'ta kullanılamaz.");
            return ad;
        }

        public void KlasorAc(uint ust, string ad)
        {
            string k = KlasorYolu(ust);
            EkleneBilir(k);
            if (!CreateDirectoryW(k + AdDenetle(ad), IntPtr.Zero)) throw Hata(Marshal.GetLastWin32Error());
        }

        public void YenidenAdlandir(Oge o, string yeni)
        {
            string e = Engel(o), yol = ((WinOge)o).Yol;
            if (e != null) throw new DiskHatasi(e);
            if (!MoveFileExW(yol, Path.Combine(yol.Substring(0, yol.LastIndexOf('\\') + 1), AdDenetle(yeni)), 0)) throw Hata(Marshal.GetLastWin32Error());
        }

        public void Sil(List<Oge> l)
        {
            foreach (var o in l)
            {
                string e = Engel(o);
                if (e != null) throw new DiskHatasi(o.Ad + ": " + Dil.C(e));
            }
            GeriDonusum.Sil(l.Select(o => Yalin(((WinOge)o).Yol)).ToList(), KutuVar);
        }

        /// <summary>Dosya ekleme hedefi; eklenemezse hata verir.</summary>
        public string EklemeYeri(uint klasor)
        {
            string k = KlasorYolu(klasor);
            EkleneBilir(k);
            return k;
        }

        /// <summary>Klasörün Gezgin'de açılabilen yolu; birimin harfi yoksa null.</summary>
        public string GezginYolu(uint klasor) { return bolum.Harf == '\0' ? null : Yalin(KlasorYolu(klasor)); }
        public string GezginYolu(Oge o) { return bolum.Harf == '\0' ? null : Yalin(((WinOge)o).Yol); }
    }

    public static class GeriDonusum
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Istek
        {
            public IntPtr Pencere;
            public uint Is;
            public string Kaynak, Hedef;
            public ushort Bayrak;
            [MarshalAs(UnmanagedType.Bool)] public bool Durduruldu;
            public IntPtr Adlar;
            public string Baslik;
        }

        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref Istek i);

        /// <summary>Testler kullanıcının Geri Dönüşüm Kutusu'na dokunmasın diye değiştirir.</summary>
        public static Action<List<string>, bool> Kanca = null;

        public static void Sil(List<string> yollar, bool kutu)
        {
            if (Kanca != null) { Kanca(yollar, kutu); return; }
            int kod = 0;
            bool durdu = false;
            var t = new Thread(() =>
            {
                // İstek onaylandı: sorma, hata penceresi açma. Kutuya sığmayan dosya kalıcı silinecekse Windows yine de sorar.
                var i = new Istek { Is = 3, Kaynak = string.Join("\0", yollar) + "\0\0", Bayrak = (ushort)(0x0010 | 0x0400 | (kutu ? 0x0040 | 0x4000 : 0)) };
                kod = SHFileOperationW(ref i);
                durdu = i.Durduruldu;
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (kod != 0) throw new DiskHatasi(Dil.C("Silinemeyen öğeler var. Dosya açık olabilir veya yolu çok uzun olabilir (Windows kodu {0}).", kod));
            if (durdu) throw new OperationCanceledException();
        }
    }

    /// <summary>Dosyaları Windows'un kendi kopyalama işleviyle kopyalar: tarihler, öznitelikler ve "internetten indirildi" işareti korunur.
    /// Var olan dosyanın üzerine yazmaz, bağları izlemez.</summary>
    public class WinKopyalayici
    {
        delegate uint Bildirim(long toplam, long alinan, long akisToplam, long akisAlinan, uint akis, uint neden, IntPtr k, IntPtr h, IntPtr veri);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CopyFileExW(string kaynak, string hedef, Bildirim b, IntPtr veri, ref int dur, uint bayrak);

        readonly CancellationToken iptal;
        readonly Action<string> ilerleme;
        public bool Dogrula;
        public readonly Sonuc Sonuc = new Sonuc();

        public WinKopyalayici(CancellationToken iptal, Action<string> ilerleme)
        {
            this.iptal = iptal;
            this.ilerleme = ilerleme ?? (x => { });
        }

        static bool Bag(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        public long BoyutHesapla(IEnumerable<string> yollar)
        {
            long t = 0;
            foreach (string y in yollar)
            {
                iptal.ThrowIfCancellationRequested();
                try
                {
                    var d = new DirectoryInfo(Kopyalayici.UzunYol(y));
                    if (!d.Exists) t = Kullanim.Topla(t, new FileInfo(d.FullName).Length);
                    else if (!Bag(d)) t = Kullanim.Topla(t, BoyutHesapla(Directory.GetFileSystemEntries(d.FullName)));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return t;
        }

        public void Kopyala(IEnumerable<string> yollar, string hedef) { Kopyala(yollar, Kopyalayici.UzunYol(hedef).TrimEnd('\\') + "\\", "", 0); }

        void Kopyala(IEnumerable<string> yollar, string hedef, string ust, int derinlik)
        {
            foreach (string y0 in yollar)
            {
                iptal.ThrowIfCancellationRequested();
                string y = Kopyalayici.UzunYol(y0).TrimEnd('\\'), ad = Path.GetFileName(y), goster = ust + "/" + ad;
                ilerleme(goster);
                try
                {
                    if (Directory.Exists(y)) Klasor(new DirectoryInfo(y), hedef, ad, goster, derinlik);
                    else Dosya(new FileInfo(y), hedef, ad, goster);
                }
                catch (OperationCanceledException) { throw; }
                catch (DiskAyrildiHatasi) { throw; }
                catch (Exception e) { Sonuc.Hatalar.Add(new KeyValuePair<string, string>(goster, e.Message)); }
            }
        }

        static bool Var(string yol) { return File.Exists(yol) || Directory.Exists(yol); }

        static string BosAd(string hedef, string ad, bool klasor)
        {
            string uz = klasor ? "" : Path.GetExtension(ad), kok = ad.Substring(0, ad.Length - uz.Length), aday = ad;
            for (int n = 2; Var(hedef + aday); n++) aday = kok + " (" + n + ")" + uz;
            return aday;
        }

        void Klasor(DirectoryInfo d, string hedef, string ad, string goster, int derinlik)
        {
            if (ad == "") throw new DiskHatasi("Bir diskin tamamı eklenemez; içindeki klasörleri seçin.");
            if (Bag(d)) { Sonuc.Atlanan.Add(new KeyValuePair<string, string>(goster, "klasör bağlantısı")); return; }
            if (derinlik > Kopyalayici.EnDerin) throw new DiskHatasi(Kopyalayici.CokDerin);
            if ((hedef + "\\").StartsWith(d.FullName.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new DiskHatasi("Klasör kendi içine kopyalanamaz.");
            // Aynı adlı klasörle birleşir; aynı yere kopyalanıyorsa veya o adda bir dosya varsa yeni ad alır.
            bool ayniYer = string.Equals(d.FullName, (hedef + ad).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            var h = new DirectoryInfo(hedef + ad);
            if (ayniYer || File.Exists(h.FullName) || h.Exists && Bag(h)) h = new DirectoryInfo(hedef + BosAd(hedef, ad, true));
            bool yeni = !h.Exists;
            var girdiler = Directory.GetFileSystemEntries(d.FullName);
            if (yeni) { h.Create(); Sonuc.Klasor++; }
            Kopyala(girdiler, h.FullName.TrimEnd('\\') + "\\", goster, derinlik + 1);
            if (yeni) try { h.LastWriteTimeUtc = d.LastWriteTimeUtc; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        void Dosya(FileInfo f, string hedef, string ad, string goster)
        {
            if (Bag(f) && !Okunur(f.FullName)) { Sonuc.Atlanan.Add(new KeyValuePair<string, string>(goster, "sembolik bağ")); return; }
            string gecici = hedef + "~dk-" + Guid.NewGuid().ToString("N") + ".yarim";
            int dur = 0;
            long once = Sonuc.Bayt;
            Bildirim b = (toplam, alinan, a, c, akis, neden, k, h, veri) => { Sonuc.Bayt = once + alinan; return iptal.IsCancellationRequested ? 1u : 0u; };
            bool tamam = CopyFileExW(f.FullName, gecici, b, IntPtr.Zero, ref dur, 1);
            int kod = tamam ? 0 : Marshal.GetLastWin32Error();
            GC.KeepAlive(b);
            try
            {
                if (!tamam)
                {
                    Sonuc.Bayt = once;
                    iptal.ThrowIfCancellationRequested();
                    if (new[] { 21, 55, 433, 1006, 1167 }.Contains(kod)) throw new DiskAyrildiHatasi();
                    throw new DiskHatasi(new Win32Exception(kod).Message);
                }
                if (Dogrula)
                {
                    if (!Ozet.Bilgisayar(f.FullName, iptal).SequenceEqual(Ozet.Bilgisayar(gecici, iptal))) throw new DiskHatasi("Kopya kaynakla aynı değil.");
                    Sonuc.Dogrulanan++;
                }
                string son = hedef + BosAd(hedef, ad, false);
                File.Move(gecici, son);
                Sonuc.Dosya++;
            }
            catch
            {
                Sonuc.Bayt = once;
                try { if (File.Exists(gecici)) { File.SetAttributes(gecici, FileAttributes.Normal); File.Delete(gecici); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>OneDrive dosyası da yeniden ayrıştırma noktasıdır ama bağ değildir; bağ ise hedefi izlenmez.</summary>
        static bool Okunur(string yol)
        {
            string ust = Path.GetDirectoryName(yol).TrimEnd('\\') + "\\";
            return !WinBirim.BagMi(ust, Path.GetFileName(yol));
        }
    }
}
