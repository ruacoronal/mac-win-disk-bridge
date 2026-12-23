// HFS+ birimine yazma: dosya ekleme, klasör açma, yeniden adlandırma, silme.
//
// Güvenlik düzeni:
//  1. Dosya içerikleri yalnızca boş bloklara yazılır.
//  2. Dizin değişiklikleri bellekte toplanır; Bitir() bunları önce bilgisayardaki
//     kurtarma kaydına, sonra diske yazar ve geri okuyup karşılaştırır.
//  3. İşlem yarıda kalırsa kayıt durur; sonraki açılışta işlem tamamlanır.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    /// <summary>Büyük uçlu yazma.</summary>
    static class Yaz
    {
        public static void U16(byte[] b, int o, int v)
        {
            b[o] = (byte)(v >> 8);
            b[o + 1] = (byte)v;
        }
        public static void U32(byte[] b, int o, uint v)
        {
            U16(b, o, (int)(v >> 16));
            U16(b, o + 2, (int)(v & 0xFFFF));
        }
        public static void U64(byte[] b, int o, ulong v)
        {
            U32(b, o, (uint)(v >> 32));
            U32(b, o + 4, (uint)v);
        }
    }

    /// <summary>Yazma tümüyle durdu; son işlem grubu geri alındı veya kurtarma kaydında.</summary>
    public class YazmaDurduHatasi : DiskHatasi
    {
        public YazmaDurduHatasi(string m) : base(m) { }
    }

    /// <summary>Yazma daha önce kapatılmış: bu iş yapılamaz, ama yeni bir bozulma yoktur.</summary>
    public class YazmaKapaliHatasi : YazmaDurduHatasi
    {
        public YazmaKapaliHatasi() : base("Yazma kapalı.") { }
    }

    /// <summary>Mac adları: ayrık harf biçimi ve büyük/küçük harf duyarsız sıralama.</summary>
    static class MacAdi
    {
        static bool Yoksayilan(int c)
        {
            return c >= 0x200C && c <= 0x200F || c >= 0x202A && c <= 0x202E
                || c >= 0x206A && c <= 0x206F || c == 0xFEFF;
        }

        /// <summary>Küçük harf karşılığı. Emin olunmayan harflerde false döner.</summary>
        static bool Katla(int c, out int s)
        {
            s = c;
            if (c >= 'A' && c <= 'Z') { s = c + 32; return true; }
            if (c < 0x80) return true;
            switch (c)
            {
                case 0xC6: case 0xD0: case 0xD8: case 0xDE: s = c + 32; return true;
                case 0x110: case 0x126: case 0x132: case 0x13F: case 0x141:
                case 0x14A: case 0x152: case 0x166: s = c + 1; return true;
            }
            if (c >= 0x391 && c <= 0x3A9 && c != 0x3A2) { s = c + 0x20; return true; }
            if (c >= 0x402 && c <= 0x40F) { s = c + 0x50; return true; }
            if (c >= 0x410 && c <= 0x42F) { s = c + 0x20; return true; }
            if (c >= 0x531 && c <= 0x556) { s = c + 0x30; return true; }
            if (c >= 0xC0 && c <= 0xDE) return true;    // diskte ayrık durur, katlanmaz
            int k = char.ToLowerInvariant((char)c);
            if (k == c) return true;
            s = k;
            return false;
        }

        static int Sonraki(byte[] b, ref int i, int son)
        {
            while (i < son)
            {
                int c = b[i] << 8 | b[i + 1], s;
                i += 2;
                if (c == 0) return 0xFFFF;
                if (Yoksayilan(c)) continue;
                Katla(c, out s);
                return s;
            }
            return 0;
        }

        /// <summary>İki adı (UTF-16BE, uzunluk ön ekli) katalog sırasına göre karşılaştırır.</summary>
        public static int Karsilastir(byte[] a, int ao, byte[] b, int bo, bool ikili)
        {
            int an = Coz.U16(a, ao) * 2 + ao + 2, bn = Coz.U16(b, bo) * 2 + bo + 2;
            if (an > a.Length || bn > b.Length) throw new DiskHatasi("Dosya adı bozuk.");
            int i = ao + 2, j = bo + 2;
            if (ikili)
            {
                for (; i < an && j < bn; i++, j++)
                    if (a[i] != b[j]) return a[i] - b[j];
                return (an - ao).CompareTo(bn - bo);
            }
            while (true)
            {
                int x = Sonraki(a, ref i, an), y = Sonraki(b, ref j, bn);
                if (x != y) return x - y;
                if (x == 0) return 0;
            }
        }

        /// <summary>Windows adını Mac'in sakladığı ayrık biçime çevirir.</summary>
        public static string Hazirla(string ad)
        {
            var s = new StringBuilder();
            int i = 0;
            while (i < ad.Length)
            {
                // Bu aralıklardaki karakterleri HFS+ ayrıştırmadan saklar.
                Func<char, bool> sabit = c => c >= 0x2000 && c <= 0x2FFF || c >= 0xF900 && c <= 0xFAFF;
                int j = i;
                while (j < ad.Length && sabit(ad[j]) == sabit(ad[i])) j++;
                string p = ad.Substring(i, j - i);
                if (sabit(ad[i])) s.Append(p);
                else
                    try
                    {
                        foreach (char c in p)
                            if (!char.IsSurrogate(c) && !c.ToString().IsNormalized(NormalizationForm.FormD)
                                && !(c < 0xE00 || c >= 0x1E00 && c < 0x2000 || c >= 0x3040 && c < 0x3100
                                    || c >= 0xAC00 && c <= 0xD7A3))
                                throw Uygunsuz(ad, c.ToString());
                        s.Append(p.Normalize(NormalizationForm.FormD));
                    }
                    catch (ArgumentException) { throw Uygunsuz(ad, "?"); }
                i = j;
            }
            ad = s.ToString();
            int t;
            foreach (char c in ad)
                if (c < 32 || c == '/' || c == ':' || Yoksayilan(c) || !Katla(c, out t))
                    throw Uygunsuz(ad, c < 32 || Yoksayilan(c) ? "U+" + ((int)c).ToString("X4") : c.ToString());
            if (ad.Length == 0 || ad == "." || ad == "..") throw new DiskHatasi("Ad geçersiz.");
            if (ad.Length > 255) throw new DiskHatasi("Ad Mac diski için çok uzun.");
            return ad;
        }

        static DiskHatasi Uygunsuz(string ad, string c)
        {
            return new DiskHatasi("Addaki \"" + c + "\" karakteri Mac diskine güvenle yazılamıyor.");
        }
    }

    /// <summary>Diske yazılacak ardışık sektörler: önceki ve yeni içerik.</summary>
    public class Degisim
    {
        public long Konum;
        public byte[] Eski, Yeni;
    }

    /// <summary>Bilgisayarda tutulan kurtarma kaydı.</summary>
    public static class KurtarmaKaydi
    {
        const string Imza = "DISKKOPRU-KAYIT1";
        public static string Klasor = Path.Combine(Ayarlar.Klasor, "recovery");
        /// <summary>Önceki sürümün kayıtları da aranır: yarım kalmış bir yazma sahipsiz kalmasın.</summary>
        public static string EskiKlasor = Path.Combine(Ayarlar.EskiKlasor, "kurtarma");

        public static string Yaz(byte[] kimlik, List<Degisim> l)
        {
            Directory.CreateDirectory(Klasor);
            string yol = Path.Combine(Klasor, Guid.NewGuid().ToString("N") + ".kayit");
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes(Imza));
            w.Write(kimlik.Length);
            w.Write(kimlik);
            w.Write(l.Count);
            foreach (var d in l)
            {
                w.Write(d.Konum);
                w.Write(d.Eski.Length);
                w.Write(d.Eski);
                w.Write(d.Yeni);
            }
            using (var h = SHA256.Create())
            using (var f = new FileStream(yol, FileMode.CreateNew, FileAccess.Write))
            {
                m.Position = 0;
                var ozet = h.ComputeHash(m);
                m.WriteTo(f);
                f.Write(ozet, 0, ozet.Length);
                f.Flush(true);
            }
            return yol;
        }

        static List<Degisim> Oku(string yol, out byte[] kimlik)
        {
            kimlik = null;
            var b = File.ReadAllBytes(yol);
            if (b.Length < 60 || !Coz.Imza(b, 0, Imza)) return null;
            using (var h = SHA256.Create())
                if (!h.ComputeHash(b, 0, b.Length - 32).SequenceEqual(b.Skip(b.Length - 32))) return null;
            var r = new BinaryReader(new MemoryStream(b));
            r.ReadBytes(Imza.Length);
            kimlik = r.ReadBytes(r.ReadInt32());
            var l = new List<Degisim>();
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var d = new Degisim { Konum = r.ReadInt64() };
                int boy = r.ReadInt32();
                d.Eski = r.ReadBytes(boy);
                d.Yeni = r.ReadBytes(boy);
                l.Add(d);
            }
            return l;
        }

        /// <summary>Bu birime ait yarım kalmış kayıtlar: yol -> değişiklikler.</summary>
        public static List<KeyValuePair<string, List<Degisim>>> Bekleyen(byte[] kimlik)
        {
            var s = new List<KeyValuePair<string, List<Degisim>>>();
            foreach (var yol in new[] { Klasor, EskiKlasor }.Where(Directory.Exists)
                .SelectMany(x => Directory.GetFiles(x, "*.kayit")))
            {
                byte[] k;
                var l = Oku(yol, out k);
                // Özeti tutmayan kayıt, diske yazma başlamadan yarım kalmıştır; atlanır.
                if (l != null && k.SequenceEqual(kimlik))
                    s.Add(new KeyValuePair<string, List<Degisim>>(yol, l));
            }
            return s;
        }

        // Aşağıdakiler yalnızca birim başlığına bakar: dizin yarı yazılmış olsa da çalışmalıdır.

        public static byte[] Kimlik(Kaynak k, long bas)
        {
            var h = k.Oku(bas + 1024, 512);
            var m = new MemoryStream();
            m.Write(h, 16, 4);              // oluşturulma tarihi
            m.Write(h, 104, 8);             // birim kimliği
            m.Write(BitConverter.GetBytes(bas), 0, 8);
            m.Write(BitConverter.GetBytes(k.Boyut), 0, 8);
            return m.ToArray();
        }

        public static long BaslikSektoru(Kaynak k, long bas) { return (bas + 1024) / k.Sektor * k.Sektor; }

        /// <summary>Yazma sürerken diskte duran başlık: "düzgün çıkarıldı" (8) kalkmış, "tutarsız" (11) konmuş.
        /// 0.6.1 ve öncesi 11'i koymazdı; o kayıtlar da tamamlanabilmelidir.</summary>
        static byte[] AraBaslik(Kaynak k, long bas, byte[] eski, bool onceki = false)
        {
            var a = (byte[])eski.Clone();
            int i = (int)(bas + 1024 - BaslikSektoru(k, bas)) + 6;
            a[i] &= 0xFE;
            if (!onceki) a[i] |= 0x08;
            return a;
        }

        /// <summary>Sıra: başlıkta "yazılıyor" işareti, tüm değişiklikler, en son yeni başlık.</summary>
        public static void Uygula(Kaynak k, long bas, List<Degisim> l)
        {
            var h = l.Single(d => d.Konum == BaslikSektoru(k, bas));
            var ara = AraBaslik(k, bas, h.Eski);
            k.Yaz(h.Konum, ara, ara.Length);
            k.Bosalt();
            foreach (var d in l) if (d != h) k.Yaz(d.Konum, d.Yeni, d.Yeni.Length);
            k.Bosalt();
            foreach (var d in l) if (d != h) Dogrula(k, d);
            k.Yaz(h.Konum, h.Yeni, h.Yeni.Length);
            k.Bosalt();
            Dogrula(k, h);
        }

        static void Dogrula(Kaynak k, Degisim d)
        {
            if (!k.DisktenOku(d.Konum, d.Yeni.Length).SequenceEqual(d.Yeni))
                throw new DiskHatasi("Diske yazılan bilgi geri okununca farklı çıktı.");
        }

        /// <summary>Yarım kalan işlemi tamamlar. Diskteki her sektör ya eski ya yeni içerikte
        /// değilse dokunmaz, kaydı kenara koyar ve "kenara"yı çağırır. Birim açılmadan önce çağrılır.
        /// İşlem tamamlandıysa true.</summary>
        public static bool Tamamla(Kaynak k, long bas, long boyut, Action kenara = null)
        {
            var bekleyen = Bekleyen(Kimlik(k, bas));
            if (bekleyen.Count == 0) return false;
            bool yapildi = false;
            k.YazmayaAc(bas, boyut);
            try
            {
                foreach (var x in bekleyen)
                {
                    // 0.6.1, bölüm dışına taşan bir sektörü de kaydedebiliyordu; öyle bir kayıt hiçbir zaman tamamlanamaz.
                    bool uygun = x.Value.Count(d => d.Konum == BaslikSektoru(k, bas)) == 1
                        && x.Value.All(d => d.Konum >= bas && d.Konum <= bas + boyut - d.Yeni.Length);
                    foreach (var d in x.Value)
                    {
                        if (!uygun) break;
                        var simdi = k.DisktenOku(d.Konum, d.Yeni.Length);
                        bool baslik = d.Konum == BaslikSektoru(k, bas);
                        var ara = baslik ? AraBaslik(k, bas, d.Eski) : d.Eski;
                        var ara061 = baslik ? AraBaslik(k, bas, d.Eski, true) : d.Eski;
                        for (int i = 0; i < simdi.Length && uygun; i += k.Sektor)
                            uygun = Ayni(simdi, d.Eski, i, k.Sektor) || Ayni(simdi, d.Yeni, i, k.Sektor)
                                || Ayni(simdi, ara, i, k.Sektor) || Ayni(simdi, ara061, i, k.Sektor);
                    }
                    if (uygun)
                    {
                        Uygula(k, bas, x.Value);
                        File.Delete(x.Key);
                        yapildi = true;
                    }
                    else        // disk bu arada başka yerde değişmiş veya kayıt uygulanamaz; silinmez, kenara konur
                    {
                        File.Move(x.Key, x.Key + ".eski");
                        if (kenara != null) kenara();
                    }
                }
            }
            finally { k.YazmayiKapat(); }
            return yapildi;
        }

        static bool Ayni(byte[] a, byte[] c, int o, int n)
        {
            for (int i = o; i < o + n; i++) if (a[i] != c[i]) return false;
            return true;
        }
    }

    public class HfsYazici
    {
        const int BasAttr = 4, BasSurum = 8, BasDegisme = 20, BasDosya = 32, BasKlasor = 36, BasBos = 48,
            BasSonraki = 52, BasCnid = 64, BasSayac = 68, CatalHarita = 112, CatalTasma = 192,
            CatalKatalog = 272, CatalOznitelik = 352;
        static readonly string[] SistemAdlari = { ".journal", ".journal_info_block" };

        readonly HfsPlus b;
        readonly Kaynak k;
        byte[] harita;                  // 1 = dolu; bu işlemde boşalanlar Bitir'e kadar dolu kalır
        readonly List<Parca> bosalan = new List<Parca>();
        CatalOkuyucu haritaDosyasi;
        long bos, ayrilanPay, rezerve;  // rezerve: bellekte ayrıldı, diske henüz işlenmedi
        uint ipucu;
        long yedekBaslik;               // birim başına göre konum
        bool ozelDegisti;

        /// <summary>Eklenen dosyaların içeriğini diskten geri okuyup SHA-256 ile karşılaştırır.</summary>
        public bool Dogrula;
        public long Dogrulanan { get; private set; }

        public bool Kapali { get; private set; }
        /// <summary>Diske işlenen değişiklik gruplarının sayısı.</summary>
        public int Islem { get; private set; }
        public HfsPlus Birim { get { return b; } }
        public long KullanilabilirBayt { get { return Math.Max(0, bos - ayrilanPay) * b.BlokBoyu; } }

        HfsYazici(HfsPlus b) { this.b = b; k = b.Kaynak; }

        // --- açılış ve denetim ---

        /// <summary>Birimi denetler ve yazmaya açar. Sorun varsa hiçbir şey yazmadan hata verir.</summary>
        public static HfsYazici Ac(HfsPlus b, CancellationToken iptal, Action<string> ilerleme)
        {
            var y = new HfsYazici(b);
            if (b.Kabuklu) throw new DiskHatasi("Eski HFS kabuğu içindeki birime yazma desteklenmiyor.");
            if (b.Bas % y.k.Sektor != 0 || b.BlokBoyu % y.k.Sektor != 0)
                throw new DiskHatasi("Bölüm sektör sınırına hizalı değil; yazma desteklenmiyor.");
            if (KurtarmaKaydi.Bekleyen(KurtarmaKaydi.Kimlik(y.k, b.Bas)).Count > 0)
                throw new DiskHatasi("Bu diskte yarım kalmış bir işlem var. Diski yeniden açın.");
            if (b.BolumBoyu < b.Boyut) throw new DiskHatasi("Birim bölüme sığmıyor (bozuk birim).");
            if (b.GunlukBekliyor)       // yazma açılınca bellekteki günlük katmanı silinir; önceden reddedilir
                throw new DiskHatasi("Diskte tamamlanmamış günlük kaydı var." + MacOneri);
            y.k.YazmayaAc(b.Bas, b.BolumBoyu);
            try
            {
                lock (b.Kilit)
                {
                    // Disk açıldıktan sonra değişmiş veya yerine başkası takılmış olabilir.
                    if (!b.Ham(1024, 512).SequenceEqual(b.SonBaslik))
                        throw new DiskHatasi("Diskin içeriği program dışında değişmiş. Diski yeniden açın.");
                    b.Yukle();
                    y.OnKosullar();
                    // Yedek başlık tek başına yazılamıyorsa dizin büyüyünce kesinleştirme yarıda kalırdı.
                    if (!y.k.SektoruYazilabilir(b.Bas + y.yedekBaslik))
                        throw new DiskHatasi("Bölüm sektör sınırına hizalı değil; yazma desteklenmiyor.");
                    y.Hazirla(iptal, ilerleme);
                }
                return y;
            }
            catch
            {
                y.Kapat();
                throw;
            }
        }

        public void Kapat()
        {
            lock (b.Kilit)
            {
                Kapali = true;
                k.KatmanSil();
                k.YazmayiKapat();
            }
        }

        /// <summary>Hiçbir şey yazmadan yapıyı baştan sona denetler; sorun varsa hata verir.</summary>
        public static void Denetle(HfsPlus b, CancellationToken iptal, Action<string> ilerleme)
        {
            lock (b.Kilit)
            {
                var y = new HfsYazici(b);
                y.OnKosullar();
                y.Hazirla(iptal, ilerleme);
                b.tasma.Buyutucu = b.katalog.Buyutucu = null;
            }
        }

        byte[] Baslik() { return b.Ham(1024, 512); }

        const string MacOneri = " Diski Mac'e takıp Disk İzlencesi'nde İlk Yardım'ı çalıştırın, " +
            "güvenli çıkarın ve yeniden deneyin.";

        void OnKosullar()
        {
            var h = Baslik();
            uint a = Coz.U32(h, BasAttr);
            const string mac = MacOneri;
            if ((a & 1 << 15) != 0 || (a & 1 << 7) != 0) throw new DiskHatasi("Disk yazmaya karşı kilitli.");
            if ((a & 1 << 8) == 0 || (a & 1 << 11) != 0)
                throw new DiskHatasi("Disk Mac'ten düzgün çıkarılmamış." + mac);
            if ((a & 1 << 12) != 0) throw new DiskHatasi("Diskin dosya numaraları tükenmiş; yazma desteklenmiyor.");
            if ((a & 1 << 13) != 0 && !b.GunlukTemiz())
                throw new DiskHatasi("Diskte tamamlanmamış günlük kaydı var." + mac);
            foreach (long konum in new[] { b.BolumBoyu - 1024, b.Boyut - 1024 })
            {
                var y = b.Ham(konum, 512);
                if (!Coz.Imza(y, 0, "H+") && !Coz.Imza(y, 0, "HX")) continue;
                if (Coz.U32(y, 40) != Coz.U32(h, 40) || Coz.U32(y, 44) != Coz.U32(h, 44)) continue;
                yedekBaslik = konum;
                break;
            }
            if (yedekBaslik == 0) throw new DiskHatasi("Diskin yedek başlığı bulunamadı." + mac);
        }

        void Hazirla(CancellationToken iptal, Action<string> ilerleme)
        {
            var h = Baslik();
            HaritaOku();
            var dolu = new byte[harita.Length];
            Action<Parca> isle = p =>
            {
                if ((long)p.Bas + p.Adet > b.ToplamBlok)
                    throw new DiskHatasi("Bir dosya birimin dışını gösteriyor (bozuk disk).");
                for (long i = p.Bas; i < (long)p.Bas + p.Adet; i++)
                {
                    byte m = (byte)(0x80 >> (int)(i & 7));
                    if ((dolu[i >> 3] & m) != 0)
                        throw new DiskHatasi("İki dosya aynı alanı kullanıyor (bozuk disk).");
                    if ((harita[i >> 3] & m) == 0)
                        throw new DiskHatasi("Diskin doluluk haritası tutarsız (bozuk disk).");
                    dolu[i >> 3] |= m;
                }
            };
            long sayac = 0;
            uint enBuyuk = 15;
            Action say = () =>
            {
                iptal.ThrowIfCancellationRequested();
                if (++sayac % 5000 == 0) ilerleme("Disk denetleniyor… " + sayac.ToString("N0") + " kayıt");
            };
            foreach (int o in new[] { CatalHarita, CatalTasma, CatalKatalog, CatalOznitelik, 432 })
                Catal.Oku(h, o).Parcalar.ForEach(isle);
            b.tasma.Denetle(x =>
            {
                say();
                var l = new List<Parca>();
                Catal.ParcaEkle(l, x, 12);
                l.ForEach(isle);
            });
            b.katalog.Denetle(x =>
            {
                say();
                var g = b.katalog.Govde(x);
                int tur = Coz.U16(g, 0);
                if (tur < 1 || tur > 4 || g.Length < (tur == 1 ? 88 : tur == 2 ? 248 : 10))
                    throw new DiskHatasi("Katalogda bilinmeyen kayıt var.");
                if (tur > 2) return;
                enBuyuk = Math.Max(enBuyuk, Coz.U32(g, 8));
                if (tur != 2) return;
                Catal.Oku(g, 88).Parcalar.ForEach(isle);
                Catal.Oku(g, 168).Parcalar.ForEach(isle);
            });
            if (b.ozler != null)
                b.ozler.Denetle(x =>
                {
                    say();
                    OznitelikParcalari(b.ozler.Govde(x)).ForEach(isle);
                });
            if (Coz.U32(h, BasCnid) <= enBuyuk) throw new DiskHatasi("Diskin dosya sayacı tutarsız.");
            // Başlık ve yedek başlık blokları hiçbir koşulda ayrılmasın
            for (long i = 0; i * b.BlokBoyu < 1536; i++) harita[i >> 3] |= (byte)(0x80 >> (int)(i & 7));
            for (long i = (b.Boyut - 1024) / b.BlokBoyu; i < b.ToplamBlok; i++)
                harita[i >> 3] |= (byte)(0x80 >> (int)(i & 7));
            BosSay();
            ayrilanPay = Math.Min(b.ToplamBlok / 100, (32L << 20) / b.BlokBoyu);
            Buyutuculer();
        }

        static List<Parca> OznitelikParcalari(byte[] g)
        {
            uint tur = Coz.U32(g, 0);
            if (tur == 0x20) return Catal.Oku(g, 8).Parcalar;
            var l = new List<Parca>();
            if (tur == 0x30) Catal.ParcaEkle(l, g, 8);
            else if (tur != 0x10) throw new DiskHatasi("Bilinmeyen öznitelik kaydı.");
            return l;
        }

        void HaritaOku()
        {
            var c = Catal.Oku(Baslik(), CatalHarita);
            haritaDosyasi = b.CatalAc(6, 0, c);
            long boy = (b.ToplamBlok + 7) / 8;
            if (c.Boyut < boy) throw new DiskHatasi("Diskin doluluk haritası eksik.");
            harita = new byte[boy];
            for (long i = 0; i < boy; i += 1 << 20)
            {
                var p = haritaDosyasi.Oku(i, (int)Math.Min(1 << 20, boy - i));
                p.CopyTo(harita, i);
            }
        }

        void BosSay()
        {
            bos = 0;
            for (long i = 0; i < b.ToplamBlok; i++)
            {
                if ((i & 7) == 0 && harita[i >> 3] == 0xFF) { i += 7; continue; }
                if ((harita[i >> 3] & 0x80 >> (int)(i & 7)) == 0) bos++;
            }
            ipucu = Coz.U32(Baslik(), BasSonraki);
            if (ipucu >= b.ToplamBlok) ipucu = 0;
        }

        void Buyutuculer()
        {
            b.tasma.Buyutucu = n => Buyut(CatalTasma, 3, n);
            b.katalog.Buyutucu = n => Buyut(CatalKatalog, 4, n);
        }

        // --- işlem ---

        /// <summary>Bekleyen değişiklik varsa kaç sektör.</summary>
        public int Bekleyen { get { return k.KatmanSayisi; } }

        void Bas32(int ofs, uint v)
        {
            var d = new byte[4];
            Yaz.U32(d, 0, v);
            b.HamYaz(1024 + ofs, d);
        }
        uint Bas32(int ofs) { return Coz.U32(b.Ham(1024 + ofs, 4), 0); }

        static uint Zaman(DateTime utc)
        {
            double s = (utc - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            return (uint)Math.Max(0, Math.Min(uint.MaxValue, s));
        }

        /// <summary>Bellekteki değişiklikleri kurtarma kaydıyla birlikte diske işler.</summary>
        public void Bitir() { lock (b.Kilit) BitirIc(); }

        void BitirIc()
        {
            if (Kapali) throw new YazmaKapaliHatasi();
            if (k.KatmanSayisi == 0) return;
            string kayit = null;
            try
            {
                // EskileriDenetle yetmez: önbellek boşaldıysa "eski" içerik de değişmiş diskten okunur ve hep tutar.
                BaslikDenetle(true);
                long bosalanBlok = bosalan.Sum(p => (long)p.Adet);
                Bas32(BasBos, (uint)(bos + bosalanBlok + rezerve));
                Bas32(BasSurum, 0x444B7072);        // "DKpr": son yazan program
                Bas32(BasDegisme, Zaman(DateTime.UtcNow));
                Bas32(BasSonraki, ipucu);
                Bas32(BasSayac, Bas32(BasSayac) + 1);
                if (ozelDegisti) b.HamYaz(yedekBaslik, Baslik());
                var l = k.KatmanAl(BaslikSektoru);
                k.EskileriDenetle(l);
                k.Bosalt();                         // dosya içerikleri kesinleşsin
                kayit = KurtarmaKaydi.Yaz(KurtarmaKaydi.Kimlik(k, b.Bas), l);
                KurtarmaKaydi.Uygula(k, b.Bas, l);
                k.KatmanSil();
                b.SonBaslik = Baslik();
                Islem++;
                foreach (var p in bosalan) Bit(harita, p, false);
                bos += bosalanBlok;
                bosalan.Clear();
                ozelDegisti = false;
            }
            catch (Exception e)
            {
                Kapat();
                throw new YazmaDurduHatasi(e.Message + (kayit == null
                    ? " Son işlem grubu diske yazılmadı."
                    : " Son işlem yarım kaldı; diski yeniden takıp açınca tamamlanacak."));
            }
            try { File.Delete(kayit); } catch (IOException) { }
        }

        long BaslikSektoru { get { return KurtarmaKaydi.BaslikSektoru(k, b.Bas); } }

        readonly System.Diagnostics.Stopwatch sonBakis = System.Diagnostics.Stopwatch.StartNew();   // uykudaki süreyi de sayar

        /// <summary>Uykuda veya çıkarılıp takılınca disk başka yerde kullanılmış olabilir. Son bakıştan bu yana ara
        /// verildiyse diskteki başlık bildiğimiz mi diye bakar; değilse hiçbir şey yazmadan yazmayı kapatır.</summary>
        void BaslikDenetle(bool hemen = false)
        {
            if (!hemen && sonBakis.ElapsedMilliseconds < 500) return;
            string neden = "Diskin içeriği program dışında değişmiş. Diski yeniden açın.";
            try
            {
                var h = k.DisktenOku(BaslikSektoru, k.Sektor);
                if (Coz.Kes(h, (int)(b.Bas + 1024 - BaslikSektoru), 512).SequenceEqual(b.SonBaslik)) neden = null;
            }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi e) { neden = e.Message; }
            if (neden != null)
            {
                Kapat();
                throw new YazmaDurduHatasi(neden);
            }
            sonBakis.Restart();
        }

        /// <summary>Dizin değişikliğini yapar; hata olursa tüm bekleyen grubu geri alır.</summary>
        void Dizinde(Action f)
        {
            if (Kapali) throw new YazmaKapaliHatasi();
            try { f(); }
            catch (Exception e)
            {
                Kapat();
                throw new YazmaDurduHatasi(e.Message + " Son işlem grubu diske yazılmadı.");
            }
        }

        // --- blok ayırma ---

        void Bit(byte[] h, Parca p, bool dolu)
        {
            for (long i = p.Bas; i < (long)p.Bas + p.Adet; i++)
            {
                byte m = (byte)(0x80 >> (int)(i & 7));
                if ((h[i >> 3] & m) != 0 == dolu) throw new DiskHatasi("Doluluk haritası tutarsız.");
                h[i >> 3] ^= m;
            }
        }

        void DiskBit(Parca p, bool dolu)
        {
            const long adim = 1 << 22;          // bir seferde en çok 512 KB harita
            for (long i = p.Bas, son = (long)p.Bas + p.Adet; i < son; )
            {
                long n = Math.Min(son, (i / adim + 1) * adim) - i, bayt = i / 8;
                var d = haritaDosyasi.Oku(bayt, (int)((i + n - 1) / 8 - bayt + 1));
                Bit(d, new Parca { Bas = (uint)(i - bayt * 8), Adet = (uint)n }, dolu);
                haritaDosyasi.Yaz(bayt, d);
                i += n;
            }
        }

        bool Dolu(long i) { return (harita[i >> 3] & 0x80 >> (int)(i & 7)) != 0; }

        IEnumerable<Parca> Bosluklar(long bas, long son)
        {
            long i = bas;
            while (i < son)
            {
                if ((i & 7) == 0 && harita[i >> 3] == 0xFF) { i += 8; continue; }
                if (Dolu(i)) { i++; continue; }
                long j = i;
                while (j < son && ((j & 7) == 0 && j + 8 <= son && harita[j >> 3] == 0 || !Dolu(j)))
                    j += (j & 7) == 0 && j + 8 <= son && harita[j >> 3] == 0 ? 8 : 1;
                yield return new Parca { Bas = (uint)i, Adet = (uint)(j - i) };
                i = j;
            }
        }

        List<Parca> Ayir(long adet, bool tekParca)
        {
            var s = new List<Parca>();
            if (adet == 0) return s;
            var tek = Bosluklar(ipucu, b.ToplamBlok).Concat(Bosluklar(0, ipucu))
                .FirstOrDefault(p => p.Adet >= adet);
            if (tek.Adet > 0) s.Add(new Parca { Bas = tek.Bas, Adet = (uint)adet });
            else if (tekParca) return null;
            else
            {
                foreach (var p in Bosluklar(0, b.ToplamBlok).OrderByDescending(p => p.Adet))
                {
                    uint al = (uint)Math.Min(p.Adet, adet);
                    s.Add(new Parca { Bas = p.Bas, Adet = al });
                    if ((adet -= al) == 0) break;
                }
                if (adet > 0) throw new YerYokHatasi();
                s.Sort((x, y) => x.Bas.CompareTo(y.Bas));
            }
            foreach (var p in s)
            {
                Bit(harita, p, true);
                bos -= p.Adet;
                rezerve += p.Adet;
            }
            ipucu = s[s.Count - 1].Bas + s[s.Count - 1].Adet;
            if (ipucu >= b.ToplamBlok) ipucu = 0;
            return s;
        }

        /// <summary>Bellekte ayrılan blokları diskteki haritaya da işler.</summary>
        void AyirmayiIsle(List<Parca> l)
        {
            foreach (var p in l)
            {
                DiskBit(p, true);
                rezerve -= p.Adet;
            }
        }

        void AyirmayiGeriAl(List<Parca> l)
        {
            foreach (var p in l)
            {
                Bit(harita, p, false);
                bos += p.Adet;
                rezerve -= p.Adet;
            }
        }

        void Bosalt(IEnumerable<Parca> l)
        {
            foreach (var p in l)
            {
                DiskBit(p, false);
                bosalan.Add(p);     // Bitir'den önce yeniden kullanılmaz
            }
        }

        CatalOkuyucu Buyut(int baslikOfs, uint cnid, int dugumBoyu)
        {
            BaslikDenetle(true);        // aşağıda boş bloklar kesinleştirme beklenmeden sıfırlanır
            var h = Baslik();
            var c = Catal.Oku(h, baslikOfs);
            long toplam = c.Parcalar.Sum(p => (long)p.Adet);
            if (toplam != Coz.U32(h, baslikOfs + 12) || c.Boyut != toplam * b.BlokBoyu)
                throw new DiskHatasi("Diskin dizini dolu ve büyütülemiyor.");
            long birimBoy = Math.Max(dugumBoyu, b.BlokBoyu);
            long boy = Math.Min(Math.Max(Coz.U32(h, baslikOfs + 8), 1 << 20), 16 << 20) / birimBoy * birimBoy;
            boy = Math.Max(boy, birimBoy);
            if (c.Parcalar.Count > 0)       // önce son parçanın hemen ardını dene: parçalanmayı önler
                ipucu = (uint)Math.Min(b.ToplamBlok - 1,
                    (long)c.Parcalar[c.Parcalar.Count - 1].Bas + c.Parcalar[c.Parcalar.Count - 1].Adet);
            List<Parca> y = null;
            for (; boy >= birimBoy && y == null; boy = boy / 2 / birimBoy * birimBoy)
                y = Ayir(boy / b.BlokBoyu, true);
            if (y == null) throw new YerYokHatasi();
            AyirmayiIsle(y);
            var p0 = y[0];
            var sifir = new byte[b.BlokBoyu];
            for (uint i = 0; i < p0.Adet; i++)
                k.Yaz(b.Bas + (p0.Bas + i) * b.BlokBoyu, sifir, sifir.Length);
            int n = c.Parcalar.Count;
            if (n > 0 && c.Parcalar[n - 1].Bas + c.Parcalar[n - 1].Adet == p0.Bas)
                c.Parcalar[n - 1] = new Parca { Bas = c.Parcalar[n - 1].Bas, Adet = c.Parcalar[n - 1].Adet + p0.Adet };
            else if (n < 8) c.Parcalar.Add(p0);
            else throw new DiskHatasi("Diskin dizini çok parçalı ve büyütülemiyor.");
            toplam += p0.Adet;
            c.Boyut = toplam * b.BlokBoyu;
            b.HamYaz(1024 + baslikOfs, CatalYap(c.Boyut, c.Parcalar, Coz.U32(h, baslikOfs + 8)));
            ozelDegisti = true;
            return b.CatalAc(cnid, 0, c);
        }

        static byte[] CatalYap(long boyut, List<Parca> l, uint clump)
        {
            var d = new byte[80];
            Yaz.U64(d, 0, (ulong)boyut);
            Yaz.U32(d, 8, clump);
            Yaz.U32(d, 12, (uint)l.Sum(p => (long)p.Adet));
            ParcaYaz(d, 16, l, 0);
            return d;
        }

        static void ParcaYaz(byte[] d, int o, List<Parca> l, int bas)
        {
            for (int i = bas; i < l.Count && i < bas + 8; i++, o += 8)
            {
                Yaz.U32(d, o, l[i].Bas);
                Yaz.U32(d, o + 4, l[i].Adet);
            }
        }

        // --- katalog yardımcıları ---

        internal static byte[] Anahtar(uint ust, string ad)
        {
            var a = new byte[8 + ad.Length * 2];
            Yaz.U16(a, 0, 6 + ad.Length * 2);
            Yaz.U32(a, 2, ust);
            Yaz.U16(a, 6, ad.Length);
            Encoding.BigEndianUnicode.GetBytes(ad, 0, ad.Length, a, 8);
            return a;
        }

        static byte[] TasmaAnahtari(uint cnid, byte tur, uint blok)
        {
            var a = new byte[12];
            Yaz.U16(a, 0, 10);
            a[2] = tur;
            Yaz.U32(a, 4, cnid);
            Yaz.U32(a, 8, blok);
            return a;
        }

        static byte[] BagKaydi(int tur, uint ust, string ad)
        {
            var g = new byte[10 + ad.Length * 2];
            Yaz.U16(g, 0, tur);
            Yaz.U32(g, 4, ust);
            Yaz.U16(g, 8, ad.Length);
            Encoding.BigEndianUnicode.GetBytes(ad, 0, ad.Length, g, 10);
            return g;
        }

        /// <summary>Klasörün kendi katalog kaydı (anahtar + gövde).</summary>
        byte[] KlasorKaydi(uint cnid)
        {
            var bag = b.katalog.Bul(Anahtar(cnid, ""));
            if (bag == null) throw new DiskHatasi("Klasör diskte bulunamadı.");
            var g = b.katalog.Govde(bag);
            if (Coz.U16(g, 0) != 3) throw new DiskHatasi("Klasör diskte bulunamadı.");
            // Bağ kaydındaki ad, katalog anahtarının ad bölümüyle aynı biçimdedir.
            int n = Coz.U16(g, 8) * 2;
            var a = new byte[8 + n];
            Yaz.U16(a, 0, 6 + n);
            Buffer.BlockCopy(g, 4, a, 2, 4);
            Buffer.BlockCopy(g, 8, a, 6, 2 + n);
            var kayit = b.katalog.Bul(a);
            if (kayit == null) throw new DiskHatasi("Klasör diskte bulunamadı.");
            return kayit;
        }

        void KlasorSay(uint cnid, int oge, int klasor)
        {
            var x = KlasorKaydi(cnid);
            int g = 2 + Coz.U16(x, 0);
            uint z = Zaman(DateTime.UtcNow);
            Yaz.U32(x, g + 4, (uint)(Coz.U32(x, g + 4) + oge));
            Yaz.U32(x, g + 16, z);
            Yaz.U32(x, g + 20, z);
            if ((Coz.U16(x, g + 2) & 0x10) != 0)
                Yaz.U32(x, g + 84, (uint)(Coz.U32(x, g + 84) + klasor));
            b.katalog.Degistir(x);
            if (oge != klasor) Bas32(BasDosya, (uint)(Bas32(BasDosya) + oge - klasor));
            if (klasor != 0) Bas32(BasKlasor, (uint)(Bas32(BasKlasor) + klasor));
        }

        uint YeniCnid()
        {
            uint c = Bas32(BasCnid);
            if (c < 16 || c == uint.MaxValue) throw new DiskHatasi("Diskin dosya numaraları tükenmiş.");
            Bas32(BasCnid, c + 1);
            return c;
        }

        byte[] OrtakGovde(int boy, int tur, uint cnid, int kip, DateTime olusma, DateTime degisme)
        {
            var g = new byte[boy];
            Yaz.U16(g, 0, tur);
            Yaz.U32(g, 8, cnid);
            Yaz.U32(g, 12, Zaman(olusma));
            Yaz.U32(g, 16, Zaman(degisme));
            Yaz.U32(g, 20, Zaman(DateTime.UtcNow));
            Yaz.U32(g, 24, Zaman(degisme));
            Yaz.U32(g, 32, 99);         // "bilinmeyen" sahip: Mac'te o anki kullanıcının sayılır
            Yaz.U32(g, 36, 99);
            Yaz.U16(g, 42, kip);
            return g;
        }

        /// <summary>Klasördeki öğeyi Mac'in ad karşılaştırmasıyla arar; yoksa null.</summary>
        public Oge Ara(uint ust, string ad)
        {
            lock (b.Kilit)
            {
                var x = b.katalog.Bul(Anahtar(ust, MacAdi.Hazirla(ad)));
                return x == null ? null : b.KayitCoz(x);
            }
        }

        // --- işlemler ---

        public uint KlasorAc(uint ust, string ad, DateTime? tarih = null)
        {
            lock (b.Kilit) return KlasorAcIc(ust, ad, tarih);
        }

        uint KlasorAcIc(uint ust, string ad, DateTime? tarih)
        {
            ad = MacAdi.Hazirla(ad);
            if (b.katalog.Bul(Anahtar(ust, ad)) != null) throw new DiskHatasi("Bu adda bir öğe zaten var.");
            uint cnid = 0;
            Dizinde(() =>
            {
                cnid = YeniCnid();
                var t = tarih ?? DateTime.UtcNow;
                var g = OrtakGovde(88, 1, cnid, 0x41ED, t, t);     // drwxr-xr-x
                if (b.HarfDuyarli) Yaz.U16(g, 2, 0x10);
                b.katalog.Ekle(BAgaci.KayitYap(Anahtar(ust, ad), g));
                b.katalog.Ekle(BAgaci.KayitYap(Anahtar(cnid, ""), BagKaydi(3, ust, ad)));
                KlasorSay(ust, 1, 1);
            });
            return cnid;
        }

        public void DosyaEkle(uint ust, string ad, Stream s, long boyut, DateTime olusma, DateTime degisme,
            CancellationToken iptal, Action<int> ilerleme)
        {
            DosyaYaz(ust, ad, s, boyut, olusma, degisme, false, iptal, ilerleme);
        }

        /// <summary>Dosya ekler; degistir ise var olanın içeriğini yeniler. İçerik önce boş bloklara
        /// yazılır, eski içerik ancak yenisi tamamlanınca bırakılır. İçerik yazılırken birim kilitlenmez.</summary>
        public void DosyaYaz(uint ust, string ad, Stream s, long boyut, DateTime olusma, DateTime degisme,
            bool degistir, CancellationToken iptal, Action<int> ilerleme)
        {
            ad = MacAdi.Hazirla(ad);
            List<Parca> l = null;
            lock (b.Kilit)
            {
                if (Kapali) throw new YazmaKapaliHatasi();
                BaslikDenetle();
                Degisecek(ust, ad, degistir);
                long blok = (boyut + b.BlokBoyu - 1) / b.BlokBoyu;
                if (blok > bos - ayrilanPay) throw new YerYokHatasi();
                Dizinde(() => l = Ayir(blok, false));
            }
            byte[] eski;
            try
            {
                IcerikYaz(s, boyut, l, iptal, ilerleme);
                Monitor.Enter(b.Kilit);
                try
                {
                    if (Kapali) throw new YazmaKapaliHatasi();
                    eski = Degisecek(ust, ad, degistir);
                }
                catch
                {
                    Monitor.Exit(b.Kilit);
                    throw;
                }
            }
            catch (Exception e)
            {
                lock (b.Kilit)
                    if (!Kapali) Dizinde(() => AyirmayiGeriAl(l));
                    else if (!(e is YazmaDurduHatasi || e is DiskAyrildiHatasi || e is OperationCanceledException))
                        throw new YazmaKapaliHatasi();      // içerik yazılırken kapatıldı
                throw;
            }
            try
            {
                Dizinde(() =>
                {
                    AyirmayiIsle(l);
                    if (eski != null) Yenile(eski, boyut, l, degisme);
                    else
                    {
                        uint cnid = YeniCnid();
                        var g = OrtakGovde(248, 2, cnid, 0x81A4, olusma, degisme);      // -rw-r--r--
                        Yaz.U16(g, 2, 2);
                        CatalYap(boyut, l, 0).CopyTo(g, 88);
                        b.katalog.Ekle(BAgaci.KayitYap(Anahtar(ust, ad), g));
                        b.katalog.Ekle(BAgaci.KayitYap(Anahtar(cnid, ""), BagKaydi(4, ust, ad)));
                        TasmaEkle(cnid, l);
                    }
                    KlasorSay(ust, eski == null ? 1 : 0, 0);
                });
            }
            finally { Monitor.Exit(b.Kilit); }
        }

        /// <summary>Yazılacak adın bugünkü kaydı (yoksa null). Yazılamıyorsa hata verir.</summary>
        byte[] Degisecek(uint ust, string ad, bool degistir)
        {
            var x = b.katalog.Bul(Anahtar(ust, ad));
            if (x == null) return null;
            if (!degistir) throw new DiskHatasi("Bu adda bir öğe zaten var.");
            var o = b.KayitCoz(x);
            string neden = Engel(o);
            if (o.Klasor || neden != null) throw new DiskHatasi("Dosya değiştirilemez: " + (neden ?? "klasör") + ".");
            if (b.OkunuyorMu(o.Cnid)) throw new DiskHatasi("Dosya şu anda kullanılıyor.");
            return x;
        }

        void Yenile(byte[] kayit, long boyut, List<Parca> l, DateTime degisme)
        {
            var o = b.KayitCoz(kayit);
            bool sikisik = (o.Bayrak & 0x20) != 0;      // sıkıştırılmış dosya düz dosyaya döner
            IcerikBosalt(o, sikisik);
            if (sikisik) OznitelikSil(o.Cnid, "com.apple.decmpfs");
            int g = 2 + Coz.U16(kayit, 0);
            if (sikisik)
            {
                kayit[g + 41] &= 0xDF;
                Array.Clear(kayit, g + 168, 80);
            }
            CatalYap(boyut, l, 0).CopyTo(kayit, g + 88);
            Yaz.U32(kayit, g + 16, Zaman(degisme));
            Yaz.U32(kayit, g + 20, Zaman(DateTime.UtcNow));
            b.katalog.Degistir(kayit);
            TasmaEkle(o.Cnid, l);
        }

        void TasmaEkle(uint cnid, List<Parca> l)
        {
            uint sira = 0;
            for (int i = 0; i < l.Count; i++)
            {
                if (i >= 8 && i % 8 == 0)
                {
                    var t = new byte[64];
                    ParcaYaz(t, 0, l, i);
                    b.tasma.Ekle(BAgaci.KayitYap(TasmaAnahtari(cnid, 0, sira), t));
                }
                sira += l[i].Adet;
            }
        }

        /// <summary>Dosyanın veri (ve istenirse kaynak) çatalının bloklarını bırakır.</summary>
        void IcerikBosalt(Oge o, bool kaynakDa)
        {
            Bosalt(o.Veri.Parcalar);
            if (kaynakDa) Bosalt(o.KaynakCatali.Parcalar);
            foreach (var x in b.tasma.Ara(o.Cnid, 0).TakeWhile(x => x.Hi == o.Cnid).ToList())
            {
                if (x.Lo >> 32 != 0 && !kaynakDa) continue;
                var l = new List<Parca>();
                Catal.ParcaEkle(l, x.B, x.Govde);
                Bosalt(l);
                b.tasma.Sil(Coz.Kes(x.B, x.Anahtar - 2, 12));
            }
        }

        /// <summary>Dosyanın özniteliklerini siler; ad verilirse yalnızca onu.</summary>
        void OznitelikSil(uint cnid, string ad)
        {
            if (b.ozler == null) return;
            foreach (var x in b.ozler.Ara(cnid, 0).TakeWhile(x => x.Hi == cnid).ToList())
            {
                if (ad != null && Encoding.BigEndianUnicode.GetString(x.B, x.Anahtar + 12,
                    Coz.U16(x.B, x.Anahtar + 10) * 2) != ad) continue;
                Bosalt(OznitelikParcalari(Coz.Kes(x.B, x.Govde, x.Son - x.Govde)));
                b.ozler.Sil(Coz.Kes(x.B, x.Anahtar - 2, x.Son - x.Anahtar + 2));
            }
        }

        public void ZamanAyarla(Oge o, DateTime? olusma, DateTime? degisme)
        {
            lock (b.Kilit)
            {
                if (Engel(o) != null) throw new DiskHatasi("Dosya değiştirilemez: " + Engel(o) + ".");
                var x = b.katalog.Bul(Anahtar(o.Ust, o.HamAd));
                if (x == null) throw new DiskHatasi("Öğe diskte bulunamadı.");
                int g = 2 + Coz.U16(x, 0);
                if (olusma != null) Yaz.U32(x, g + 12, Zaman(olusma.Value));
                if (degisme != null) Yaz.U32(x, g + 16, Zaman(degisme.Value));
                Dizinde(() => b.katalog.Degistir(x));
            }
        }

        void IcerikYaz(Stream s, long boyut, List<Parca> l, CancellationToken iptal, Action<int> ilerleme)
        {
            using (var h = Dogrula ? SHA256.Create() : null)
            {
                IcerikYaz(s, boyut, l, h, iptal, ilerleme);
                if (h == null) return;
                h.TransformFinalBlock(new byte[0], 0, 0);
                k.Bosalt();
                GeriOku(boyut, l, h.Hash, iptal);
            }
        }

        void GeriOku(long boyut, List<Parca> l, byte[] beklenen, CancellationToken iptal)
        {
            using (var h = SHA256.Create())
            {
                long kalan = boyut;
                foreach (var p in l)
                    for (long i = 0, yer = p.Adet * b.BlokBoyu; i < yer && kalan > 0; )
                    {
                        iptal.ThrowIfCancellationRequested();
                        var t = k.DisktenOku(b.Bas + p.Bas * b.BlokBoyu + i, (int)Math.Min(Math.Max(1 << 20, b.BlokBoyu), yer - i));
                        int al = (int)Math.Min(t.Length, kalan);
                        h.TransformBlock(t, 0, al, null, 0);
                        i += t.Length;
                        kalan -= al;
                    }
                h.TransformFinalBlock(new byte[0], 0, 0);
                if (!h.Hash.SequenceEqual(beklenen))
                    throw new DiskHatasi("Kopya doğrulanamadı: Mac diskinden geri okunan içerik farklı.");
            }
            Dogrulanan++;
        }

        void IcerikYaz(Stream s, long boyut, List<Parca> l, HashAlgorithm h, CancellationToken iptal, Action<int> ilerleme)
        {
            var t = new byte[Math.Max(1 << 20, b.BlokBoyu)];
            long kalan = boyut;
            foreach (var p in l)
            {
                long konum = b.Bas + p.Bas * b.BlokBoyu, yer = p.Adet * b.BlokBoyu;
                while (yer > 0 && kalan > 0)
                {
                    iptal.ThrowIfCancellationRequested();
                    int al = (int)Math.Min(Math.Min(t.Length, yer), kalan), n = 0, r;
                    while (n < al && (r = s.Read(t, n, al - n)) > 0) n += r;
                    if (n < al) throw new IOException("Dosya okunurken kısaldı.");
                    if (h != null) h.TransformBlock(t, 0, al, null, 0);
                    int dolgu = (int)((al + b.BlokBoyu - 1) / b.BlokBoyu * b.BlokBoyu);
                    Array.Clear(t, al, dolgu - al);
                    if (Kapali) throw new YazmaKapaliHatasi();
                    if (sonBakis.ElapsedMilliseconds >= 500)
                        lock (b.Kilit)
                        {
                            if (Kapali) throw new YazmaKapaliHatasi();
                            BaslikDenetle();
                        }
                    k.Yaz(konum, t, dolgu);
                    konum += dolgu;
                    yer -= dolgu;
                    kalan -= al;
                    ilerleme(al);
                }
            }
            if (kalan > 0) throw new DiskHatasi("Dosya için yeterli alan ayrılamadı.");
        }

        /// <summary>Öğe değiştirilebilir mi? Değilse nedenini döndürür.</summary>
        public string Engel(Oge o) { return EngelBul(b, o); }

        internal static string EngelBul(HfsPlus b, Oge o)
        {
            if (o.Bag || (o.KayitBayrak & 0x20) != 0) return "sabit bağ (Time Machine veya bağlı dosya)";
            if ((o.Bayrak & 0x06) != 0 || (o.YoneticiBayrak & 0x06) != 0 || !o.Klasor && (o.KayitBayrak & 1) != 0)
                return "Mac'te kilitlenmiş";
            if (o.Ust == HfsPlus.Kok && (SistemAdlari.Contains(o.HamAd) || o.HamAd == "Backups.backupdb"
                || b.OzelMi(o.HamAd))) return "Mac sistem öğesi";
            return null;
        }

        public void YenidenAdlandir(Oge o, string yeni) { Tasi(o, o.Ust, yeni); }

        /// <summary>Öğeyi başka klasöre ve/veya ada taşır; içerik yerinde kalır.</summary>
        public void Tasi(Oge o, uint yeniUst, string yeni) { Tasi(o, yeniUst, yeni, null); }

        /// <summary>"yerine" verilirse o dosya, taşımayla aynı işlemde silinir: ya ikisi de olur ya hiçbiri.</summary>
        public void Tasi(Oge o, uint yeniUst, string yeni, Oge yerine) { lock (b.Kilit) TasiIc(o, yeniUst, yeni, yerine); }

        void TasiIc(Oge o, uint yeniUst, string yeni, Oge yerine)
        {
            string neden = Engel(o);
            if (neden != null) throw new DiskHatasi("Yeniden adlandırılamaz: " + neden + ".");
            yeni = MacAdi.Hazirla(yeni);
            if (yeni == o.HamAd && yeniUst == o.Ust) return;
            byte[] eskiA = Anahtar(o.Ust, o.HamAd), yeniA = Anahtar(yeniUst, yeni);
            var kayit = b.katalog.Bul(eskiA);
            if (kayit == null || Coz.U32(b.katalog.Govde(kayit), 8) != o.Cnid)
                throw new DiskHatasi("Öğe diskte bulunamadı.");
            var var_ = b.katalog.Bul(yeniA);
            if (var_ != null && Coz.U32(b.katalog.Govde(var_), 8) != o.Cnid
                && (yerine == null || Coz.U32(b.katalog.Govde(var_), 8) != yerine.Cnid))
                throw new DiskHatasi("Bu adda bir öğe zaten var.");
            if (yerine != null && (yerine.Klasor || o.Klasor || yerine.Cnid == o.Cnid))
                throw new DiskHatasi("Bu adda bir öğe zaten var.");
            var silinecek = yerine == null ? null : Silinebilir(yerine);
            int kat = 0;
            for (uint c = yeniUst; o.Klasor && c != HfsPlus.Kok; c = Coz.U32(KlasorKaydi(c), 2))
                if (c == o.Cnid || ++kat > 1000) throw new DiskHatasi("Klasör kendi içine taşınamaz.");
            Dizinde(() =>
            {
                if (silinecek != null) KaydiSil(silinecek);
                var g = b.katalog.Govde(kayit);
                Yaz.U32(g, 20, Zaman(DateTime.UtcNow));
                b.katalog.Sil(eskiA);
                b.katalog.Ekle(BAgaci.KayitYap(yeniA, g));
                var bagA = Anahtar(o.Cnid, "");
                if (b.katalog.Bul(bagA) != null) b.katalog.Sil(bagA);
                b.katalog.Ekle(BAgaci.KayitYap(bagA, BagKaydi(o.Klasor ? 3 : 4, yeniUst, yeni)));
                int k = o.Klasor ? 1 : 0;
                if (yeniUst == o.Ust) KlasorSay(o.Ust, 0, 0);
                else
                {
                    KlasorSay(o.Ust, -1, -k);
                    KlasorSay(yeniUst, 1, k);
                }
            });
        }

        /// <summary>Silmeden önce tüm alt öğeleri denetler ve sayar.</summary>
        public long SilmeyiDenetle(Oge o, CancellationToken iptal, int kat = 0)
        {
            lock (b.Kilit) return SilmeyiDenetleIc(o, iptal, kat);
        }

        long SilmeyiDenetleIc(Oge o, CancellationToken iptal, int kat)
        {
            iptal.ThrowIfCancellationRequested();
            string neden = Engel(o);
            if (neden != null) throw new DiskHatasi("\"" + o.Ad + "\" silinemez: " + neden + ".");
            if (kat > 500) throw new DiskHatasi("Klasörler çok derin.");
            long n = 1;
            if (o.Klasor) foreach (var x in b.HamListele(o.Cnid)) n += SilmeyiDenetle(x, iptal, kat + 1);
            return n;
        }

        /// <summary>Öğeyi kalıcı olarak siler. Uzun işlerde ara ara Bitir() çağırır.</summary>
        public void Sil(Oge o, CancellationToken iptal, Action silindi)
        {
            lock (b.Kilit) SilIc(o, iptal, silindi);
        }

        void SilIc(Oge o, CancellationToken iptal, Action silindi)
        {
            if (o.Klasor)
                foreach (var x in b.HamListele(o.Cnid).ToList())
                {
                    iptal.ThrowIfCancellationRequested();
                    Sil(x, iptal, silindi);
                }
            var simdi = Silinebilir(o);
            Dizinde(() => KaydiSil(simdi));
            silindi();
            if (Bekleyen > 8192) Bitir();
        }

        /// <summary>Öğenin diskteki bugünkü kaydı; silinemiyorsa hiçbir şeyi değiştirmeden hata verir.</summary>
        Oge Silinebilir(Oge o)
        {
            var kayit = b.katalog.Bul(Anahtar(o.Ust, o.HamAd));
            if (kayit == null) throw new DiskHatasi("Öğe diskte bulunamadı.");
            var simdi = b.KayitCoz(kayit);
            if (simdi.Cnid != o.Cnid || simdi.Klasor != o.Klasor || Engel(simdi) != null)
                throw new DiskHatasi("Öğe diskte değişmiş.");
            if (b.OkunuyorMu(o.Cnid)) throw new DiskHatasi("Dosya şu anda kullanılıyor.");
            return simdi;
        }

        void KaydiSil(Oge o)
        {
            if (o.Klasor && b.HamListele(o.Cnid).Any()) throw new DiskHatasi("Klasör boş değil.");
            b.katalog.Sil(Anahtar(o.Ust, o.HamAd));
            var bagA = Anahtar(o.Cnid, "");
            if (b.katalog.Bul(bagA) != null) b.katalog.Sil(bagA);
            if (!o.Klasor) IcerikBosalt(o, true);
            OznitelikSil(o.Cnid, null);
            KlasorSay(o.Ust, -1, o.Klasor ? -1 : 0);
        }
    }

    /// <summary>Windows'taki dosya ve klasörleri Mac diskine kopyalar.</summary>
    public class MacaKopyalayici
    {
        const int GrupDosya = 256;
        const long GrupBayt = 256L << 20;

        readonly HfsYazici y;
        readonly CancellationToken iptal;
        readonly Action<string> ilerleme;
        long grupDosya, grupBayt, grupKlasor;
        int grupIslem;          // gruba son ekleme yapıldığında y.Islem
        DateTime grupBasi = DateTime.UtcNow;
        readonly bool dogrula;
        public readonly Sonuc Sonuc = new Sonuc();

        public MacaKopyalayici(HfsYazici y, CancellationToken iptal, Action<string> ilerleme, bool dogrula = false)
        {
            this.y = y;
            this.dogrula = dogrula;
            this.iptal = iptal;
            this.ilerleme = ilerleme ?? (x => { });
        }

        static bool Baglanti(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        public long BoyutHesapla(IEnumerable<string> yollar)
        {
            long t = 0;
            foreach (var yol in yollar)
            {
                iptal.ThrowIfCancellationRequested();
                try
                {
                    if (!Directory.Exists(yol)) { t += new FileInfo(yol).Length; continue; }
                    if (!Baglanti(new DirectoryInfo(yol))) t += BoyutHesapla(Directory.GetFileSystemEntries(yol));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return t;
        }

        public void Kopyala(IEnumerable<string> yollar, uint hedef)
        {
            y.Dogrula = dogrula;
            try { KopyalaIc(yollar, hedef); }
            finally { y.Dogrula = false; }
        }

        void KopyalaIc(IEnumerable<string> yollar, uint hedef)
        {
            try
            {
                Grup(yollar.Select(Kopyalayici.UzunYol), hedef, "");
                GrubuBitir();
            }
            catch (OperationCanceledException)
            {
                try { GrubuBitir(); }       // tamamlanan dosyalar kalsın
                catch (YazmaDurduHatasi) { GrubuDus(); throw; }
                throw;
            }
            catch (YazmaDurduHatasi) { GrubuDus(); throw; }
            catch (DiskAyrildiHatasi) { GrubuDus(); throw; }
        }

        /// <summary>Diske inmemiş son grup özette sayılmaz. Yazmayı kapatan (uyku) grubu önce işlediyse sayılır.</summary>
        void GrubuDus()
        {
            if (y.Islem > grupIslem) return;
            Sonuc.Dosya -= grupDosya;
            Sonuc.Dogrulanan = Math.Min(Sonuc.Dogrulanan, Sonuc.Dosya);
            Sonuc.Klasor -= grupKlasor;
            Sonuc.Bayt -= grupBayt;
        }

        void GrubuBitir()
        {
            y.Bitir();
            grupDosya = grupBayt = grupKlasor = 0;
            grupBasi = DateTime.UtcNow;
        }

        void Grup(IEnumerable<string> yollar, uint hedef, string ust)
        {
            foreach (var yol in yollar)
            {
                iptal.ThrowIfCancellationRequested();
                string goster = ust + "/" + Path.GetFileName(yol);
                try
                {
                    if (Directory.Exists(yol)) KlasorEkle(new DirectoryInfo(yol), hedef, goster);
                    else DosyaEkle(new FileInfo(yol), hedef, goster);
                    grupIslem = y.Islem;
                }
                catch (OperationCanceledException) { throw; }
                catch (YazmaDurduHatasi) { throw; }
                catch (DiskAyrildiHatasi) { throw; }
                catch (Exception e)
                {
                    Sonuc.Hatalar.Add(new KeyValuePair<string, string>(goster, e.Message));
                }
                if (grupDosya + grupKlasor >= GrupDosya || grupBayt >= GrupBayt || y.Bekleyen > 8192
                    || (DateTime.UtcNow - grupBasi).TotalSeconds > 10) GrubuBitir();
            }
        }

        string BosAd(uint hedef, string ad)
        {
            string uz = Path.GetExtension(ad), kok = ad.Substring(0, ad.Length - uz.Length);
            for (int n = 2; ; n++)
            {
                string aday = kok + " (" + n + ")" + uz;
                if (y.Ara(hedef, aday) == null) return aday;
            }
        }

        void KlasorEkle(DirectoryInfo d, uint hedef, string goster)
        {
            if (Baglanti(d))
            {
                Sonuc.Atlanan.Add(new KeyValuePair<string, string>(goster, "klasör bağlantısı"));
                return;
            }
            string ad = d.Name;
            var var_ = y.Ara(hedef, ad);
            uint cnid;
            if (var_ != null && var_.Klasor && y.Engel(var_) == null) cnid = var_.Cnid;
            else
            {
                if (var_ != null) ad = BosAd(hedef, ad);
                cnid = y.KlasorAc(hedef, ad, d.LastWriteTimeUtc);
                Sonuc.Klasor++;
                grupKlasor++;
            }
            Grup(Directory.GetFileSystemEntries(d.FullName), cnid, goster);
        }

        void DosyaEkle(FileInfo f, uint hedef, string goster)
        {
            if (Baglanti(f) && (f.Attributes & FileAttributes.Offline) == 0 && f.Length == 0)
            {
                Sonuc.Atlanan.Add(new KeyValuePair<string, string>(goster, "dosya bağlantısı"));
                return;
            }
            string ad = f.Name;
            ilerleme(goster);
            var var_ = y.Ara(hedef, ad);
            if (var_ != null)
            {
                if (!var_.Klasor && var_.Boyut == f.Length && var_.Degisme != null
                    && Math.Abs((var_.Degisme.Value - f.LastWriteTimeUtc).TotalSeconds) <= 2)
                {
                    Sonuc.Ayni++;
                    return;
                }
                ad = BosAd(hedef, ad);
            }
            long yazilan = 0, onceki = y.Dogrulanan;
            try
            {
                using (var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                    y.DosyaEkle(hedef, ad, s, s.Length, f.CreationTimeUtc, f.LastWriteTimeUtc, iptal, n =>
                    {
                        yazilan += n;
                        Sonuc.Bayt += n;
                        ilerleme(goster);
                    });
            }
            catch
            {
                Sonuc.Bayt -= yazilan;
                throw;
            }
            Sonuc.Dosya++;
            Sonuc.Dogrulanan += y.Dogrulanan - onceki;
            grupDosya++;
            grupBayt += yazilan;
        }
    }
}
