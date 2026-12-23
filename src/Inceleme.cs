// Tüm diskte arama, dosya önizleme ve dosyayı geçici kopyayla açma.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace MacWinDiskBridge
{
    /// <summary>Gezilen klasör ve üstündekiler.</summary>
    public class Konum
    {
        public Birim B;
        public uint Cnid;
        public string Ad;
        public bool Kilitli;        // sabit bağ, Time Machine veya arama sonucu: değiştirilemez
        public Konum Ust;
        public List<Bulunan> Sonuclar;

        public string Yol { get { return Ust == null ? "" : Ust.Yol + "/" + Ad; } }

        public Konum Alt(Oge o)
        {
            return new Konum
            {
                B = B, Cnid = o.Cnid, Ad = o.Ad, Ust = this,
                Kilitli = Kilitli || o.Bag || Ust == null && o.Ad == "Backups.backupdb"
            };
        }
    }

    public class Bulunan
    {
        public Oge O;
        public Konum Yer;           // öğenin bulunduğu klasör
    }

    /// <summary>Aramayı tür, boyut ve tarihe göre daraltır. Boş alanlar sınır koymaz.</summary>
    public class AramaSuzgeci
    {
        public string Metin = "";
        /// <summary>DosyaTuru.Ad veya "Klasör".</summary>
        public string Tur { get; set; }
        public long EnAz { get; set; }
        public long EnCok { get; set; }
        /// <summary>Değişme tarihi sınırları, UTC.</summary>
        public DateTime? Sonra { get; set; }
        public DateTime? Once { get; set; }

        public AramaSuzgeci() { EnCok = long.MaxValue; }

        public bool Dar { get { return Tur != null || EnAz > 0 || EnCok < long.MaxValue || Sonra != null || Once != null; } }

        /// <summary>Sonuç sayfasının başlığı.</summary>
        public string Ozet()
        {
            var l = new List<string>();
            if (Metin != "") l.Add(Metin);
            if (Tur != null) l.Add(Dil.C(Tur));
            if (EnAz > 0) l.Add("≥ " + Bicim.Boyut(EnAz));
            if (EnCok < long.MaxValue) l.Add("≤ " + Bicim.Boyut(EnCok));
            if (Sonra != null) l.Add("≥ " + Sonra.Value.ToLocalTime().ToString("d", Dil.Kultur));
            if (Once != null) l.Add("< " + Once.Value.ToLocalTime().ToString("d", Dil.Kultur));
            return string.Join(", ", l);
        }

        public bool Uyar(Oge o)
        {
            if (Metin != "" && o.Ad.IndexOf(Metin, StringComparison.CurrentCultureIgnoreCase) < 0) return false;
            if (Tur != null && (o.Klasor ? "Klasör" : o.Sembolik ? "Bağlantı" : DosyaTuru.Bul(o.Ad).Ad) != Tur) return false;
            if ((EnAz > 0 || EnCok < long.MaxValue) && (o.Klasor || o.Sembolik || o.Boyut < EnAz || o.Boyut > EnCok)) return false;
            if (Sonra != null && !(o.Degisme >= Sonra) || Once != null && !(o.Degisme < Once)) return false;
            return true;
        }
    }

    public static class DiskArama
    {
        public const int Sinir = 2000;

        /// <summary>Süzgece uyan öğeleri bulur. Okunamayan klasörler atlanır ve sayılır.</summary>
        public static List<Bulunan> Ara(Konum kok, AramaSuzgeci suzgec, CancellationToken iptal, Action<int, string> ilerleme,
            out int okunamayan)
        {
            var s = new List<Bulunan>();
            var gezilen = new HashSet<uint> { kok.Cnid };
            var sira = new Queue<Konum>();
            sira.Enqueue(kok);
            okunamayan = 0;
            while (sira.Count > 0 && s.Count < Sinir)
            {
                var k = sira.Dequeue();
                List<Oge> l;
                try { l = k.B.Listele(k.Cnid); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { okunamayan++; continue; }
                ilerleme(s.Count, k.Yol);
                foreach (var o in l)
                {
                    iptal.ThrowIfCancellationRequested();
                    if (s.Count < Sinir && suzgec.Uyar(o))
                        s.Add(new Bulunan { O = o, Yer = k });
                    if (o.Klasor && gezilen.Add(o.Cnid)) sira.Enqueue(k.Alt(o));
                }
            }
            return s;
        }
    }

    class Onizleme
    {
        public ImageSource Resim;
        public string Metin, Not;
        /// <summary>PDF yalnızca istenince çizilir: seçmek, dosyayı yönetici yetkisiyle çözmeye yetmemeli.</summary>
        public bool PdfVar;

        const long ResimSinir = 80 << 20;
        const int MetinSinir = 32 << 10, PlistSinir = 8 << 20;
        const long PikselSinir = 200000000;     // küçük dosyada dev resim: belleği doldurmasın

        /// <summary>Arka planda çalışır; içeriği yalnızca okur.</summary>
        public static Onizleme Uret(Birim b, Oge o, CancellationToken iptal)
        {
            if (o.Klasor || o.Sembolik || o.Boyut == 0) return new Onizleme();
            var t = DosyaTuru.Bul(o.Ad);
            try
            {
                if (t.Ad == "Görsel")
                    return o.Boyut > ResimSinir ? new Onizleme { Not = Dil.C("Dosya önizleme için çok büyük.") }
                        : new Onizleme { Resim = ResimAc(Oku(b, o, o.Boyut, iptal)) };
                if (t.Ad == "PDF belgesi")
                    return o.Boyut > ResimSinir ? new Onizleme { Not = Dil.C("Dosya önizleme için çok büyük.") } : new Onizleme { PdfVar = true };
                if (t.Ad == "Video" || t.Ad == "Ses") return new Onizleme { Metin = MedyaBilgisi.Al((k, n) => Oku(b, o, k, n, iptal), o.Boyut) };
                if (o.Boyut <= PlistSinir && o.Ad.EndsWith(".plist", StringComparison.OrdinalIgnoreCase) && IkiliPlist.Mi(Oku(b, o, 8, iptal)))
                    return new Onizleme { Metin = IkiliPlist.Metin(Oku(b, o, o.Boyut, iptal)) };
                if (t.Ad == "Metin" || t.Ad == "Kod")
                    return new Onizleme { Metin = MetinAc(Oku(b, o, Math.Min(o.Boyut, MetinSinir), iptal), o.Boyut > MetinSinir) };
            }
            catch (OperationCanceledException) { throw; }
            catch (DiskHatasi e) { return new Onizleme { Not = e.Message }; }
            catch (Exception)                           // bozuk veya çözücüsü olmayan resim
            {
                bool heic = o.Ad.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) || o.Ad.EndsWith(".heif", StringComparison.OrdinalIgnoreCase);
                return new Onizleme { Not = Dil.C(heic ? "Bu fotoğraf açılamadı. HEIC için Windows'ta HEIF ve HEVC uzantıları kurulu olmalı."
                    : "Bu dosya önizlenemiyor.") };
            }
            return new Onizleme();
        }

        /// <summary>PDF'in ilk sayfası; kullanıcı isteyince çağrılır.</summary>
        public static Onizleme Pdf(Birim b, Oge o, CancellationToken iptal)
        {
            try { return new Onizleme { Resim = ResimAc(PdfSayfasi.Ciz(Oku(b, o, o.Boyut, iptal), 720, iptal)) }; }
            catch (OperationCanceledException) { throw; }
            catch (DiskHatasi e) { return new Onizleme { Not = e.Message }; }
            catch (Exception) { return new Onizleme { Not = Dil.C("Bu dosya önizlenemiyor.") }; }  // bozuk, parolalı veya Windows'ta bileşen yok
        }

        static byte[] Oku(Birim b, Oge o, long boy, CancellationToken iptal) { return Oku(b, o, 0, boy, iptal); }

        static byte[] Oku(Birim b, Oge o, long bas, long boy, CancellationToken iptal)
        {
            var m = new MemoryStream();
            if (bas >= o.Boyut) return new byte[0];
            foreach (var p in b.Icerik(o, bas, boy))
            {
                iptal.ThrowIfCancellationRequested();
                m.Write(p, 0, p.Length);
            }
            return m.ToArray();
        }

        static ImageSource ResimAc(byte[] d)
        {
            var k = BitmapDecoder.Create(new MemoryStream(d), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            if ((long)k.PixelWidth * k.PixelHeight > PikselSinir) throw new InvalidDataException();
            int yon = 1;
            try
            {
                var m = k.Metadata as BitmapMetadata;
                object y = m == null ? null : m.GetQuery("System.Photo.Orientation");
                if (y is ushort) yon = (ushort)y;
            }
            catch (Exception) { }                       // yön bilgisi olmayan biçimler
            var r = new BitmapImage();
            r.BeginInit();
            r.CacheOption = BitmapCacheOption.OnLoad;
            r.StreamSource = new MemoryStream(d);
            if (k.PixelWidth > 720) r.DecodePixelWidth = 720;
            r.EndInit();
            r.Freeze();
            int aci = yon == 3 ? 180 : yon == 6 ? 90 : yon == 8 ? 270 : 0;
            if (aci == 0) return r;
            var s = new TransformedBitmap(r, new RotateTransform(aci));
            s.Freeze();
            return s;
        }

        static string MetinAc(byte[] d, bool kesik)
        {
            Encoding kod = new UTF8Encoding(false, true);
            int bas = 0, son = d.Length;
            if (d.Length > 1 && d[0] == 0xFF && d[1] == 0xFE) { kod = Encoding.Unicode; bas = 2; }
            else if (d.Length > 1 && d[0] == 0xFE && d[1] == 0xFF) { kod = Encoding.BigEndianUnicode; bas = 2; }
            else
            {
                if (d.Length > 2 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF) bas = 3;
                // Kesik metnin sonunda yarım kalmış UTF-8 harfini at.
                if (kesik) for (int i = 0; i < 3 && son > bas && (d[son - 1] & 0x80) != 0; i++) if ((d[--son] & 0xC0) == 0xC0) break;
            }
            string m;
            try { m = kod.GetString(d, bas, son - bas); }
            catch (DecoderFallbackException) { m = Encoding.Default.GetString(d); }
            if (m.IndexOf('\0') >= 0) throw new InvalidDataException();
            return m + (kesik ? "\n…" : "");
        }
    }

    /// <summary>Dosyayı geçici klasöre kopyalar; Windows'taki programı normal yetkiyle açar.</summary>
    static class GeciciAcma
    {
        // Adlar rastgele ve yalnızca bu oturumun açtıkları silinir: yönetici yetkisiyle
        // başkasının önceden hazırladığı bir klasöre yazılmaz, başkasının klasörü silinmez.
        static readonly List<string> klasorler = new List<string>();

        public static string YeniKlasor()
        {
            string k = Path.Combine(Path.GetTempPath(), "MacWinDiskBridge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(k);
            klasorler.Add(k);
            return k;
        }

        /// <summary>Yalnızca belge ve medya türleri açılır; program ve betikler asla çalıştırılmaz.</summary>
        public static bool Acilabilir(string ad)
        {
            string t = DosyaTuru.Bul(ad).Ad;
            return t != "Dosya" && t != "Kod" && t != "Arşiv" && t != "Yazı tipi";
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string ad, uint erisim, uint paylas, IntPtr g, uint kip, uint oz, IntPtr s);

        /// <summary>"Başka yerden geldi" işareti: Office belgeyi Korumalı Görünüm'de açar.</summary>
        public static void Isaretle(string yol)
        {
            using (var h = CreateFileW(yol + ":Zone.Identifier", 0x40000000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero))
            {
                if (h.IsInvalid) return;                // FAT gibi işaret tutamayan dosya sistemi
                using (var f = new FileStream(h, FileAccess.Write))
                {
                    var b = Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");
                    f.Write(b, 0, b.Length);
                }
            }
        }

        public static void Temizle()
        {
            foreach (var k in klasorler)
                try
                {
                    if (!Directory.Exists(k)) continue;
                    foreach (var f in Directory.GetFiles(k)) File.SetAttributes(f, FileAttributes.Normal);  // salt okunur dosya silinmez
                    Directory.Delete(k, true);
                }
                catch (IOException) { }                 // dosya başka programda hâlâ açık; Windows'un temizliğine kalır
                catch (UnauthorizedAccessException) { }
        }
    }
}
