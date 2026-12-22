// Bayt kaynakları (disk imajı, fiziksel disk) ve bölüm tabloları.
// Diskler salt okunur açılır. Yazma ancak YazmayaAc çağrılınca, yalnızca verilen
// bölümün sınırları içinde mümkündür.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MacWinDiskBridge
{
    public class DiskHatasi : Exception
    {
        public DiskHatasi(string mesaj) : base(Dil.C(mesaj)) { }
    }

    /// <summary>Fiziksel disk için yönetici yetkisi gerekiyor.</summary>
    public class YetkiHatasi : DiskHatasi
    {
        public YetkiHatasi() : base("Diski okumak için yönetici yetkisi gerekiyor.") { }
    }

    public class YerYokHatasi : DiskHatasi
    {
        public YerYokHatasi() : base("Mac diskinde yeterli yer yok.") { }
    }

    /// <summary>Disk kopyalama sırasında çıkarıldı; devam etmenin anlamı yok.</summary>
    public class DiskAyrildiHatasi : DiskHatasi
    {
        public DiskAyrildiHatasi() : base("Diskle bağlantı koptu.") { }
    }

    /// <summary>Sınır denetimli büyük/küçük uçlu okuma.</summary>
    public static class Coz
    {
        static void Denetle(byte[] b, int o, int n)
        {
            if (o < 0 || o > b.Length - n)
                throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
        }
        public static ushort U16(byte[] b, int o)
        {
            Denetle(b, o, 2);
            return (ushort)(b[o] << 8 | b[o + 1]);
        }
        public static uint U32(byte[] b, int o)
        {
            Denetle(b, o, 4);
            return (uint)b[o] << 24 | (uint)b[o + 1] << 16 | (uint)b[o + 2] << 8 | b[o + 3];
        }
        public static ulong U64(byte[] b, int o)
        {
            return (ulong)U32(b, o) << 32 | U32(b, o + 4);
        }
        public static uint K32(byte[] b, int o)
        {
            Denetle(b, o, 4);
            return BitConverter.ToUInt32(b, o);
        }
        public static ulong K64(byte[] b, int o)
        {
            Denetle(b, o, 8);
            return BitConverter.ToUInt64(b, o);
        }
        public static bool Imza(byte[] b, int o, string s)
        {
            if (o < 0 || o + s.Length > b.Length) return false;
            for (int i = 0; i < s.Length; i++)
                if (b[o + i] != s[i]) return false;
            return true;
        }
        public static byte[] Kes(byte[] b, int o, int n)
        {
            if (n < 0) throw new DiskHatasi("Kayıt boyu geçersiz (bozuk birim).");
            Denetle(b, o, n);
            var s = new byte[n];
            Buffer.BlockCopy(b, o, s, 0, n);
            return s;
        }
    }

    /// <summary>Hizalı okuyan, son parçaları bellekte tutan kaynak.</summary>
    public abstract class Kaynak : IDisposable
    {
        const int Parca = 1 << 20;          // her sektör boyunun katı
        const int EnCokParca = 48;

        public string Ad { get; protected set; }
        public long Boyut { get; protected set; }
        public int Sektor { get; protected set; }

        readonly object kilit = new object();
        readonly LinkedList<KeyValuePair<long, byte[]>> sira =
            new LinkedList<KeyValuePair<long, byte[]>>();
        readonly Dictionary<long, LinkedListNode<KeyValuePair<long, byte[]>>> dizin =
            new Dictionary<long, LinkedListNode<KeyValuePair<long, byte[]>>>();

        protected Kaynak() { Sektor = 512; }

        /// <summary>konum her zaman Parca'nın katıdır. Okunan bayt sayısını döndürür.</summary>
        protected abstract int HamOku(long konum, byte[] tampon, int uzunluk);
        public abstract void Dispose();

        byte[] ParcaAl(long no)
        {
            LinkedListNode<KeyValuePair<long, byte[]>> d;
            if (dizin.TryGetValue(no, out d))
            {
                sira.Remove(d);
                sira.AddLast(d);
                return d.Value.Value;
            }
            int boy = (int)Math.Min(Parca, Boyut - no * Parca);
            byte[] b = null;
            if (dizin.Count >= EnCokParca)
            {
                var eski = sira.First;
                sira.RemoveFirst();
                dizin.Remove(eski.Value.Key);
                if (eski.Value.Value.Length == boy) b = eski.Value.Value;
            }
            if (b == null) b = new byte[boy];
            if (HamOku(no * Parca, b, boy) != boy)
                throw new DiskHatasi("Diskten veri okunamadı (konum " + no * Parca + ").");
            dizin[no] = sira.AddLast(new KeyValuePair<long, byte[]>(no, b));
            return b;
        }

        // --- yazma ---

        long yazBas, yazSon;
        readonly Dictionary<long, byte[]> katman = new Dictionary<long, byte[]>();  // sektör no -> içerik

        public bool Yazilabilir { get; private set; }
        public int KatmanSayisi { get { lock (kilit) return katman.Count; } }

        protected abstract void HamYazmayaAc(long bas, long boyut);
        protected abstract void HamYazmayiKapat();
        protected abstract void HamYaz(long konum, byte[] b, int uzunluk);
        /// <summary>Yazılanların diske indiğinden emin olur.</summary>
        public abstract void Bosalt();

        public void YazmayaAc(long bas, long boyut)
        {
            if (Yazilabilir) throw new DiskHatasi("Disk zaten yazmaya açık.");
            HamYazmayaAc(bas, boyut);
            yazBas = bas;
            yazSon = bas + boyut;
            Yazilabilir = true;
        }

        public void YazmayiKapat()
        {
            if (!Yazilabilir) return;
            Yazilabilir = false;
            HamYazmayiKapat();
        }

        /// <summary>Doğrudan diske yazar. Sektöre hizalı ve bölüm içinde olmalıdır.</summary>
        public void Yaz(long konum, byte[] b, int uzunluk)
        {
            if (!Yazilabilir || uzunluk < 0 || konum < yazBas || konum > yazSon - uzunluk
                || konum % Sektor != 0 || uzunluk % Sektor != 0)
                throw new DiskHatasi("İzin verilmeyen yere yazma engellendi.");
            lock (kilit)
            {
                HamYaz(konum, b, uzunluk);
                for (long no = konum / Parca; no * Parca < konum + uzunluk; no++)
                {
                    LinkedListNode<KeyValuePair<long, byte[]>> d;
                    if (!dizin.TryGetValue(no, out d)) continue;
                    var p = d.Value.Value;
                    long bas = Math.Max(konum, no * Parca), son = Math.Min(konum + uzunluk, no * Parca + p.Length);
                    Buffer.BlockCopy(b, (int)(bas - konum), p, (int)(bas - no * Parca), (int)(son - bas));
                }
            }
        }

        /// <summary>Değişikliği diske değil bellekteki katmana yazar; Oku bunu görür.</summary>
        public void KatmanYaz(long konum, byte[] b)
        {
            if (!Yazilabilir || konum < yazBas || konum > yazSon - b.Length)
                throw new DiskHatasi("İzin verilmeyen yere yazma engellendi.");
            lock (kilit)
                for (int i = 0; i < b.Length; )
                {
                    long no = (konum + i) / Sektor;
                    int ic = (int)((konum + i) % Sektor), al = Math.Min(b.Length - i, Sektor - ic);
                    byte[] s;
                    if (!katman.TryGetValue(no, out s)) katman[no] = s = TabanOku(no * Sektor, Sektor);
                    Buffer.BlockCopy(b, i, s, ic, al);
                    i += al;
                }
        }

        public void KatmanSil() { lock (kilit) katman.Clear(); }

        /// <summary>Değişen sektörler, ardışık olanlar birleşik. "ayri" sektörü tek başına kalır.</summary>
        public List<Degisim> KatmanAl(long ayri)
        {
            var l = new List<Degisim>();
            lock (kilit)
            {
                var sektorler = katman.Keys.OrderBy(x => x)
                    .Select(x => new Degisim
                        { Konum = x * Sektor, Eski = TabanOku(x * Sektor, Sektor), Yeni = katman[x] })
                    .Where(x => !x.Eski.SequenceEqual(x.Yeni)).ToList();
                for (int i = 0, j; i < sektorler.Count; i = j)
                {
                    long bas = sektorler[i].Konum;
                    for (j = i + 1; j < sektorler.Count && j - i < Parca / Sektor && bas != ayri
                        && sektorler[j].Konum == bas + (long)(j - i) * Sektor && sektorler[j].Konum != ayri; ) j++;
                    var g = sektorler.GetRange(i, j - i);
                    l.Add(new Degisim
                    {
                        Konum = bas, Eski = g.SelectMany(x => x.Eski).ToArray(),
                        Yeni = g.SelectMany(x => x.Yeni).ToArray()
                    });
                }
            }
            return l;
        }

        /// <summary>Önbelleği atlayarak diskten okur.</summary>
        public byte[] DisktenOku(long konum, int uzunluk)
        {
            var b = new byte[uzunluk];
            lock (kilit)
                if (HamOku(konum, b, uzunluk) != uzunluk) throw new DiskHatasi("Diskten veri okunamadı.");
            return b;
        }

        public byte[] Oku(long konum, int uzunluk)
        {
            lock (kilit)
            {
                var s = TabanOku(konum, uzunluk);
                if (katman.Count == 0) return s;
                for (long no = konum / Sektor; no * Sektor < konum + uzunluk; no++)
                {
                    byte[] y;
                    if (!katman.TryGetValue(no, out y)) continue;
                    long bas = Math.Max(konum, no * Sektor), son = Math.Min(konum + uzunluk, (no + 1) * Sektor);
                    Buffer.BlockCopy(y, (int)(bas - no * Sektor), s, (int)(bas - konum), (int)(son - bas));
                }
                return s;
            }
        }

        byte[] TabanOku(long konum, int uzunluk)
        {
            if (konum < 0 || uzunluk < 0 || konum > Boyut - uzunluk)
                throw new DiskHatasi("Disk sınırı dışında okuma istendi (bozuk birim).");
            var s = new byte[uzunluk];
            int yazilan = 0;
            lock (kilit)
            {
                while (yazilan < uzunluk)
                {
                    var p = ParcaAl(konum / Parca);
                    int ic = (int)(konum % Parca);
                    int al = Math.Min(uzunluk - yazilan, p.Length - ic);
                    Buffer.BlockCopy(p, ic, s, yazilan, al);
                    yazilan += al;
                    konum += al;
                }
            }
            return s;
        }
    }

    public class DosyaKaynagi : Kaynak
    {
        FileStream f;
        readonly string yol;

        public string Yol { get { return yol; } }

        public DosyaKaynagi(string yol)
        {
            this.yol = yol;
            f = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Ad = Path.GetFileName(yol);
            Boyut = f.Length;
            try
            {
                if (Boyut < 2048) return;
                var son = Oku(Boyut - 512, 4);
                if (!Coz.Imza(son, 0, "koly")) return;
                var bas = Oku(0, 2048);
                bool ham = Coz.Imza(bas, 1024, "H+") || Coz.Imza(bas, 1024, "HX")
                    || Coz.Imza(bas, 32, "NXSB") || Coz.Imza(bas, 512, "EFI PART") || Coz.Imza(bas, 0, "ER")
                    || bas[510] == 0x55 && bas[511] == 0xAA;
                if (!ham)
                    throw new DiskHatasi("Bu DMG sıkıştırılmış veya şifreli. " +
                        "Program yalnızca ham disk imajlarını açar.");
            }
            catch
            {
                f.Dispose();
                throw;
            }
        }

        protected override int HamOku(long konum, byte[] tampon, int uzunluk)
        {
            f.Position = konum;
            int n = 0, k;
            while (n < uzunluk && (k = f.Read(tampon, n, uzunluk - n)) > 0) n += k;
            return n;
        }

        protected override void HamYazmayaAc(long bas, long boyut)
        {
            FileStream y;
            try { y = new FileStream(yol, FileMode.Open, FileAccess.ReadWrite, FileShare.Read); }
            catch (Exception e) { throw new DiskHatasi("İmaj yazmaya açılamadı: " + e.Message); }
            f.Dispose();
            f = y;
        }

        protected override void HamYazmayiKapat()
        {
            f.Dispose();
            f = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        protected override void HamYaz(long konum, byte[] b, int uzunluk)
        {
            f.Position = konum;
            f.Write(b, 0, uzunluk);
        }

        public override void Bosalt() { f.Flush(true); }

        public override void Dispose() { f.Dispose(); }
    }

    public class DiskBilgisi
    {
        public int No;
        public string Model;
        public long Boyut;
        public int Sektor;
        public string Mac;      // "HFS+", "APFS" veya null
        public bool Usb;

        public override string ToString()
        {
            return "Disk " + No + ": " + Model + " (" + Bicim.Boyut(Boyut) + ")" +
                (Mac == null ? "" : "  " + Dil.C("◄ Mac diski") + (Mac == "APFS" ? " (APFS)" : ""));
        }
    }

    public class DiskKaynagi : Kaynak
    {
        const uint GenericRead = 0x80000000;
        const uint IoctlGeometri = 0x000700A0;
        const uint IoctlDuzen = 0x00070050;
        const uint IoctlOzellik = 0x002D1400;
        static readonly Guid GuidHfs = new Guid("48465300-0000-11AA-AA11-00306543ECAC");
        static readonly Guid GuidApfs = new Guid("7C3457EF-0000-11AA-AA11-00306543ECAC");

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string ad, uint erisim, uint paylasim,
            IntPtr guvenlik, uint acma, uint bayrak, IntPtr sablon);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle t, uint kod, byte[] girdi, int girdiBoy,
            byte[] cikti, int ciktiBoy, out int donen, IntPtr o);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetFilePointerEx(SafeFileHandle t, long konum, IntPtr yeni, uint yontem);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle t, byte[] tampon, int boy, out int donen, IntPtr o);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle t, byte[] tampon, int boy, out int donen, IntPtr o);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool FlushFileBuffers(SafeFileHandle t);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstVolumeW(StringBuilder ad, int boy);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextVolumeW(IntPtr h, StringBuilder ad, int boy);
        [DllImport("kernel32")]
        static extern bool FindVolumeClose(IntPtr h);

        const uint GenericWrite = 0x40000000;
        const uint IoctlYazilabilir = 0x00070024;
        const uint IoctlBirimYeri = 0x00560000;
        const uint FsctlKilitle = 0x00090018;

        readonly SafeFileHandle t;
        readonly int no;
        SafeFileHandle yazan;
        readonly List<SafeFileHandle> kilitli = new List<SafeFileHandle>();

        static SafeFileHandle Ac(int no, uint erisim)
        {
            return CreateFileW(@"\\.\PhysicalDrive" + no, erisim, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        }

        static byte[] Ioctl(SafeFileHandle t, uint kod, byte[] girdi, int boy)
        {
            var c = new byte[boy];
            int n;
            if (!DeviceIoControl(t, kod, girdi, girdi == null ? 0 : girdi.Length, c, boy, out n,
                    IntPtr.Zero)) return null;
            Array.Resize(ref c, n);
            return c;
        }

        static DiskBilgisi Bilgi(SafeFileHandle t, int no)
        {
            var g = Ioctl(t, IoctlGeometri, null, 256);
            if (g == null || g.Length < 32) return null;
            var d = new DiskBilgisi
            {
                No = no, Sektor = (int)Coz.K32(g, 20), Boyut = (long)Coz.K64(g, 24), Model = ""
            };
            if (d.Boyut <= 0 || d.Sektor < 512) return null;
            var o = Ioctl(t, IoctlOzellik, new byte[12], 1024);
            d.Usb = o != null && o.Length >= 32 && Coz.K32(o, 28) == 7;
            if (o != null && o.Length >= 20)
                foreach (int yer in new[] { 12, 16 })
                {
                    int bas = (int)Coz.K32(o, yer);
                    if (bas <= 0 || bas >= o.Length) continue;
                    int son = Array.IndexOf(o, (byte)0, bas);
                    if (son < 0) son = o.Length;
                    d.Model = (d.Model + " " + Encoding.ASCII.GetString(o, bas, son - bas).Trim()).Trim();
                }
            if (d.Model == "") d.Model = "Bilinmeyen disk";
            var l = Ioctl(t, IoctlDuzen, null, 48 + 144 * 128);
            for (int i = 48; l != null && l.Length >= 48 && i + 144 <= l.Length
                    && (i - 48) / 144 < Coz.K32(l, 4); i += 144)
            {
                uint bicim = Coz.K32(l, i);
                if (bicim == 0 && l[i + 32] == 0xAF) d.Mac = "HFS+";
                if (bicim != 1) continue;
                var guid = new Guid(Coz.Kes(l, i + 32, 16));
                if (guid == GuidHfs) d.Mac = "HFS+";
                else if (guid == GuidApfs && d.Mac == null) d.Mac = "APFS";
            }
            return d;
        }

        /// <summary>Aygıt yolunun fiziksel disk numarası; bilinmiyorsa -1.</summary>
        internal static int AygitNo(string yol)
        {
            using (var v = CreateFileW(yol, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                var b = v.IsInvalid ? null : Ioctl(v, 0x002D1080, null, 12);    // GET_DEVICE_NUMBER
                return b == null || b.Length < 12 ? -1 : (int)Coz.K32(b, 4);
            }
        }

        /// <summary>Takılı diskler. Yönetici yetkisi gerektirmez.</summary>
        public static List<DiskBilgisi> Listele()
        {
            var s = new List<DiskBilgisi>();
            for (int no = 0; no < 32; no++)
                using (var t = Ac(no, 0))
                {
                    if (t.IsInvalid) continue;
                    var d = Bilgi(t, no);
                    if (d != null) s.Add(d);
                }
            return s;
        }

        public DiskKaynagi(int no)
        {
            this.no = no;
            t = Ac(no, GenericRead);
            if (t.IsInvalid)
            {
                int kod = Marshal.GetLastWin32Error();
                if (kod == 5) throw new YetkiHatasi();
                throw new DiskHatasi("Disk " + no + " açılamadı: " + new Win32Exception(kod).Message);
            }
            var d = Bilgi(t, no);
            if (d == null)
            {
                t.Dispose();
                throw new DiskHatasi("Disk " + no + " için boyut bilgisi alınamadı.");
            }
            Ad = "Disk " + no + ": " + d.Model;
            Boyut = d.Boyut;
            Sektor = d.Sektor;
        }

        protected override int HamOku(long konum, byte[] tampon, int uzunluk)
        {
            // Aygıt okumaları sektöre hizalı olmalı; yalnızca diskin sonu hizasız kalabilir.
            int hizali = (uzunluk + Sektor - 1) / Sektor * Sektor;
            var b = hizali == uzunluk ? tampon : new byte[hizali];
            int n = 0;
            if (!SetFilePointerEx(t, konum, IntPtr.Zero, 0) ||
                !ReadFile(t, b, hizali, out n, IntPtr.Zero))
            {
                int kod = Marshal.GetLastWin32Error();
                throw Hata(kod, "okuma", konum);
            }
            n = Math.Min(n, uzunluk);
            if (b != tampon) Buffer.BlockCopy(b, 0, tampon, 0, n);
            return n;
        }

        static DiskHatasi Hata(int kod, string ne, long konum)
        {
            if (new[] { 2, 21, 55, 433, 1167 }.Contains(kod)) return new DiskAyrildiHatasi();
            return new DiskHatasi("Disk " + ne + " hatası (konum " + konum + "): " +
                new Win32Exception(kod).Message);
        }

        /// <summary>Windows'un aynı bölüme erişmesini engellemek için birimi kilitler.</summary>
        void BirimiKilitle(long bas, long boyut)
        {
            var ad = new StringBuilder(260);
            var h = FindFirstVolumeW(ad, ad.Capacity);
            if (h == new IntPtr(-1)) return;
            try
            {
                do
                {
                    string yol = ad.ToString().TrimEnd('\\');
                    using (var v = CreateFileW(yol, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        var e = v.IsInvalid ? null : Ioctl(v, IoctlBirimYeri, null, 1024);
                        bool bizim = false;
                        for (int i = 0; e != null && e.Length >= 8 && i < Coz.K32(e, 0)
                                && 32 + i * 24 <= e.Length; i++)
                        {
                            long b = (long)Coz.K64(e, 16 + i * 24), n = (long)Coz.K64(e, 24 + i * 24);
                            bizim |= Coz.K32(e, 8 + i * 24) == no && b < bas + boyut && bas < b + n;
                        }
                        if (!bizim) continue;
                    }
                    var k = CreateFileW(yol, GenericRead | GenericWrite, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (k.IsInvalid || Ioctl(k, FsctlKilitle, null, 1) == null)
                    {
                        k.Dispose();
                        throw new DiskHatasi("Disk başka bir program tarafından kullanılıyor. " +
                            "Diskle ilgili açık pencereleri kapatıp yeniden deneyin.");
                    }
                    kilitli.Add(k);
                } while (FindNextVolumeW(h, ad, ad.Capacity));
            }
            finally { FindVolumeClose(h); }
        }

        protected override void HamYazmayaAc(long bas, long boyut)
        {
            try
            {
                BirimiKilitle(bas, boyut);
                yazan = Ac(no, GenericRead | GenericWrite);
                if (yazan.IsInvalid)
                    throw new DiskHatasi("Disk yazmaya açılamadı: " +
                        new Win32Exception(Marshal.GetLastWin32Error()).Message);
                if (Ioctl(yazan, IoctlYazilabilir, null, 1) == null)
                    throw new DiskHatasi("Disk yazmaya karşı korumalı.");
            }
            catch
            {
                HamYazmayiKapat();
                throw;
            }
        }

        protected override void HamYazmayiKapat()
        {
            if (yazan != null) yazan.Dispose();
            yazan = null;
            foreach (var k in kilitli) k.Dispose();
            kilitli.Clear();
        }

        protected override void HamYaz(long konum, byte[] b, int uzunluk)
        {
            int n;
            if (!SetFilePointerEx(yazan, konum, IntPtr.Zero, 0) ||
                !WriteFile(yazan, b, uzunluk, out n, IntPtr.Zero))
                throw Hata(Marshal.GetLastWin32Error(), "yazma", konum);
            if (n != uzunluk) throw new DiskHatasi("Diske eksik yazıldı (konum " + konum + ").");
        }

        public override void Bosalt()
        {
            if (!FlushFileBuffers(yazan)) throw Hata(Marshal.GetLastWin32Error(), "yazma", 0);
        }

        public override void Dispose()
        {
            HamYazmayiKapat();
            t.Dispose();
        }
    }

    public class Bolum
    {
        public int No;
        public long Bas, Boyut;
        public string Tur;
        public bool Okunabilir { get { return Tur == "HFS+" || Tur == "HFSX" || Tur == "APFS"; } }

        static readonly Guid GuidCoreStorage = new Guid("53746F72-6167-11AA-AA11-00306543ECAC");

        static string TurTani(Kaynak k, long bas, long boyut)
        {
            if (boyut < 2048 || bas < 0 || bas > k.Boyut - 2048) return "bilinmeyen";
            var b = k.Oku(bas, 2048);
            if (Coz.Imza(b, 1024, "H+")) return "HFS+";
            if (Coz.Imza(b, 1024, "HX")) return "HFSX";
            if (Coz.Imza(b, 1024, "BD")) return Coz.Imza(b, 1024 + 124, "H+") ? "HFS+" : "HFS";
            if (Coz.Imza(b, 32, "NXSB")) return "APFS";
            if (Coz.Imza(b, 88, "CS")) return "CoreStorage";
            if (Coz.Imza(b, 3, "NTFS")) return "NTFS";
            if (Coz.Imza(b, 3, "EXFAT")) return "exFAT";
            return "bilinmeyen";
        }

        static void Ekle(List<Bolum> s, Kaynak k, decimal bas, decimal boyut, string tur)
        {
            if (bas >= k.Boyut || boyut <= 0) return;
            long b = (long)bas, n = (long)Math.Min(boyut, k.Boyut - bas);
            s.Add(new Bolum { No = s.Count + 1, Bas = b, Boyut = n, Tur = tur ?? TurTani(k, b, n) });
        }

        static List<Bolum> Gpt(Kaynak k, int lba)
        {
            if (k.Boyut < lba * 2L) return null;
            var b = k.Oku(lba, 512);
            if (!Coz.Imza(b, 0, "EFI PART")) return null;
            ulong tablo = Coz.K64(b, 72);
            uint adet = Coz.K32(b, 80), boy = Coz.K32(b, 84);
            if (boy < 128 || boy > 4096 || adet > 1024 || tablo > (ulong)(k.Boyut / lba)) return null;
            var s = new List<Bolum>();
            for (uint i = 0; i < adet; i++)
            {
                long konum = (long)tablo * lba + i * (long)boy;
                if (konum > k.Boyut - 128) break;
                var e = k.Oku(konum, 128);
                var tur = new Guid(Coz.Kes(e, 0, 16));
                ulong ilk = Coz.K64(e, 32), son = Coz.K64(e, 40);
                if (tur == Guid.Empty || son < ilk) continue;
                Ekle(s, k, (decimal)ilk * lba, ((decimal)son - ilk + 1) * lba,
                    tur == GuidCoreStorage ? "CoreStorage" : null);
            }
            return s;
        }

        static List<Bolum> Apm(Kaynak k)
        {
            var s = new List<Bolum>();
            var b = k.Oku(0, 512);
            if (!Coz.Imza(b, 0, "ER")) return s;
            int bildirilen = Coz.U16(b, 2);
            foreach (int blok in new[] { 512, bildirilen == 0 ? 512 : bildirilen, 2048 }.Distinct())
            {
                if (k.Boyut < blok + 512L || !Coz.Imza(k.Oku(blok, 2), 0, "PM")) continue;
                uint adet = Math.Min(Coz.U32(k.Oku(blok, 512), 4), 256);
                for (long i = 1; i <= adet && i * blok <= k.Boyut - 512; i++)
                {
                    var e = k.Oku(i * blok, 512);
                    if (!Coz.Imza(e, 0, "PM")) break;
                    if (Coz.Imza(e, 48, "Apple_partition_map") || Coz.Imza(e, 48, "Apple_Free")
                        || Coz.Imza(e, 48, "Apple_Void")) continue;
                    Ekle(s, k, (decimal)Coz.U32(e, 8) * blok, (decimal)Coz.U32(e, 12) * blok, null);
                }
                return s;
            }
            return s;
        }

        static List<Bolum> Mbr(Kaynak k)
        {
            var s = new List<Bolum>();
            var b = k.Oku(0, 512);
            if (b[510] != 0x55 || b[511] != 0xAA) return s;
            for (int i = 446; i < 510; i += 16)
            {
                int tur = b[i + 4];
                uint ilk = Coz.K32(b, i + 8), sayi = Coz.K32(b, i + 12);
                if (tur == 0 || tur == 0xEE || tur == 5 || tur == 15 || ilk == 0) continue;
                Ekle(s, k, (decimal)ilk * k.Sektor, (decimal)sayi * k.Sektor, null);
            }
            return s;
        }

        public static List<Bolum> Bul(Kaynak k)
        {
            if (k.Boyut < 2048) return new List<Bolum>();
            string tur = TurTani(k, 0, k.Boyut);
            if (tur.StartsWith("HFS", StringComparison.Ordinal) || tur == "APFS")
                return new List<Bolum> { new Bolum { No = 1, Bas = 0, Boyut = k.Boyut, Tur = tur } };
            foreach (int lba in new[] { k.Sektor, 512, 4096 }.Distinct())
            {
                var g = Gpt(k, lba);
                if (g != null) return g;
            }
            var a = Apm(k);
            return a.Count > 0 ? a : Mbr(k);
        }
    }

    public static class Bicim
    {
        public static string Boyut(long n)
        {
            if (n < 1024) return n + " B";
            double d = n;
            string[] birim = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (d >= 1024 && i < 4) { d /= 1024; i++; }
            return d.ToString("0.0", Dil.Kultur) + " " + birim[i];
        }
    }
}
