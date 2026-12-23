// Betikler için komut satırı (mwdb.exe). Mac diskine hiçbir şey yazmaz; yarım kalmış yazmaları da tamamlamaz.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    public static class KomutSatiri
    {
        public const int Tamam = 0, Sorun = 1, Kullanim = 2, ParolaGerek = 3, MacBilgisi = 4;
        const int EnUzunParola = 1024;

        /// <summary>Testler gerçek diskleri listelememek için değiştirir.</summary>
        public static Func<List<DiskBilgisi>> DiskKancasi = DiskKaynagi.Listele;

        class KullanimHatasi : Exception { public KullanimHatasi(string m) : base(m) { } }
        class ParolaHatasi : Exception { public ParolaHatasi(string m) : base(m) { } }

        class Secim
        {
            public Birim Birim;
            public KilitliBirim Kilitli;
            public string Ad { get { return Birim != null ? Birim.Ad : Kilitli.Ad; } }
        }

        static int Main(string[] arg)
        {
            var eski = Console.OutputEncoding;
            var iptal = new CancellationTokenSource();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; iptal.Cancel(); };
            try
            {
                try { Console.OutputEncoding = new UTF8Encoding(false); }
                catch (IOException) { }                 // konsol yok, çıktı dosyaya gidiyor
                // Betikten gelen parola UTF-8'dir; elle yazılan tuş tuş okunur ve ekrana yansıtılmaz.
                var girdi = Console.IsInputRedirected ? (TextReader)new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)) : new KonsolGirdi(iptal.Token);
                return Calistir(arg, girdi, Console.Out, Console.Error, iptal.Token);
            }
            finally
            {
                try { Console.OutputEncoding = eski; }  // kullanıcının konsolu eski hâline döner
                catch (IOException) { }
            }
        }

        /// <summary>Konsoldan yansıtmadan okur. Enter satır sonu, geri silme '\b' olarak gelir.</summary>
        sealed class KonsolGirdi : TextReader
        {
            readonly CancellationToken iptal;
            public KonsolGirdi(CancellationToken iptal) { this.iptal = iptal; }

            public override int Read()
            {
                while (true)
                {
                    while (!Console.KeyAvailable)           // Ctrl+C beklerken de çalışsın
                    {
                        iptal.ThrowIfCancellationRequested();
                        Thread.Sleep(20);
                    }
                    var t = Console.ReadKey(true);
                    if (t.Key == ConsoleKey.Enter) { Console.Error.WriteLine(); return '\n'; }
                    if (t.KeyChar == '\b' || t.KeyChar >= ' ') return t.KeyChar;
                }
            }
        }

        static string Yardim
        {
            get
            {
                return Uygulama.Ad + " " + Uygulama.Surum + "\n\n" + Dil.C("Kullanım:") + "\n" +
                    "  mwdb disks\n" +
                    "  mwdb volumes   <" + Dil.C("kaynak") + ">\n" +
                    "  mwdb snapshots <" + Dil.C("kaynak") + ">\n" +
                    "  mwdb ls        <" + Dil.C("kaynak") + "> [" + Dil.C("yol") + "] [--recursive]\n" +
                    "  mwdb copy      <" + Dil.C("kaynak") + "> <" + Dil.C("yol") + "> <" + Dil.C("klasör") + "> [--no-verify]\n" +
                    "  mwdb check     <" + Dil.C("kaynak") + ">\n\n" +
                    Dil.C("Kaynak: disk imajının yolu veya disk:N (yönetici gerekir).") + "\n\n" +
                    "  --volume <n|" + Dil.C("ad") + ">\n  --snapshot <n|" + Dil.C("ad") + ">\n  --password-stdin\n  --json\n\n" +
                    Dil.C("Çıkış kodları: 0 tamam, 1 sorun, 2 yanlış kullanım, 3 parola gerekli veya yanlış, 4 kopyalandı ama Mac'e özgü bilgiler alınmadı.") + "\n" +
                    Dil.C("Mac diskine hiçbir şey yazılmaz.");
            }
        }

        public static int Calistir(string[] arg, TextReader girdi, TextWriter cikti, TextWriter hata, CancellationToken iptal)
        {
            try { return new Is(girdi, cikti, hata, iptal).Yurut(arg); }
            catch (KullanimHatasi e) { hata.WriteLine(e.Message + "\n\n" + Yardim); return Kullanim; }
            catch (ParolaHatasi e) { hata.WriteLine(e.Message); return ParolaGerek; }
            catch (OperationCanceledException) { hata.WriteLine(Dil.C("İptal edildi.")); return Sorun; }
            catch (DiskHatasi e) { hata.WriteLine(e.Message); return Sorun; }
            catch (IOException e) { hata.WriteLine(e.Message); return Sorun; }
            catch (UnauthorizedAccessException e) { hata.WriteLine(e.Message); return Sorun; }
            catch (ArgumentException e) { hata.WriteLine(e.Message); return Kullanim; }         // yolda geçersiz karakter
            catch (NotSupportedException e) { hata.WriteLine(e.Message); return Kullanim; }
        }

        /// <summary>Diskten gelen adlar uçbirimi yönetemesin: denetim karakterleri gösterilmez.</summary>
        internal static string Temiz(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++) if (char.IsControl(c[i]) || char.GetUnicodeCategory(c[i]) == UnicodeCategory.Format) c[i] = '?';
            return new string(c);
        }

        sealed class Is
        {
            readonly TextReader girdi;
            readonly TextWriter cikti, hata;
            readonly CancellationToken iptal;
            readonly List<string> duz = new List<string>();
            string birimSecimi, goruntuSecimi;
            bool json, parolaVar, dogrula = true, alt;
            List<Secim> birimler;
            readonly HashSet<string> soylenen = new HashSet<string>();

            public Is(TextReader girdi, TextWriter cikti, TextWriter hata, CancellationToken iptal)
            {
                this.girdi = girdi;
                this.cikti = cikti;
                this.hata = hata;
                this.iptal = iptal;
            }

            public int Yurut(string[] arg)
            {
                bool secenek = true;
                for (int i = 0; i < arg.Length; i++)
                {
                    string a = arg[i];
                    if (!secenek || !a.StartsWith("--", StringComparison.Ordinal)) { duz.Add(a); continue; }
                    switch (a)
                    {
                        case "--": secenek = false; break;      // sonrası "-" ile başlasa da addır
                        case "--json": json = true; break;
                        case "--recursive": alt = true; break;
                        case "--no-verify": dogrula = false; break;
                        case "--password-stdin": parolaVar = true; break;
                        case "--help": cikti.WriteLine(Yardim); return Tamam;
                        case "--version": cikti.WriteLine(Uygulama.Surum); return Tamam;
                        case "--volume":
                        case "--snapshot":
                            if (++i == arg.Length) throw new KullanimHatasi(Dil.C("{0} bir değer ister.", a));
                            if (a == "--volume") birimSecimi = arg[i]; else goruntuSecimi = arg[i];
                            break;
                        default: throw new KullanimHatasi(Dil.C("Bilinmeyen seçenek: {0}", Temiz(a)));
                    }
                }
                if (duz.Count == 0) throw new KullanimHatasi(Dil.C("Komut verilmedi."));
                switch (duz[0])
                {
                    case "disks": Say(1, 1); return Diskler();
                    case "volumes": Say(2, 2); return Kaynakla(Birimler);
                    case "snapshots": Say(2, 2); return Kaynakla(k => Goruntuler(Sec(k)));
                    case "ls": Say(2, 3); return Kaynakla(k => Listele(SecVeGoruntu(k)));
                    case "copy": Say(4, 4); return Kaynakla(k => Kopyala(SecVeGoruntu(k)));
                    case "check": Say(2, 2); return Kaynakla(Denetle);
                }
                throw new KullanimHatasi(Dil.C("Bilinmeyen komut: {0}", Temiz(duz[0])));
            }

            void Say(int enAz, int enCok)
            {
                if (duz.Count < enAz || duz.Count > enCok) throw new KullanimHatasi(Dil.C("Eksik veya fazla değer."));
            }

            // --- kaynak ve birim seçimi ---

            int Kaynakla(Func<Kaynak, int> is_)
            {
                int no;
                bool disk = duz[1].StartsWith("disk:", StringComparison.OrdinalIgnoreCase);
                if (!disk) no = -1;
                else if (!int.TryParse(duz[1].Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out no))
                    throw new KullanimHatasi(Dil.C("Disk numarası anlaşılamadı."));
                using (var k = disk ? new DiskKaynagi(no) : Imaj.Ac(duz[1]))
                    try
                    {
                        if (k is DmgKaynagi) Soyle(Imaj.SinamaNotu("DMG"));
                        birimler = Ac(k);
                        return is_(k);
                    }
                    finally
                    {
                        if (birimler != null)
                            foreach (var b in birimler.Select(x => x.Birim).OfType<IDisposable>()) b.Dispose();
                    }
            }

            List<Secim> Ac(Kaynak k)
            {
                var s = new List<Secim>();
                var notlar = new List<string>();
                foreach (var b in Bolum.Bul(k).Where(x => x.Okunabilir))
                    try
                    {
                        if (b.Tur == "APFS")
                        {
                            var kilitli = new List<KilitliBirim>();
                            s.AddRange(ApfsKap.BirimleriAc(k, b.Bas, b.Boyut, notlar, kilitli).Select(x => new Secim { Birim = x }));
                            s.AddRange(kilitli.Select(x => new Secim { Kilitli = x }));
                            continue;
                        }
                        if (KurtarmaKaydi.Bekleyen(KurtarmaKaydi.Kimlik(k, b.Bas)).Count > 0)
                            notlar.Add(Dil.C("Bu diskte yarım kalmış bir yazma var. Önce diski programın penceresinde açın."));
                        s.Add(new Secim { Birim = new HfsPlus(k, b.Bas, b.Boyut) });
                    }
                    catch (DiskHatasi e) { notlar.Add(e.Message); }
                foreach (string n in notlar) hata.WriteLine(Temiz(Dil.C(n)));
                if (s.Count == 0) throw new DiskHatasi("Okunabilir Mac bölümü bulunamadı.");
                return s;
            }

            void Soyle(string m) { if (soylenen.Add(m)) hata.WriteLine(Temiz(m)); }

            /// <summary>Pencerenin şeritte gösterdiği disk uyarıları.</summary>
            List<string> Uyar(Birim b)
            {
                var l = b.Uyarilar.Select(x => Dil.C(x)).ToList();
                foreach (string u in l) Soyle(b.Ad + ": " + u);
                return l;
            }

            static int Bul(string istenen, IList<string> adlar)
            {
                int n;
                if (int.TryParse(istenen, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1 && n <= adlar.Count) return n - 1;
                var l = Enumerable.Range(0, adlar.Count).Where(i => adlar[i] == istenen).ToList();
                return l.Count == 1 ? l[0] : -1;
            }

            Birim Sec(Kaynak k)
            {
                int i = birimSecimi != null ? Bul(birimSecimi, birimler.Select(x => x.Ad).ToList()) : birimler.Count == 1 ? 0 : -1;
                if (i < 0)
                    throw new KullanimHatasi((birimSecimi == null ? Dil.C("Birden çok birim var; --volume ile seçin:") : Dil.C("Birim bulunamadı. Var olanlar:")) +
                        string.Concat(birimler.Select((x, n) => "\n  " + (n + 1) + "  " + Temiz(x.Ad))));
                var s = birimler[i];
                if (s.Birim != null) { Uyar(s.Birim); return s.Birim; }
                if (!parolaVar) throw new ParolaHatasi(Dil.C("Birim kilitli; parolayı --password-stdin ile verin."));
                using (var p = ParolaOku())
                    s.Birim = s.Kilitli.Ac(p, iptal);
                if (s.Birim == null) throw new ParolaHatasi(Dil.C("Parola yanlış."));
                Soyle(Imaj.SinamaNotu("FileVault"));
                Uyar(s.Birim);
                return s.Birim;
            }

            /// <summary>İlk satır paroladır. Metin nesnesine çevrilmez, okunduktan sonra ara dizi silinir.</summary>
            Parola ParolaOku()
            {
                var c = new char[EnUzunParola];
                bool elle = girdi is KonsolGirdi;
                if (elle) hata.Write(Dil.C("Parola") + ": ");
                try
                {
                    int n = 0;
                    for (int x; (x = girdi.Read()) >= 0 && x != '\n'; )
                    {
                        if (elle && x == '\b') { if (n > 0) c[--n] = '\0'; continue; }
                        if (n == c.Length) throw new ParolaHatasi(Dil.C("Parola yanlış."));
                        c[n++] = (char)x;
                    }
                    if (n > 0 && c[n - 1] == '\r') n--;
                    if (n > 0 && c[0] == '\uFEFF') { Array.Copy(c, 1, c, 0, n - 1); n--; }  // PowerShell işareti başa koyabilir
                    var tam = new char[n];
                    Array.Copy(c, tam, n);
                    try { return new Parola(tam); }
                    finally { Array.Clear(tam, 0, n); }
                }
                finally { Array.Clear(c, 0, c.Length); }
            }

            Birim SecVeGoruntu(Kaynak k)
            {
                var b = Sec(k);
                if (goruntuSecimi == null) return b;
                var a = b as Apfs;
                var l = a == null ? new List<AnlikGoruntu>() : a.Goruntuler();
                int i = Bul(goruntuSecimi, l.Select(x => x.Ad).ToList());
                if (i < 0) throw new DiskHatasi("Anlık görüntü bulunamadı.");
                Soyle(Imaj.SinamaNotu(Dil.C("Anlık görüntü")));
                return a.GoruntuAc(l[i]);
            }

            // --- komutlar ---

            int Diskler()
            {
                var l = DiskKancasi();
                if (json)
                {
                    Json(l.Select(d => new Dictionary<string, object> { { "disk", d.No }, { "model", d.Model }, { "size", d.Boyut }, { "usb", d.Usb }, { "mac", d.Mac } }));
                    return Tamam;
                }
                foreach (var d in l) cikti.WriteLine("disk:" + d.No + "\t" + Bicim.Boyut(d.Boyut) + "\t" + (d.Mac ?? "-") + "\t" + Temiz(Dil.C(d.Model)));
                return Tamam;
            }

            int Birimler(Kaynak k)
            {
                var uyari = birimler.Select(x => x.Birim == null ? new List<string>() : Uyar(x.Birim)).ToList();
                if (json)
                {
                    Json(birimler.Select((x, i) => new Dictionary<string, object>
                    {
                        { "number", i + 1 }, { "name", x.Ad }, { "type", x.Birim == null ? "APFS" : x.Birim.Tur }, { "locked", x.Birim == null },
                        { "size", x.Birim == null ? null : (object)x.Birim.Boyut }, { "warnings", uyari[i] }
                    }));
                    return Tamam;
                }
                for (int i = 0; i < birimler.Count; i++)
                {
                    var b = birimler[i].Birim;
                    cikti.WriteLine((i + 1) + "\t" + (b == null ? "APFS\t" + Dil.C("kilitli") : b.Tur + "\t" + Bicim.Boyut(b.Boyut)) + "\t" + Temiz(birimler[i].Ad));
                }
                return Tamam;
            }

            int Goruntuler(Birim b)
            {
                var a = b as Apfs;
                var l = a == null ? new List<AnlikGoruntu>() : a.Goruntuler();
                if (json) Json(l.Select((x, i) => new Dictionary<string, object> { { "number", i + 1 }, { "name", x.Ad }, { "created", x.Zaman } }));
                else for (int i = 0; i < l.Count; i++) cikti.WriteLine((i + 1) + "\t" + Tarih(l[i].Zaman) + "\t" + Temiz(l[i].Ad));
                return Tamam;
            }

            static string Tarih(DateTime? t) { return t == null ? "-" : t.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }

            /// <summary>Kök için null döndürür.</summary>
            static Oge YolBul(Birim b, string yol)
            {
                Oge o = null;
                foreach (string ham in yol.Split('/').Where(x => x != ""))
                {
                    if (o != null && !o.Klasor) throw new DiskHatasi("Yol bulunamadı.");
                    string ad = ham.Normalize(NormalizationForm.FormC);
                    var l = b.Listele(o == null ? Birim.Kok : o.Cnid);
                    o = l.FirstOrDefault(x => x.Ad == ad);
                    if (o == null) throw new DiskHatasi("Yol bulunamadı.");
                }
                return o;
            }

            int Listele(Birim b)
            {
                string kokYol = duz.Count > 2 ? duz[2].Trim('/') : "";
                var bas = YolBul(b, kokYol);
                var satirlar = new List<Dictionary<string, object>>();
                int kod = Tamam;
                Action<Oge, string> yaz = (o, y) =>
                {
                    if (json)
                        satirlar.Add(new Dictionary<string, object>
                        {
                            { "path", "/" + y }, { "type", o.Klasor ? "folder" : o.Sembolik ? "link" : "file" },
                            { "size", o.Klasor ? null : (object)o.Boyut }, { "modified", o.Degisme }
                        });
                    else cikti.WriteLine((o.Klasor ? "d" : o.Sembolik ? "l" : "-") + "\t" + (o.Klasor ? "-" : o.Boyut.ToString(CultureInfo.InvariantCulture)) +
                        "\t" + Tarih(o.Degisme) + "\t" + Temiz(alt ? "/" + y : o.Ad));
                };
                if (bas != null && !bas.Klasor) yaz(bas, kokYol);
                else
                {
                    var gezilen = new HashSet<uint>();
                    var sira = new Stack<KeyValuePair<uint, string>>();
                    sira.Push(new KeyValuePair<uint, string>(bas == null ? Birim.Kok : bas.Cnid, kokYol));
                    while (sira.Count > 0)
                    {
                        iptal.ThrowIfCancellationRequested();
                        var x = sira.Pop();
                        if (!gezilen.Add(x.Key)) continue;
                        List<Oge> l;
                        try { l = b.Listele(x.Key); }
                        catch (DiskAyrildiHatasi) { throw; }
                        catch (DiskHatasi e)
                        {
                            if (!alt) throw;
                            hata.WriteLine(Temiz("/" + x.Value) + ": " + e.Message);
                            kod = Sorun;
                            continue;
                        }
                        foreach (var o in l)
                        {
                            string y = x.Value == "" ? o.Ad : x.Value + "/" + o.Ad;
                            yaz(o, y);
                            if (alt && o.Klasor) sira.Push(new KeyValuePair<uint, string>(o.Cnid, y));
                        }
                    }
                }
                if (json) Json(satirlar);
                return kod;
            }

            int Kopyala(Birim b)
            {
                string hedef = duz[3];
                HedefYeri.Denetle(hedef, -1);
                var o = YolBul(b, duz[2]);
                var l = o == null ? b.Listele(Birim.Kok) : new List<Oge> { o };
                var k = new Kopyalayici(b, iptal, null) { Dogrula = dogrula };
                k.Kopyala(l, hedef);
                var s = k.Sonuc;
                if (json)
                    Json(new Dictionary<string, object>
                    {
                        { "files", s.Dosya }, { "folders", s.Klasor }, { "bytes", s.Bayt }, { "verified", s.Dogrulanan }, { "alreadyThere", s.Ayni },
                        { "skipped", Liste(s.Atlanan) }, { "failed", Liste(s.Hatalar) }, { "macDataNotCopied", Liste(s.EkKayip) }, { "warnings", Uyar(b) }
                    });
                else
                {
                    cikti.WriteLine(Dil.C("{0} dosya kopyalandı ({1}).", s.Dosya, Bicim.Boyut(s.Bayt)));
                    if (s.Ayni > 0) cikti.WriteLine(Dil.C("{0} dosya hedefte zaten vardı.", s.Ayni));
                    foreach (var x in s.Atlanan.Concat(s.Hatalar)) hata.WriteLine(Temiz(x.Key) + ": " + Temiz(Dil.C(x.Value)));
                    foreach (var x in s.EkKayip) hata.WriteLine(Temiz(x.Key) + ": " + Dil.C("Mac'e özgü bilgi alınmadı: {0}", Temiz(Dil.C(x.Value))));
                }
                return s.Hatalar.Count > 0 ? Sorun : s.EkKayip.Count > 0 ? MacBilgisi : Tamam;
            }

            static List<object> Liste(IEnumerable<KeyValuePair<string, string>> l)
            {
                return l.Select(x => (object)new Dictionary<string, object> { { "path", x.Key }, { "reason", Dil.C(x.Value) } }).ToList();
            }

            int Denetle(Kaynak k)
            {
                var sonuc = new List<object>();
                int kod = Tamam;
                // is_ null döndürürse sağlam, metin döndürürse sorun yok ama doğrulanamadı.
                Action<string, List<string>, Func<string>> dene = (ad, uyari, is_) =>
                {
                    string sorun = null, eksik = null;
                    try { eksik = is_(); }
                    catch (DiskAyrildiHatasi) { throw; }
                    catch (DiskHatasi e) { sorun = e.Message; kod = Sorun; }
                    sonuc.Add(new Dictionary<string, object>
                    {
                        { "name", ad }, { "healthy", sorun != null ? false : eksik != null ? null : (object)true }, { "problem", sorun ?? eksik }, { "warnings", uyari }
                    });
                    if (!json) cikti.WriteLine(Temiz(ad) + ": " + (sorun ?? eksik ?? Dil.C("sağlam")));
                };
                Action<Birim> birimDene = b => dene(b.Ad, Uyar(b), () => { b.Denetle(iptal, x => { }); return null; });
                var dmg = k as DmgKaynagi;
                if (dmg != null) dene("DMG", new List<string>(), () => dmg.Eksigi(dmg.Dogrula(iptal, x => { })));
                if (birimSecimi != null || birimler.Any(x => x.Birim == null) && parolaVar)
                    birimDene(Sec(k));
                else
                    foreach (var x in birimler)
                    {
                        if (x.Birim == null) { hata.WriteLine(Temiz(x.Ad) + ": " + Dil.C("Birim kilitli; parolayı --password-stdin ile verin.")); kod = kod == Tamam ? ParolaGerek : kod; }
                        else birimDene(x.Birim);
                    }
                if (json) Json(sonuc);
                return kod;
            }

            // --- JSON ---

            void Json(object o)
            {
                var s = new StringBuilder();
                Yaz(s, o);
                cikti.WriteLine(s.ToString());
            }

            static void Yaz(StringBuilder s, object o)
            {
                var ad = o as Dictionary<string, object>;
                var metin = o as string;
                var dizi = o as IEnumerable;
                if (o == null) s.Append("null");
                else if (metin != null)
                {
                    s.Append('"');
                    foreach (char c in metin)       // ASCII dışı her şey kaçırılır: eşi olmayan yarım harfler de bozulmadan geçer
                        if (c == '"' || c == '\\') s.Append('\\').Append(c);
                        else if (c < 32 || c > 126) s.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else s.Append(c);
                    s.Append('"');
                }
                else if (o is bool) s.Append((bool)o ? "true" : "false");
                else if (o is DateTime) s.Append('"').Append(((DateTime)o).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append('"');
                else if (ad != null)
                {
                    s.Append('{');
                    foreach (var x in ad)
                    {
                        if (s[s.Length - 1] != '{') s.Append(',');
                        Yaz(s, x.Key);
                        s.Append(':');
                        Yaz(s, x.Value);
                    }
                    s.Append('}');
                }
                else if (dizi != null)
                {
                    s.Append('[');
                    foreach (var x in dizi)
                    {
                        if (s[s.Length - 1] != '[') s.Append(',');
                        Yaz(s, x);
                    }
                    s.Append(']');
                }
                else s.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
            }
        }
    }
}
