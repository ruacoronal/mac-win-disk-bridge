// Mac birimini sürücü harfi olarak bağlama ve diski güvenle çıkarma.
//
// Birim, yalnızca bu bilgisayardan erişilebilen küçük bir WebDAV sunucusuyla sunulur;
// harfi Windows'un kendi WebClient hizmeti bağlar. Ek sürücü kurulmaz. Adresteki rastgele
// anahtar, bilgisayardaki başka programların diske tesadüfen erişmesini engeller.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MacWinDiskBridge
{
    public class DavSunucu : IDisposable
    {
        class DurumHatasi : Exception
        {
            public readonly int Kod;
            public DurumHatasi(int kod) : base("HTTP " + kod) { Kod = kod; }
        }

        class Hedef
        {
            public Oge O;
            public bool Kilitli;    // sabit bağ veya Time Machine altında
        }

        readonly Birim b;
        readonly Func<HfsYazici> yazici;
        readonly HttpListener dinleyici;
        readonly string anahtar, ad;
        readonly int port;
        readonly Timer saat;
        readonly object saatKilidi = new object();
        DateTime ilkYazma = DateTime.MaxValue;
        readonly HashSet<string> kilitler = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> bosDosyalar = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // henüz diske inmemiş; kilitler ile korunur
        int etkin;
        volatile bool kapali;

        /// <summary>Sürücüde yazmak için açık tutulan dosya var mı? Windows bunları LOCK ile bildirir.</summary>
        public bool AcikYazma { get { lock (kilitler) return kilitler.Count > 0; } }

        void KilitKaldir(string[] p) { lock (kilitler) kilitler.Remove(Adres(p)); }

        /// <summary>Gezgin'den yapılan her değişiklikte artar.</summary>
        public volatile int Degisim;

        /// <summary>Yazma tümüyle durduğunda (arka plan iş parçacığında) bildirilir.</summary>
        public event Action<string> Hata;

        public string Unc { get { return @"\\localhost@" + port + @"\" + anahtar + @"\" + ad; } }

        /// <summary>Testler, Windows'un kapı ayırdığı bilgisayarı bununla kurar.</summary>
        public static Action<HttpListener, int> DinleKancasi;

        public DavSunucu(Birim b, Func<HfsYazici> yazici)
        {
            this.b = b;
            this.yazici = yazici;
            // Ad komut satırına da gireceği için yalnızca harf, rakam, boşluk, - ve _ kalır.
            ad = new string(b.Ad.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_')
                .Take(40).ToArray()).Trim();
            if (ad == "") ad = "Mac";
            var r = new byte[2 * 101];
            using (var g = RandomNumberGenerator.Create()) g.GetBytes(r);
            anahtar = BitConverter.ToString(r, 0, 16).Replace("-", "").ToLowerInvariant();
            for (int i = 0; ; i++)
            {
                // Her denemede bambaşka bir kapı: Windows (Hyper-V, WSL) ardışık yüzlerce kapıyı kendine ayırabilir.
                port = 49152 + (r[100 + i * 2] << 8 | r[101 + i * 2]) % 16000;
                dinleyici = new HttpListener { IgnoreWriteExceptions = true };
                dinleyici.Prefixes.Add("http://localhost:" + port + "/");
                try
                {
                    if (DinleKancasi != null) DinleKancasi(dinleyici, port); else dinleyici.Start();
                    break;
                }
                catch (HttpListenerException)
                {
                    if (i == 50) throw new DiskHatasi("Sürücü bağlantısı başlatılamadı.");
                }
            }
            saat = new Timer(x => ZamanlaBitir());
            new Thread(Dinle) { IsBackground = true, Name = "dav" }.Start();
        }

        void Dinle()
        {
            while (!kapali)
            {
                HttpListenerContext c;
                try { c = dinleyici.GetContext(); }
                catch (Exception) { return; }
                Interlocked.Increment(ref etkin);
                ThreadPool.QueueUserWorkItem(x =>
                {
                    try { Karsila(c); }
                    finally { Interlocked.Decrement(ref etkin); }
                });
            }
        }

        public void Dispose()
        {
            if (kapali) return;
            var t = Stopwatch.StartNew();
            while (etkin > 0 && t.ElapsedMilliseconds < 30000) Thread.Sleep(20);    // süren yazmalar bitsin
            kapali = true;
            saat.Dispose();
            dinleyici.Close();
            ZamanlaBitir();
        }

        // --- yazmaları kesinleştirme ---

        /// <summary>"Tamam" demeden önce değişikliği diske işler. Gezgin bir dosyayı taşırken bu yanıtı alınca asıl
        /// dosyayı siler. Aynı anda gelen istekler tek grupta yazılır: Bitir birim kilidini alır ve bekleyenlerin
        /// hepsini işler, sıradaki istek boş grup bulup hemen döner. Yazma bu arada durduysa hata verir.</summary>
        void Kesinlestir(HfsYazici y)
        {
            Degisim++;
            List<string> l;
            lock (kilitler) l = bosDosyalar.ToList();
            y.Bitir();
            lock (kilitler) bosDosyalar.ExceptWith(l);
        }

        /// <summary>Windows her yeni dosyayı önce boş gönderir, içeriği ardından gelir. Boşunu da hemen kesinleştirmek
        /// küçük dosyaların süresini iki katına çıkarır; bu yüzden içeriğiyle birlikte, içerik gelmezse dosya
        /// kapanınca (UNLOCK) veya bir iki saniye içinde zamanlayıcıyla işlenir.</summary>
        void BosDosyaOldu(string[] p)
        {
            lock (kilitler) bosDosyalar.Add(Adres(p));
            YazmaOldu();
        }

        void KilidiAc(HttpListenerResponse s, string[] p)
        {
            KilitKaldir(p);
            bool bekliyor;
            lock (kilitler) bekliyor = bosDosyalar.Contains(Adres(p));
            if (bekliyor) Kesinlestir(Yazan());
            s.StatusCode = 204;
        }

        /// <summary>Kaybı veri kaybı olmayan küçük değişiklikler (tarih, silme, henüz boş dosya) toplu işlenir.</summary>
        void YazmaOldu()
        {
            Degisim++;
            lock (saatKilidi)
            {
                if (ilkYazma == DateTime.MaxValue) ilkYazma = DateTime.UtcNow;
                bool uzadi = (DateTime.UtcNow - ilkYazma).TotalSeconds > 4;
                if (!kapali) saat.Change(uzadi ? 0 : 1200, Timeout.Infinite);
            }
        }

        void ZamanlaBitir()
        {
            lock (saatKilidi) ilkYazma = DateTime.MaxValue;
            var y = yazici();
            if (y == null || y.Kapali) return;
            try { y.Bitir(); }
            catch (YazmaKapaliHatasi) { }           // bu arada kapatıldı; kapatan bekleyenleri işledi
            catch (DiskHatasi e) { HataBildir(e.Message); }
        }

        void HataBildir(string m)
        {
            var h = Hata;
            if (h != null) h(m);
        }

        /// <summary>İçeriği olan bir dosya eklenemedi. Gezgin bunu her zaman göstermez ve taşımada asıl dosyayı silmiş
        /// olabilir; bu yüzden içerik bu bilgisayarda saklanır ve yeri iletide yazar.</summary>
        public event Action<string> Yuklenemedi;

        void YuklenemediBildir(string dosya, GelenGovde g, string neden)
        {
            if (g == null) return;
            string yol = g.Sakla(dosya);
            var h = Yuklenemedi;
            if (h != null) h(yol != null ? Dil.C("{0}: {1} Dosyanın kopyası burada saklandı: {2}", dosya, neden, yol)
                : Dil.C("{0}: {1} Dosyanın kopyası saklanamadı.", dosya, neden));
        }

        // --- istek karşılama ---

        void Karsila(HttpListenerContext c)
        {
            var q = c.Request;
            var s = c.Response;
            string dosya = null;
            GelenGovde g = null;
            try
            {
                if (!q.IsLocal) throw new DurumHatasi(403);
                s.Headers["DAV"] = "1,2";
                s.Headers["MS-Author-Via"] = "DAV";
                if (q.HttpMethod == "OPTIONS")
                {
                    s.Headers["Allow"] = "OPTIONS, GET, HEAD, PUT, DELETE, MKCOL, MOVE, PROPFIND, PROPPATCH, LOCK, UNLOCK";
                    s.ContentLength64 = 0;
                    return;
                }
                var p = Parcala(q.RawUrl);
                if (p.Length < 2)
                {
                    // Windows üst klasörleri de yoklar; içerik göstermeden "klasör" denir.
                    if (q.HttpMethod != "PROPFIND" || p.Length == 1 && p[0] != anahtar) throw new DurumHatasi(404);
                    Xml(s, 207, "<D:multistatus xmlns:D=\"DAV:\">" + Kayit(Adres(p), new Oge { Klasor = true, Ad = "" }, false)
                        + "</D:multistatus>");
                    return;
                }
                if (p[0] != anahtar || !string.Equals(p[1], ad, StringComparison.OrdinalIgnoreCase))
                    throw new DurumHatasi(404);
                p = p.Skip(2).ToArray();
                if (q.HttpMethod == "PUT" && p.Length > 0 && q.ContentLength64 != 0)
                {
                    dosya = p[p.Length - 1];
                    g = new GelenGovde(q.InputStream, q.ContentLength64);
                }
                switch (q.HttpMethod)
                {
                    case "PROPFIND": Listele(q, s, p); break;
                    case "GET": case "HEAD": Gonder(q, s, p); break;
                    case "PUT": Al(q, s, p, g); break;
                    case "MKCOL": KlasorAc(s, p); break;
                    case "DELETE": Sil(s, p); break;
                    case "MOVE": Tasi(q, s, p); break;
                    case "PROPPATCH": OzellikYaz(q, s, p); break;
                    case "LOCK": Kilitle(q, s, p); break;
                    case "UNLOCK": KilidiAc(s, p); break;
                    default: throw new DurumHatasi(405);
                }
            }
            // Yanıt, dosya saklandıktan sonra gider: Windows ret yanıtını alınca kendi kopyasını atar.
            catch (DurumHatasi e) { Kodla(s, e.Kod); YuklenemediBildir(dosya, g, Dil.C("Bu ad veya klasör kullanılamıyor.")); }
            catch (YazmaKapaliHatasi e) { Kodla(s, 403); YuklenemediBildir(dosya, g, e.Message); }
            catch (YazmaDurduHatasi e)
            {
                Kodla(s, 500);
                YuklenemediBildir(dosya, g, e.Message);
                HataBildir(e.Message);
            }
            catch (YerYokHatasi e) { Kodla(s, 507); YuklenemediBildir(dosya, g, e.Message); }
            catch (DiskHatasi e) { Kodla(s, 403); YuklenemediBildir(dosya, g, e.Message); }
            catch (Exception e) { Kodla(s, 500); YuklenemediBildir(dosya, g, e.Message); }
            finally
            {
                if (g != null) g.Dispose();
                try { s.Close(); } catch (Exception) { }
            }
        }

        static void Kodla(HttpListenerResponse s, int kod)
        {
            try
            {
                s.StatusCode = kod;
                s.ContentLength64 = 0;
            }
            catch (InvalidOperationException) { s.Abort(); }    // başlıklar gitmiş: yarım yanıtı kes
        }

        static string[] Parcala(string url)
        {
            int i = url.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0)
            {
                i = url.IndexOf('/', i + 3);
                url = i < 0 ? "/" : url.Substring(i);
            }
            i = url.IndexOf('?');
            if (i >= 0) url = url.Substring(0, i);
            return url.Split('/').Where(x => x != "").Select(Uri.UnescapeDataString).ToArray();
        }

        static string Adres(IEnumerable<string> p)
        {
            return "/" + string.Join("/", p.Select(Uri.EscapeDataString));
        }

        string TamAdres(IEnumerable<string> p) { return Adres(new[] { anahtar, ad }.Concat(p)); }

        // --- yol çözme ---

        /// <summary>Klasör içeriği, Windows'ta geçerli ve birbirinden farklı adlarla.</summary>
        IEnumerable<KeyValuePair<string, Oge>> Icerik(uint cnid)
        {
            var kullanilan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var l = b.Listele(cnid).Where(o => !o.Sembolik).ToList();
            // Adı değişmeden kalanlar öncelikli: hızlı aramayla aynı sonucu versin.
            foreach (bool duz in new[] { true, false })
                foreach (var o in l)
                {
                    string g = Kopyalayici.GuvenliAd(o.Ad), aday = g;
                    if (g == o.Ad != duz) continue;
                    for (int n = 2; !kullanilan.Add(aday); n++)
                        aday = Path.GetFileNameWithoutExtension(g) + " (" + n + ")" + Path.GetExtension(g);
                    yield return new KeyValuePair<string, Oge>(aday, o);
                }
        }

        Hedef Bul(string[] p, int adet)
        {
            var h = new Hedef { O = new Oge { Klasor = true, Cnid = HfsPlus.Kok, Ad = "" } };
            for (int i = 0; i < adet; i++)
            {
                if (!h.O.Klasor) return null;
                Oge o = null;
                if (Kopyalayici.GuvenliAd(p[i]) == p[i]) o = b.Ara(h.O.Cnid, p[i]);
                if (o == null || o.Sembolik || Kopyalayici.GuvenliAd(o.Ad) != o.Ad)
                    o = Icerik(h.O.Cnid).FirstOrDefault(
                        x => string.Equals(x.Key, p[i], StringComparison.OrdinalIgnoreCase)).Value;
                if (o == null) return null;
                h = new Hedef { O = o, Kilitli = h.Kilitli || o.Bag || i == 0 && o.HamAd == "Backups.backupdb" };
            }
            return h;
        }

        Hedef Olan(string[] p)
        {
            var h = Bul(p, p.Length);
            if (h == null) throw new DurumHatasi(404);
            return h;
        }

        /// <summary>Yeni öğenin konacağı klasör; yazılamıyorsa hata.</summary>
        uint UstKlasor(string[] p)
        {
            if (p.Length == 0) throw new DurumHatasi(403);
            var h = Bul(p, p.Length - 1);
            if (h == null || !h.O.Klasor) throw new DurumHatasi(409);
            if (h.Kilitli) throw new DurumHatasi(403);
            return h.O.Cnid;
        }

        HfsYazici Yazan()
        {
            var y = yazici();
            if (y == null || y.Kapali) throw new YazmaKapaliHatasi();
            return y;
        }

        // --- okuma ---

        static string Kacir(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        string Kayit(string adres, Oge o, bool kok)
        {
            // Windows bir klasörün yanıtını varsayılan olarak 1 MB ile sınırlar; kısa tutulur.
            var t = o.Degisme ?? new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            int nitelik = (o.Klasor ? 0x10 : 0x20) | (o.Ad.StartsWith(".", StringComparison.Ordinal) ? 2 : 0)
                | (!kok && b.Engel(o) != null ? 1 : 0);      // korunan öğeyi Windows baştan reddetsin
            var s = new StringBuilder("<D:response><D:href>").Append(Kacir(adres)).Append(o.Klasor ? "/" : "")
                .Append("</D:href><D:propstat><D:prop><D:resourcetype>").Append(o.Klasor ? "<D:collection/>" : "")
                .Append("</D:resourcetype><D:getlastmodified>").Append(t.ToString("r", CultureInfo.InvariantCulture))
                .Append("</D:getlastmodified><D:creationdate>")
                .Append(t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append("</D:creationdate>");
            if (!o.Klasor) s.Append("<D:getcontentlength>").Append(o.Boyut).Append("</D:getcontentlength>");
            s.Append("<Z:Win32FileAttributes xmlns:Z=\"urn:schemas-microsoft-com:\">").Append(nitelik.ToString("X8"))
                .Append("</Z:Win32FileAttributes>");
            if (kok)
            {
                var y = yazici();
                long bos = Math.Max(0, y == null || y.Kapali ? b.Bos : y.KullanilabilirBayt);
                s.Append("<D:quota-available-bytes>").Append(bos).Append("</D:quota-available-bytes><D:quota-used-bytes>")
                    .Append(b.Boyut - bos).Append("</D:quota-used-bytes>");
            }
            return s.Append("</D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response>").ToString();
        }

        static void Xml(HttpListenerResponse s, int kod, string x)
        {
            var d = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + x);
            s.StatusCode = kod;
            s.ContentType = "text/xml; charset=\"utf-8\"";
            s.ContentLength64 = d.Length;
            s.OutputStream.Write(d, 0, d.Length);
        }

        void Listele(HttpListenerRequest q, HttpListenerResponse s, string[] p)
        {
            var h = Olan(p);
            var x = new StringBuilder("<D:multistatus xmlns:D=\"DAV:\">").Append(Kayit(TamAdres(p), h.O, p.Length == 0));
            if (h.O.Klasor && q.Headers["Depth"] != "0")
                foreach (var o in Icerik(h.O.Cnid))
                    x.Append(Kayit(TamAdres(p.Concat(new[] { o.Key })), o.Value, false));
            Xml(s, 207, x.Append("</D:multistatus>").ToString());
        }

        void Gonder(HttpListenerRequest q, HttpListenerResponse s, string[] p)
        {
            var o = Olan(p).O;
            if (o.Klasor) throw new DurumHatasi(405);
            long bas = 0, son = o.Boyut - 1;
            string a = q.Headers["Range"];
            if (a != null && a.StartsWith("bytes=", StringComparison.Ordinal) && a.IndexOf(',') < 0)
            {
                var y = a.Substring(6).Split('-');
                long x, z;
                bool xv = long.TryParse(y[0], out x), zv = long.TryParse(y.Length > 1 ? y[1] : "", out z);
                if (xv) { bas = x; if (zv) son = Math.Min(son, z); }
                else if (zv) bas = Math.Max(0, o.Boyut - z);
                if (bas > son)
                {
                    s.Headers["Content-Range"] = "bytes */" + o.Boyut;
                    throw new DurumHatasi(416);
                }
                s.StatusCode = 206;
                s.Headers["Content-Range"] = "bytes " + bas + "-" + son + "/" + o.Boyut;
            }
            s.ContentType = "application/octet-stream";
            s.Headers["Accept-Ranges"] = "bytes";
            if (o.Degisme != null)
                s.Headers["Last-Modified"] = o.Degisme.Value.ToString("r", CultureInfo.InvariantCulture);
            if (q.HttpMethod == "HEAD") { s.ContentLength64 = o.Boyut; return; }
            using (var e = b.Icerik(o, bas, son - bas + 1).GetEnumerator())
            {
                bool var_ = e.MoveNext();       // ilk okuma hatası, başlıklar gitmeden anlaşılsın
                s.ContentLength64 = son - bas + 1;
                for (; var_; var_ = e.MoveNext()) s.OutputStream.Write(e.Current, 0, e.Current.Length);
            }
        }

        // --- yazma ---

        void Al(HttpListenerRequest q, HttpListenerResponse s, string[] p, GelenGovde g)
        {
            var y = Yazan();
            uint ust = UstKlasor(p);
            var eski = Bul(p, p.Length);
            if (eski != null && eski.O.Klasor) throw new DurumHatasi(405);
            if (g == null) Koy(y, ust, p, eski, Stream.Null, 0);
            else if (q.ContentLength64 > 0) Koy(y, ust, p, eski, g, q.ContentLength64);
            else        // boyu bildirilmeyen gövde önce bilgisayara alınır
            {
                var f = g.Hepsi();
                Koy(y, ust, p, eski, f, f.Length);
            }
            if (g == null && eski == null) BosDosyaOldu(p); else Kesinlestir(y);
            s.StatusCode = eski == null ? 201 : 204;
        }

        static void Koy(HfsYazici y, uint ust, string[] p, Hedef eski, Stream s, long boyut)
        {
            var t = DateTime.UtcNow;
            y.DosyaYaz(ust, eski == null ? p[p.Length - 1] : eski.O.Ad, s, boyut, t, t, eski != null,
                CancellationToken.None, n => { });
        }

        void KlasorAc(HttpListenerResponse s, string[] p)
        {
            var y = Yazan();
            uint ust = UstKlasor(p);
            if (Bul(p, p.Length) != null) throw new DurumHatasi(405);
            y.KlasorAc(ust, p[p.Length - 1]);
            Kesinlestir(y);
            s.StatusCode = 201;
        }

        void Sil(HttpListenerResponse s, string[] p)
        {
            var y = Yazan();
            UstKlasor(p);
            var o = Olan(p).O;
            y.SilmeyiDenetle(o, CancellationToken.None);
            y.Sil(o, CancellationToken.None, () => { });
            KilitKaldir(p);
            YazmaOldu();
            s.StatusCode = 204;
        }

        void Tasi(HttpListenerRequest q, HttpListenerResponse s, string[] p)
        {
            var y = Yazan();
            var hp = Parcala(q.Headers["Destination"] ?? "");
            if (hp.Length < 3 || hp[0] != anahtar || !string.Equals(hp[1], ad, StringComparison.OrdinalIgnoreCase))
                throw new DurumHatasi(502);
            hp = hp.Skip(2).ToArray();
            UstKlasor(p);
            var o = Olan(p).O;
            uint ust = UstKlasor(hp);
            var var_ = Bul(hp, hp.Length);
            bool ayni = var_ != null && var_.O.Cnid == o.Cnid;
            if (var_ != null && !ayni)
            {
                if (q.Headers["Overwrite"] == "F" || var_.O.Klasor || o.Klasor) throw new DurumHatasi(412);
            }
            y.Tasi(o, ust, hp[hp.Length - 1], ayni || var_ == null ? null : var_.O);
            KilitKaldir(p);
            Kesinlestir(y);
            s.StatusCode = var_ == null || ayni ? 201 : 204;
        }

        static XmlDocument XmlOku(HttpListenerRequest q)
        {
            var d = new XmlDocument { XmlResolver = null };
            var a = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = 1 << 20 };
            using (var r = XmlReader.Create(q.InputStream, a)) d.Load(r);
            return d;
        }

        /// <summary>Windows dosyayı yazdıktan sonra tarihlerini bu yolla bildirir.</summary>
        void OzellikYaz(HttpListenerRequest q, HttpListenerResponse s, string[] p)
        {
            var y = Yazan();
            UstKlasor(p);
            var o = Olan(p).O;
            DateTime? olusma = null, degisme = null;
            var x = new StringBuilder();
            foreach (XmlElement e in XmlOku(q).GetElementsByTagName("prop", "DAV:").OfType<XmlElement>()
                .SelectMany(k => k.ChildNodes.OfType<XmlElement>()))
            {
                DateTime t;
                bool tarih = DateTime.TryParse(e.InnerText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) && t.Year > 1970;
                if (e.LocalName == "Win32LastModifiedTime" && tarih) degisme = t;
                if (e.LocalName == "Win32CreationTime" && tarih) olusma = t;
                x.Append("<" + XmlConvert.EncodeLocalName(e.LocalName) + " xmlns=\""
                    + Kacir(e.NamespaceURI).Replace("\"", "&quot;") + "\"/>");
            }
            if (olusma != null || degisme != null)
            {
                y.ZamanAyarla(o, olusma, degisme);
                YazmaOldu();
            }
            Xml(s, 207, "<D:multistatus xmlns:D=\"DAV:\"><D:response><D:href>" + Kacir(TamAdres(p))
                + "</D:href><D:propstat><D:prop>" + x + "</D:prop><D:status>HTTP/1.1 200 OK</D:status>"
                + "</D:propstat></D:response></D:multistatus>");
        }

        /// <summary>Tek kullanıcılı bağlantıda kilit yalnızca biçimseldir; Windows bekler.</summary>
        void Kilitle(HttpListenerRequest q, HttpListenerResponse s, string[] p)
        {
            var y = Yazan();
            uint ust = UstKlasor(p);
            var h = Bul(p, p.Length);
            if (h == null)
            {
                Koy(y, ust, p, null, Stream.Null, 0);
                BosDosyaOldu(p);
            }
            lock (kilitler) kilitler.Add(Adres(p));
            string kilit = "opaquelocktoken:" + Guid.NewGuid();
            s.Headers["Lock-Token"] = "<" + kilit + ">";
            Xml(s, h == null ? 201 : 200, "<D:prop xmlns:D=\"DAV:\"><D:lockdiscovery><D:activelock><D:locktype><D:write/>"
                + "</D:locktype><D:lockscope><D:exclusive/></D:lockscope><D:depth>0</D:depth><D:timeout>Second-3600"
                + "</D:timeout><D:locktoken><D:href>" + kilit + "</D:href></D:locktoken></D:activelock>"
                + "</D:lockdiscovery></D:prop>");
        }
    }

    /// <summary>Sürücü harfi işlemleri ve Windows WebClient hizmeti.</summary>
    public static class SurucuHarfi
    {
        [DllImport("user32")] static extern IntPtr GetShellWindow();
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint no);
        [DllImport("kernel32", SetLastError = true)]
        static extern IntPtr OpenProcess(uint erisim, bool miras, uint no);
        [DllImport("advapi32", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr p, uint erisim, out IntPtr t);
        [DllImport("advapi32", SetLastError = true)]
        static extern bool DuplicateTokenEx(IntPtr t, uint erisim, IntPtr o, int duzey, int tur, out IntPtr yeni);
        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessWithTokenW(IntPtr t, uint oturum, string uygulama, StringBuilder komut,
            uint bayrak, IntPtr ortam, string klasor, ref Baslatma b, out Surec s);
        [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr h, out uint kod);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Baslatma
        {
            public int Boy;
            public string A, B, C;
            public int X, Y, En, Yuk, Xs, Ys, Dolgu, Bayrak;
            public short Goster, Ek;
            public IntPtr Ek2, Girdi, Cikti, HataC;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Surec { public IntPtr P, T; public uint PNo, TNo; }

        public static bool YoneticiMi()
        {
            using (var k = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(k).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>net.exe'yi çalıştırır. Program yöneticiyken harfin Dosya Gezgini'nde görünmesi
        /// için komut, masaüstü oturumunun normal yetkisiyle başlatılır.</summary>
        static uint Net(string arg) { return NormalYetkiyle(Path.Combine(Environment.SystemDirectory, "net.exe"), arg, true); }

        /// <summary>Dosyayı Windows'taki varsayılan programıyla, yönetici yetkisi vermeden açar.</summary>
        public static void DosyaAc(string yol)
        {
            NormalYetkiyle(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                "\"" + yol + "\"", false);
        }

        static uint NormalYetkiyle(string program, string arg, bool bekle)
        {
            if (!YoneticiMi())
                using (var p = Process.Start(new ProcessStartInfo(program, arg) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    if (!bekle) return 0;
                    if (!p.WaitForExit(90000)) throw new DiskHatasi("Windows sürücü isteğine yanıt vermedi.");
                    return (uint)p.ExitCode;
                }
            IntPtr surec = IntPtr.Zero, jeton = IntPtr.Zero, yeni = IntPtr.Zero;
            try
            {
                uint no;
                GetWindowThreadProcessId(GetShellWindow(), out no);
                var b = new Baslatma { Boy = Marshal.SizeOf(typeof(Baslatma)), Bayrak = bekle ? 1 : 0 };     // 1: gizli pencere
                Surec s;
                if (no == 0 || (surec = OpenProcess(0x1000, false, no)) == IntPtr.Zero
                    || !OpenProcessToken(surec, 0x0002, out jeton)
                    || !DuplicateTokenEx(jeton, 0x018B, IntPtr.Zero, 2, 1, out yeni)
                    || !CreateProcessWithTokenW(yeni, 0, program, new StringBuilder("\"" + program + "\" " + arg),
                        0x08000000, IntPtr.Zero, Environment.SystemDirectory, ref b, out s))
                    throw new DiskHatasi("Sürücü bağlantısı başlatılamadı.");
                uint kod = bekle ? WaitForSingleObject(s.P, 90000) : 1;
                if (kod == 0) GetExitCodeProcess(s.P, out kod);
                CloseHandle(s.P);
                CloseHandle(s.T);
                if (kod == 258) throw new DiskHatasi("Windows sürücü isteğine yanıt vermedi.");
                return bekle ? kod : 0;
            }
            finally
            {
                foreach (var h in new[] { surec, jeton, yeni }) if (h != IntPtr.Zero) CloseHandle(h);
            }
        }

        /// <summary>Klasörü veya sürücüyü Gezgin'de açar. Yönetici yetkisiyle başlatılan bir Gezgin, normal
        /// oturumda bağlanan harfi göremez.</summary>
        public static void GezginAc(char harf)
        {
            NormalYetkiyle(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                harf + ":\\", false);
        }

        static uint Komut(string komut)
        {
            return NormalYetkiyle(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /s /c \"" + komut + "\"", true);
        }

        public class Baglanti
        {
            public char Harf;       // harfsiz bağlantıda '\0'
            public string Yol;
            public bool Dav;
            /// <summary>Bu programın sunucusuysa bağlantı noktası, değilse 0.</summary>
            public int Port
            {
                get
                {
                    var m = Regex.Match(Yol, @"^\\\\localhost@(\d{1,5})\\[0-9a-f]{32}\\", RegexOptions.IgnoreCase);
                    return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                }
            }
        }

        /// <summary>"net use" çıktısını okur; yol uzunsa ağın adı sonraki satırdadır.</summary>
        public static List<Baglanti> Coz(string[] satirlar)
        {
            var l = new List<Baglanti>();
            for (int i = 0; i < satirlar.Length; i++)
            {
                var m = Regex.Match(satirlar[i], @"(?:\b([A-Z]):\s+)?(\\\\\S.*)$");
                if (!m.Success) continue;
                const string dav = "Web Client Network";
                l.Add(new Baglanti
                {
                    Harf = m.Groups[1].Success ? m.Groups[1].Value[0] : '\0', Yol = m.Groups[2].Value.Trim(),
                    Dav = satirlar[i].Contains(dav) || i + 1 < satirlar.Length && satirlar[i + 1].Contains(dav)
                });
            }
            return l;
        }

        /// <summary>Masaüstü oturumunun ağ bağlantıları; yöneticiyken bunlar doğrudan görülemez.</summary>
        public static List<Baglanti> Baglantilar()
        {
            string f = Path.GetTempFileName();
            try
            {
                Komut("\"" + Path.Combine(Environment.SystemDirectory, "net.exe") + "\" use > \"" + f + "\"");
                return Coz(File.ReadAllLines(f, Encoding.Default));
            }
            catch (IOException) { return new List<Baglanti>(); }
            finally { try { File.Delete(f); } catch (IOException) { } }
        }

        /// <summary>Beklenmedik biçimde kapanmış eski bir oturumdan kalan, artık yanıt vermeyen harfleri kaldırır.</summary>
        public static void OluleriKaldir(List<Baglanti> l)
        {
            var dinleyen = new HashSet<int>(System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners().Select(x => x.Port));
            foreach (var b in l.Where(x => x.Harf != '\0' && x.Port != 0 && !dinleyen.Contains(x.Port)).ToList())
                if (Ayir(b.Harf, true)) l.Remove(b);
        }

        public static List<char> BosHarfler() { return BosHarfler(Baglantilar()); }

        /// <summary>Boş harfler; en uygunu başta: son kullanılan, sonra M'den Z'ye, sonra kalanlar.</summary>
        public static List<char> BosHarfler(List<Baglanti> l)
        {
            var dolu = new HashSet<char>(DriveInfo.GetDrives().Select(d => d.Name[0]).Concat(l.Select(b => b.Harf)));
            using (var k = Registry.CurrentUser.OpenSubKey("Network"))
                if (k != null) foreach (var a in k.GetSubKeyNames()) dolu.Add(char.ToUpperInvariant(a[0]));
            return Enumerable.Range('D', 23).Select(x => (char)x).Where(x => !dolu.Contains(x))
                .OrderBy(x => Ayarlar.Al("drive", "") == x.ToString() ? 0 : x >= 'M' ? 1 : 2).ThenBy(x => x).ToList();
        }

        public static void Bagla(char harf, string unc)
        {
            if (Net("use " + harf + ": \"" + unc + "\" /persistent:no") == 0)
            {
                // Harf, kullanıcının gördüğü oturumda gerçekten açılıyor mu?
                for (int i = 0; i < 5; i++, Thread.Sleep(400))
                    if (Komut("if exist " + harf + ":\\ (exit 0) else (exit 1)") == 0) return;
                Ayir(harf, true);
            }
            throw new DiskHatasi("Windows sürücü harfini bağlayamadı.");
        }

        /// <summary>Sırayla dener: başka bir programın tuttuğu harf önceden görülemeyebilir.</summary>
        public static char Bagla(IEnumerable<char> harfler, string unc)
        {
            DiskHatasi son = null;
            foreach (char h in harfler.Take(3))
                try { Bagla(h, unc); return h; }
                catch (DiskHatasi e) { son = e; }
            throw son ?? new DiskHatasi("Boş sürücü harfi kalmadı.");
        }

        /// <summary>Harfi ayırır. Açık dosya varsa ve zorla değilse false döner.</summary>
        public static bool Ayir(char harf, bool zorla)
        {
            return Net("use " + harf + ": /delete " + (zorla ? "/y" : "/n")) == 0;
        }

        // --- WebClient hizmeti ---

        static readonly WebClientSinir sinir = new WebClientSinir();

        /// <summary>
        /// Windows'un 50 MB dosya ve yaklaşık 1000 öğelik klasör sınırını sürücü bağlıyken 4 GB'a çıkarır.
        /// Eski değerler saklanır ve SinirGeriAl ile yerine konur. Hizmet yeniden başlatılacağı için başka bir
        /// WebDAV bağlantısı varsa dokunulmaz; o zaman ve hata olursa sürücü Windows'un sınırıyla bağlanır.
        /// </summary>
        public static void SinirGenislet(List<Baglanti> l)
        {
            if (!YoneticiMi() || l.Any(b => b.Dav)) return;
            try
            {
                if (!sinir.Genislet()) return;
                using (var h = new ServiceController("WebClient"))
                    if (h.Status == ServiceControllerStatus.Running)
                    {
                        h.Stop();
                        h.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    }
            }
            catch (Exception) { }       // sınır kolaylıktır; bağlamayı engellemez
        }

        /// <summary>Windows'un eski sınırını yerine koyar; çalışan hizmet bunu sonraki başlangıcında okur.</summary>
        public static void SinirGeriAl()
        {
            if (!YoneticiMi()) return;
            try
            {
                if (sinir.GeriAl(Ayarlar.Al("webclient", "")) && Ayarlar.Al("webclient", "") != "") Ayarlar.Yaz("webclient", "");
            }
            catch (Exception) { }       // kayıt durur, sonraki açılışta yeniden denenir
        }

        public static void HizmetiBaslat()
        {
            try
            {
                using (var h = new ServiceController("WebClient"))
                {
                    if (h.Status == ServiceControllerStatus.Running) return;
                    if (h.Status != ServiceControllerStatus.StartPending) h.Start();
                    h.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                }
            }
            catch (Exception)
            {
                throw new DiskHatasi("Windows WebClient hizmeti başlatılamadı. Hizmetler'de devre dışı olmadığını denetleyin.");
            }
        }
    }

    /// <summary>USB diski Windows'tan güvenle çıkarma.</summary>
    public static class DiskCikarma
    {
        static Guid DiskArayuzu = new Guid("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");

        [StructLayout(LayoutKind.Sequential)]
        struct Arayuz { public int Boy; public Guid Sinif; public int Bayrak; public IntPtr Ek; }
        [StructLayout(LayoutKind.Sequential)]
        struct Aygit { public int Boy; public Guid Sinif; public uint No; public IntPtr Ek; }

        [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevsW(ref Guid g, IntPtr a, IntPtr h, uint bayrak);
        [DllImport("setupapi", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr l, IntPtr a, ref Guid g, uint i, ref Arayuz ar);
        [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr l, ref Arayuz ar, IntPtr d, int boy, out int gereken,
            ref Aygit a);
        [DllImport("setupapi")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr l);
        [DllImport("cfgmgr32")] static extern int CM_Get_Parent(out uint ust, uint no, uint bayrak);
        [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
        static extern int CM_Request_Device_EjectW(uint no, out int neden, StringBuilder ad, int boy, uint bayrak);

        /// <summary>Diskin USB aygıtı (üst aygıt) numarası; bulunamazsa 0.</summary>
        public static uint AygitBul(int diskNo)
        {
            var l = SetupDiGetClassDevsW(ref DiskArayuzu, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (l == new IntPtr(-1)) return 0;
            try
            {
                var ar = new Arayuz { Boy = Marshal.SizeOf(typeof(Arayuz)) };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(l, IntPtr.Zero, ref DiskArayuzu, i, ref ar); i++)
                {
                    int boy;
                    var a = new Aygit { Boy = Marshal.SizeOf(typeof(Aygit)) };
                    SetupDiGetDeviceInterfaceDetailW(l, ref ar, IntPtr.Zero, 0, out boy, ref a);
                    if (boy <= 0) continue;
                    var d = Marshal.AllocHGlobal(boy);
                    try
                    {
                        Marshal.WriteInt32(d, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetailW(l, ref ar, d, boy, out boy, ref a)) continue;
                        if (DiskKaynagi.AygitNo(Marshal.PtrToStringUni(d + 4)) != diskNo) continue;
                        uint ust;
                        return CM_Get_Parent(out ust, a.No, 0) == 0 ? ust : 0;
                    }
                    finally { Marshal.FreeHGlobal(d); }
                }
                return 0;
            }
            finally { SetupDiDestroyDeviceInfoList(l); }
        }

        public static void Cikar(int diskNo)
        {
            uint a = AygitBul(diskNo);
            if (a == 0) throw new DiskHatasi("Disk aygıtı bulunamadı.");
            for (int i = 0; i < 5; i++)     // Windows diski kısa süre meşgul tutabilir
            {
                int neden;
                if (CM_Request_Device_EjectW(a, out neden, new StringBuilder(260), 260, 0) == 0 && neden == 0) return;
                Thread.Sleep(700);
            }
            throw new DiskHatasi("Disk şu anda çıkarılamıyor; başka bir program kullanıyor olabilir.");
        }
    }
}
