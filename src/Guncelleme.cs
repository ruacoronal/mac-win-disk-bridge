// Güncelleme: yeni sürümü bulur; kullanıcı isterse kurulum dosyasını indirir, doğrular ve program kapanınca başlatır.
// Yalnızca GitHub'a bağlanır; bilgisayar ya da diskler hakkında bilgi göndermez.
//
// Program yönetici olarak çalıştığı için kurulum dosyası, yalnızca yöneticilerin yazabildiği kurulum klasörüne iner.
// Kullanıcının geçici klasöründe dursaydı, başka bir program onu doğrulamadan sonra değiştirebilirdi.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MacWinDiskBridge
{
    public static class Guncelleme
    {
        const string Depo = "ruacoronal/mac-win-disk-bridge";
        public const string Sayfa = "https://github.com/" + Depo + "/releases";
        const string Liste = "https://api.github.com/repos/" + Depo + "/releases?per_page=10";
        const string KurulumAdi = "MacWinDiskBridge-Setup.exe", OzetAdi = "SHA256SUMS.txt";
        const int EnBuyuk = 64 << 20;

        public class Yanit : IDisposable
        {
            /// <summary>Sunucu başka adrese gönderdiyse orası; o zaman Govde boştur.</summary>
            public Uri Yeni;
            public Stream Govde;
            public long Boyut = -1;
            public IDisposable Baglanti;
            public void Dispose() { if (Govde != null) Govde.Dispose(); if (Baglanti != null) Baglanti.Dispose(); }
        }

        /// <summary>Testler internet yerine bunları kullanır.</summary>
        public static Func<string> Getir = ListeIndir;
        public static Func<Uri, Yanit> Iste = Baglan;
        public static Action<string, string> Baslat = (dosya, arg) => { using (Process.Start(new ProcessStartInfo(dosya, arg) { UseShellExecute = false })) { } };
        /// <summary>Kurulum programının kullandığı klasör.</summary>
        public static string Klasor = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MacWinDiskBridge");
        public static string Calisan = Assembly.GetExecutingAssembly().Location;

        static string Inen { get { return Path.Combine(Klasor, "update"); } }

        /// <summary>Kurulmadan çalıştırılan kopya kendini güncelleyemez; ona sürüm sayfası açılır.</summary>
        public static bool Kurulu
        {
            get { return string.Equals(Path.GetFullPath(Calisan), Path.Combine(Klasor, "MacWinDiskBridge.exe"), StringComparison.OrdinalIgnoreCase); }
        }

        // --- yeni sürüm var mı ---

        static string ListeIndir()
        {
            using (var y = Baglan(new Uri(Liste)))
            {
                if (y.Govde == null) throw new WebException();
                return Encoding.UTF8.GetString(Oku(y.Govde, 1 << 20, CancellationToken.None));
            }
        }

        /// <summary>Listedeki en yüksek sürüm bu programdan yeniyse onu, değilse null döndürür.</summary>
        public static string Yeni(string json, string simdiki)
        {
            Version enYeni = new Version(simdiki);
            string s = null;
            foreach (Match m in Regex.Matches(json ?? "", "\"tag_name\"\\s*:\\s*\"v([0-9]{1,4}\\.[0-9]{1,4}\\.[0-9]{1,4})\""))
            {
                var v = new Version(m.Groups[1].Value);
                if (v > enYeni) { enYeni = v; s = m.Groups[1].Value; }
            }
            return s;
        }

        /// <summary>Denetim açıksa ve bugün yapılmadıysa sorar. Bağlantı yoksa sessizce null döner.</summary>
        public static string Denetle(DateTime bugun)
        {
            string gun = bugun.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!Ayarlar.Acik("updates", true) || Ayarlar.Al("update_day", "") == gun) return null;
            Ayarlar.Yaz("update_day", gun);     // önce: başarısız deneme de o günün denemesidir
            try { return Yeni(Getir(), Uygulama.Surum); }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
        }

        /// <summary>Kullanıcı sorduğunda: bağlantı hatası söylenir.</summary>
        public static string SimdiDenetle()
        {
            try { return Yeni(Getir(), Uygulama.Surum); }
            catch (WebException) { throw Baglanamadi(); }
            catch (IOException) { throw Baglanamadi(); }
        }

        static DiskHatasi Baglanamadi() { return new DiskHatasi("GitHub'a bağlanılamadı. İnternet bağlantısını kontrol edip yeniden deneyin."); }

        // --- indirme ---

        static Yanit Baglan(Uri u)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(u);
            r.UserAgent = "MacWinDiskBridge";
            r.Timeout = r.ReadWriteTimeout = 15000;
            r.AllowAutoRedirect = false;        // her adres önce Izinli'den geçer
            var y = (HttpWebResponse)r.GetResponse();
            int kod = (int)y.StatusCode;
            if (kod == 200) return new Yanit { Govde = y.GetResponseStream(), Boyut = y.ContentLength, Baglanti = y };
            string yer = y.Headers["Location"];
            y.Dispose();
            Uri yeni;
            if (kod < 300 || kod > 399 || !Uri.TryCreate(u, yer ?? "", out yeni)) throw new WebException();
            return new Yanit { Yeni = yeni };
        }

        /// <summary>GitHub dosyaları kendi depolama sunucusuna yönlendirir; başka hiçbir yere gidilmez.</summary>
        public static bool Izinli(Uri u)
        {
            return u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == ""
                && (u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal));
        }

        static Yanit Ac(string surum, string ad)
        {
            var u = new Uri(Sayfa + "/download/v" + surum + "/" + ad);
            for (int i = 0; i < 5; i++)
            {
                if (!Izinli(u)) throw new DiskHatasi("Güncelleme beklenmeyen bir adrese yönlendirildi; indirilmedi.");
                var y = Iste(u);
                if (y.Yeni == null) return y;
                u = y.Yeni;
                y.Dispose();
            }
            throw new WebException();
        }

        static byte[] Oku(Stream s, int enCok, CancellationToken iptal)
        {
            var m = new MemoryStream();
            var b = new byte[8192];
            for (int n; (n = s.Read(b, 0, b.Length)) > 0; )
            {
                iptal.ThrowIfCancellationRequested();
                if (m.Length + n > enCok) throw new DiskHatasi("Güncelleme dosyası beklenenden büyük; indirilmedi.");
                m.Write(b, 0, n);
            }
            return m.ToArray();
        }

        /// <summary>Sürümün kurulum dosyasını indirip doğrular, yolunu döndürür. Doğrulanmayan dosya diskte bırakılmaz.</summary>
        public static string Indir(string surum, CancellationToken iptal, Action<long, long> ilerleme)
        {
            Temizle();
            string yol = Path.Combine(Inen, KurulumAdi);
            bool tamam = false;
            try
            {
                string ozetler;
                using (var y = Ac(surum, OzetAdi)) ozetler = Encoding.ASCII.GetString(Oku(y.Govde, 1 << 16, iptal));
                var beklenen = Regex.Match(ozetler, "^([0-9a-fA-F]{64}) [ *]" + Regex.Escape(KurulumAdi) + "\\r?$", RegexOptions.Multiline);
                if (!beklenen.Success) throw Dogrulanamadi();
                Directory.CreateDirectory(Inen);
                using (var y = Ac(surum, KurulumAdi))
                using (var h = SHA256.Create())
                using (var f = new FileStream(yol, FileMode.CreateNew, FileAccess.Write))
                {
                    var b = new byte[1 << 16];
                    long toplam = 0;
                    for (int n; (n = y.Govde.Read(b, 0, b.Length)) > 0; )
                    {
                        iptal.ThrowIfCancellationRequested();
                        if ((toplam += n) > EnBuyuk) throw new DiskHatasi("Güncelleme dosyası beklenenden büyük; indirilmedi.");
                        h.TransformBlock(b, 0, n, null, 0);
                        f.Write(b, 0, n);
                        ilerleme(toplam, y.Boyut);
                    }
                    h.TransformFinalBlock(b, 0, 0);
                    if (!BitConverter.ToString(h.Hash).Replace("-", "").Equals(beklenen.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                        throw Dogrulanamadi();
                    f.Flush(true);
                }
                // Yanlış sürüme konmuş bir dosya eski sürüme döndürebilir veya hep yeniden güncelletirdi.
                if (FileVersionInfo.GetVersionInfo(yol).ProductVersion != surum) throw Dogrulanamadi();
                tamam = true;
                return yol;
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) throw new DiskHatasi("Bu sürümün güncelleme dosyası henüz yok. Daha sonra yeniden deneyin.");
                throw Baglanamadi();
            }
            catch (IOException e)
            {
                if (e.InnerException is System.Net.Sockets.SocketException) throw Baglanamadi();
                throw;
            }
            finally { if (!tamam) Temizle(); }
        }

        static DiskHatasi Dogrulanamadi() { return new DiskHatasi("İndirilen güncelleme doğrulanamadı; silindi ve kurulmadı."); }

        /// <summary>Önceki güncellemenin dosyasını siler. Kurulum hâlâ kapanıyorsa sonraki açılışa kalır.</summary>
        public static void Temizle()
        {
            try { if (Directory.Exists(Inen)) Directory.Delete(Inen, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Kurulum bu programın kapanmasını bekler, dosyaları değiştirir ve programı yeniden açar.</summary>
        public static void Kur(string dosya) { Baslat(dosya, "/update " + Process.GetCurrentProcess().Id); }
    }
}
