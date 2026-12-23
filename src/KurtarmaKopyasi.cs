// Bozulan bir diskin bütününü veya bir bölümünü imaj dosyasına alır. Kaynak yalnızca okunur.
// Önce okunabilen her yer alınır, okunamayanlar sona bırakılıp küçük parçalarla yeniden denenir. Durum, imajın
// yanındaki ".map" dosyasında tutulur; kopya istenildiği anda durdurulup sonra sürdürülebilir.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MacWinDiskBridge
{
    public class KurtarmaKopyasi : IDisposable
    {
        const int Buyuk = 1 << 20, Orta = 64 << 10;
        const int EnCokAtlama = 64;                 // MB
        const string Baslik = "Mac+Win Disk Bridge rescue map 1";

        /// <summary>Henüz alınmamış yer. Duzey: 0 denenmedi, 1 büyük, 2 orta parçayla okunamadı, 3 sektör sektör okunamadı,
        /// 4 bir kez daha denenecek sektör (okunurken disk koptu veya kullanıcı yeniden denemek istedi).</summary>
        struct Aralik
        {
            public long Bas, Boy;
            public int Duzey;
        }

        readonly Kaynak k;
        readonly long bas;
        readonly string yol;
        readonly CancellationToken iptal;
        readonly int sektor;
        List<Aralik> eksik = new List<Aralik>();
        FileStream f;
        readonly Stopwatch sonKayit = Stopwatch.StartNew();

        public long Boyut { get; private set; }
        public bool Surdurulen { get; private set; }
        public long Kalan { get { return eksik.Sum(x => x.Boy); } }
        /// <summary>Şimdiye kadar okunan bayt; gösterge içindir.</summary>
        public long Alinan { get; private set; }
        /// <summary>Sektör sektör denendiği hâlde okunamayan bayt sayısı.</summary>
        public long Okunamayan { get { return eksik.Where(x => x.Duzey == 3).Sum(x => x.Boy); } }
        public string Sha256 { get; private set; }
        public Action<KurtarmaKopyasi, string> Ilerleme = (x, m) => { };
        public string Harita { get { return yol + ".map"; } }

        [DllImport("kernel32", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle t, uint kod, IntPtr a, int b, IntPtr c, int d, out int n, IntPtr o);

        /// <summary>bas ve boyut kaynağın kopyalanacak bölümüdür. kaynakDisk fiziksel disk numarası, imajsa -1.</summary>
        public KurtarmaKopyasi(Kaynak k, int kaynakDisk, long bas, long boyut, string yol, CancellationToken iptal)
        {
            this.k = k;
            this.bas = bas;
            this.iptal = iptal;
            sektor = k.Sektor;
            Boyut = boyut;
            string klasor = Path.GetDirectoryName(Path.GetFullPath(yol));
            HedefYeri.Denetle(klasor, kaynakDisk);
            this.yol = Kopyalayici.UzunYol(yol);
            if (bas < 0 || boyut <= 0 || bas > k.Boyut - boyut || bas % sektor != 0) throw new DiskHatasi("Kopyalanacak bölüm geçersiz.");
            if (File.Exists(this.yol))
            {
                if (!File.Exists(Harita)) throw new DiskHatasi("Bu adda bir dosya zaten var. Başka bir ad seçin.");
                HaritaOku();
                f = new FileStream(this.yol, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                try
                {
                    if (f.Length != boyut) throw BaskaKopya();
                    AyniMiBak();
                }
                catch { f.Dispose(); throw; }
                Surdurulen = true;
                Alinan = Boyut - Kalan;
                return;
            }
            if (File.Exists(Harita)) throw new DiskHatasi("Bu adda bir dosya zaten var. Başka bir ad seçin.");
            if (boyut > HedefYeri.BosYer(klasor))
                throw new DiskHatasi(Dil.C("Hedefte yeterli yer yok. Gereken: {0}, boş: {1}.", Bicim.Boyut(boyut), Bicim.Boyut(HedefYeri.BosYer(klasor))));
            f = new FileStream(this.yol, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
            try
            {
                int n;
                DeviceIoControl(f.SafeFileHandle, 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out n, IntPtr.Zero);  // seyrek dosya; olmazsa da çalışır
                f.SetLength(boyut);
                eksik.Add(new Aralik { Boy = boyut });
                HaritaYaz();
            }
            catch (Exception e)
            {
                f.Dispose();
                File.Delete(this.yol);
                if (e is IOException) throw new DiskHatasi(Dil.C("Hedefe {0} boyunda dosya konamıyor (FAT32'de sınır 4 GB'tır).", Bicim.Boyut(boyut)));
                throw;
            }
        }

        static DiskHatasi BaskaKopya() { return new DiskHatasi("Bu dosya başka bir diskin veya bölümün kopyası. Başka bir ad seçin."); }

        string Tanim()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}", bas, Boyut, sektor, k.Kimlik.Replace('\n', ' ').Replace('\r', ' '));
        }

        void HaritaOku()
        {
            var l = File.ReadAllLines(Harita);
            if (l.Length < 2 || l[0] != Baslik || l[1] != Tanim()) throw BaskaKopya();
            long onceki = 0;
            foreach (string s in l.Skip(2))
            {
                var p = s.Split(' ');
                var a = new Aralik();
                if (p.Length != 3 || !long.TryParse(p[0], out a.Bas) || !long.TryParse(p[1], out a.Boy) || !int.TryParse(p[2], out a.Duzey)
                    || a.Bas < onceki || a.Boy <= 0 || a.Bas > Boyut - a.Boy || a.Duzey < 0 || a.Duzey > 4 || a.Bas % sektor != 0)
                    throw new DiskHatasi("Kopyanın hata haritası bozuk. Yeni bir kopya başlatın.");
                onceki = a.Bas + a.Boy;
                eksik.Add(a);
            }
        }

        /// <summary>Şimdiye kadar alınan imaj; alınmamış yerleri sıfırdır.</summary>
        sealed class Alinmis : Kaynak
        {
            readonly FileStream f;
            public Alinmis(FileStream f, long boyut, int sektor) { this.f = f; Boyut = boyut; Sektor = sektor; Ad = ""; }

            protected override int HamOku(long konum, byte[] tampon, int uzunluk)
            {
                f.Position = konum;
                int n = 0;
                for (int x; n < uzunluk && (x = f.Read(tampon, n, uzunluk - n)) > 0; ) n += x;
                return n;
            }

            protected override void HamYazmayaAc(long bas, long boyut) { throw new NotSupportedException(); }
            protected override void HamYazmayiKapat() { }
            protected override void HamYaz(long konum, byte[] b, int uzunluk) { throw new NotSupportedException(); }
            protected override void HamBosalt() { }
            public override void Dispose() { }
        }

        /// <summary>Kopya başladıktan sonra disk değiştiyse sürdürülmez: imajda eski ve yeni içerik karışırdı. Bölüm tabloları, birim
        /// başlıkları ve kopyalanmış yerlerden örnekler karşılaştırılır; artık okunamayan yer fark sayılmaz.</summary>
        void AyniMiBak()
        {
            int adim = Math.Max(4096, sektor);
            const int Ornek = 64;
            var yerler = new SortedSet<long>();
            Action<long, long> ekle = (o, boy) =>
            {
                for (long i = Math.Max(0, o) / adim * adim; i < o + boy && i < Boyut; i += adim) yerler.Add(i);
            };
            ekle(0, 64 << 10);
            ekle(Boyut - (64 << 10), 64 << 10);
            // Bölümler diskten değil imajdan bulunur: diski koparan yere burada yeniden dokunulmamalıdır.
            var imaj = new Alinmis(f, Boyut, sektor);
            try
            {
                foreach (var b in Bolum.Bul(imaj).Where(x => x.Okunabilir))
                {
                    ekle(b.Bas, 8192);
                    ekle(b.Bas + b.Boyut - 4096, 4096);
                    if (b.Tur != "APFS") continue;
                    // APFS her değişiklikte bu halkaya yeni bir kayıt yazar; ilk bloktaki kopya eski kalabilir.
                    var n = imaj.DisktenOku(b.Bas, 4096);
                    long blok = Coz.K32(n, 36), adet = Coz.K32(n, 104) & 0x7FFFFFFF, halka = (long)(Coz.K64(n, 112) & 0xFFFFFFFFFF);
                    if (blok >= 4096 && blok <= 65536) ekle(b.Bas + halka * blok, Math.Min(1 << 20, adet * blok));
                }
            }
            catch (DiskHatasi) { }
            long alinan = Boyut - Kalan, once = 0, son = 0;             // kopyalanmış yerlere eşit aralıkla dağılan örnekler
            foreach (var a in eksik.Concat(new[] { new Aralik { Bas = Boyut } }))
            {
                for (int i = 0; i < Ornek; i++)
                {
                    long o = alinan / Ornek * i;
                    if (o >= once && o < once + a.Bas - son) ekle(son + o - once, 1);
                }
                once += a.Bas - son;
                son = a.Bas + a.Boy;
            }
            var eski = new byte[adim];
            int e = 0;
            foreach (long o in yerler)
            {
                iptal.ThrowIfCancellationRequested();
                int boy = (int)Math.Min(adim, Boyut - o);
                while (e < eksik.Count && eksik[e].Bas + eksik[e].Boy <= o) e++;
                if (e < eksik.Count && eksik[e].Bas < o + boy) continue;         // bu yer kopyada yok
                byte[] yeni;
                try { yeni = k.DisktenOku(bas + o, boy); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { continue; }
                f.Position = o;
                for (int n = 0, x; n < boy; n += x)
                    if ((x = f.Read(eski, n, boy - n)) <= 0) throw new DiskHatasi("İmaj dosyası geri okunamadı.");
                for (int i = 0; i < boy; i++)
                    if (eski[i] != yeni[i])
                        throw new DiskHatasi("Disk, bu kopya başladıktan sonra değişmiş. Eski ve yeni içerik karışmasın diye sürdürülmedi; başka bir ad seçip yeni bir kopya başlatın.");
            }
        }

        /// <summary>Önce imaj diske iner: harita, dosyada olmayan bir şeyi alınmış göstermemelidir.</summary>
        void HaritaYaz()
        {
            f.Flush(true);
            string yeni = Harita + ".new";
            using (var y = new FileStream(yeni, FileMode.Create, FileAccess.Write))
            using (var w = new StreamWriter(y))
            {
                w.WriteLine(Baslik);
                w.WriteLine(Tanim());
                foreach (var a in eksik) w.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}", a.Bas, a.Boy, a.Duzey));
                w.Flush();
                y.Flush(true);
            }
            if (File.Exists(Harita)) File.Replace(yeni, Harita, null); else File.Move(yeni, Harita);
            sonKayit.Restart();
        }

        /// <summary>Kopyayı bitirir veya kaldığı yerden sürdürür. İptalde ve disk çıkınca durum saklanır.</summary>
        public void Calistir()
        {
            // Özet dosyası varsa kopya daha önce bitmiştir: kullanıcı okunamayan yerleri yeniden denemek istiyor.
            if (File.Exists(yol + ".sha256"))
            {
                eksik = eksik.Select(x => new Aralik { Bas = x.Bas, Boy = x.Boy, Duzey = x.Duzey == 3 ? 4 : x.Duzey }).ToList();
                HaritaYaz();
                File.Delete(yol + ".sha256");
            }
            try
            {
                Gecis(0, Buyuk, true, "Disk kopyalanıyor…");
                Gecis(0, Buyuk, false, "Atlanan yerler okunuyor…");
                Gecis(1, Orta, false, "Okunamayan yerler yeniden deneniyor…");
                Gecis(2, sektor, false, "Okunamayan yerler yeniden deneniyor…");
                Gecis(4, sektor, false, "Okunamayan yerler yeniden deneniyor…");
            }
            finally { HaritaYaz(); }
            Ozetle();
        }

        void Gecis(int duzey, int adim, bool atla, string metin)
        {
            var sira = eksik.Where(x => x.Duzey == duzey).ToList();
            foreach (var a in sira)
            {
                var kalan = new List<Aralik>();             // bu aralıktan geriye kalanlar
                long o = a.Bas, son = a.Bas + a.Boy;
                int atlama = 1;
                Action isle = () => Degistir(a, kalan, o, son);
                try
                {
                    while (o < son)
                    {
                        iptal.ThrowIfCancellationRequested();
                        int al = (int)Math.Min(son - o, adim - o % adim);
                        bool okundu;
                        try { okundu = Parca(o, al); }
                        catch (DiskAyrildiHatasi)
                        {
                            // Diski koparan yer burası olabilir. Bir düzey ilerler ki sürdürünce yine buradan başlanmasın.
                            Birlestir(kalan, new Aralik { Bas = o, Boy = al, Duzey = duzey == 4 ? 3 : duzey == 2 ? 4 : duzey + 1 });
                            o += al;
                            throw;
                        }
                        if (okundu) { o += al; atlama = 1; }
                        else
                        {
                            Birlestir(kalan, new Aralik { Bas = o, Boy = al, Duzey = Math.Min(3, duzey + 1) });
                            o += al;
                            if (atla && o < son)
                            {
                                long gec = Math.Min(son - o, (long)atlama * Buyuk);
                                Birlestir(kalan, new Aralik { Bas = o, Boy = gec, Duzey = 0 });
                                o += gec;
                                atlama = Math.Min(EnCokAtlama, atlama * 2);
                            }
                        }
                        Ilerleme(this, metin);
                        if (sonKayit.ElapsedMilliseconds < 5000) continue;
                        isle();
                        HaritaYaz();
                    }
                }
                finally { isle(); }
            }
            var s = new List<Aralik>();
            foreach (var x in eksik) Birlestir(s, x);
            eksik = s;
        }

        static void Birlestir(List<Aralik> l, Aralik a)
        {
            if (l.Count > 0 && l[l.Count - 1].Duzey == a.Duzey && l[l.Count - 1].Bas + l[l.Count - 1].Boy == a.Bas)
            {
                a.Boy += l[l.Count - 1].Boy;
                a.Bas = l[l.Count - 1].Bas;
                l.RemoveAt(l.Count - 1);
            }
            l.Add(a);
        }

        /// <summary>Haritada a'nın yerine, işlenen kısımdan kalanları ve henüz işlenmemiş kısmı koyar.</summary>
        void Degistir(Aralik a, List<Aralik> kalan, long o, long son)
        {
            var y = eksik.Where(x => x.Bas + x.Boy <= a.Bas || x.Bas >= son).Concat(kalan).ToList();
            if (o < son) y.Add(new Aralik { Bas = o, Boy = son - o, Duzey = a.Duzey });
            eksik = y.OrderBy(x => x.Bas).ToList();        // komşularla burada birleştirme: a'nın sınırı kaybolurdu
        }

        bool Parca(long o, int boy)
        {
            byte[] b;
            try { b = k.DisktenOku(bas + o, boy); }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi) { return false; }
            try
            {
                f.Position = o;
                f.Write(b, 0, boy);
            }
            catch (IOException e)
            {
                int kod = e.HResult & 0xFFFF;
                throw new DiskHatasi(kod == 112 || kod == 39 ? "Hedef diskte yer kalmadı." : e.Message);
            }
            Alinan += boy;
            return true;
        }

        void Ozetle()
        {
            using (var h = SHA256.Create())
            {
                var b = new byte[Buyuk];
                f.Position = 0;
                for (long o = 0; o < Boyut; )
                {
                    iptal.ThrowIfCancellationRequested();
                    int n = f.Read(b, 0, b.Length);
                    if (n <= 0) throw new DiskHatasi("İmaj dosyası geri okunamadı.");
                    h.TransformBlock(b, 0, n, null, 0);
                    o += n;
                    Ilerleme(this, Dil.C("SHA-256 hesaplanıyor…") + " " + Dil.Yuzde((int)(o * 100 / Boyut)));
                }
                h.TransformFinalBlock(b, 0, 0);
                Sha256 = BitConverter.ToString(h.Hash).Replace("-", "").ToLowerInvariant();
            }
            File.WriteAllText(yol + ".sha256", Sha256 + "  " + Path.GetFileName(yol) + "\n");
            if (eksik.Count == 0) File.Delete(Harita);      // eksik varsa kalır: sonra yeniden denenebilir
        }

        public void Dispose() { if (f != null) f.Dispose(); }
    }
}
