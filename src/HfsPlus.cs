// HFS+ / HFSX okuyucu.
// HFS+ biçiminin herkese açık tanımına göre sıfırdan yazılmıştır.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MacWinDiskBridge
{
    public struct Parca
    {
        public uint Bas, Adet;
    }

    public class Catal
    {
        public long Boyut;
        public List<Parca> Parcalar = new List<Parca>();

        public static Catal Oku(byte[] b, int o)
        {
            var c = new Catal { Boyut = (long)Coz.U64(b, o) };
            if (c.Boyut < 0) throw new DiskHatasi("Dosya boyutu geçersiz (bozuk kayıt).");
            ParcaEkle(c.Parcalar, b, o + 16);
            return c;
        }

        public static long ParcaEkle(List<Parca> liste, byte[] b, int o)
        {
            long toplam = 0;
            for (int i = 0; i < 8; i++)
            {
                var p = new Parca { Bas = Coz.U32(b, o + i * 8), Adet = Coz.U32(b, o + i * 8 + 4) };
                if (p.Adet == 0) break;
                liste.Add(p);
                toplam += p.Adet;
            }
            return toplam;
        }
    }

    public class Oge
    {
        public string Ad;
        public uint Cnid;
        public bool Klasor;
        public DateTime? Degisme;       // UTC
        public ushort Kip;
        public uint Ozel;
        public byte Bayrak, YoneticiBayrak;
        public ushort KayitBayrak;
        public uint Ust;                // diskteki üst klasör
        public string HamAd;            // diskteki ayrık biçimli ad
        public bool Bag;                // sabit bağ üzerinden ulaşıldı
        public string Tip = "";         // tür + yaratıcı kodu, 8 karakter
        internal byte[] Finder;         // 32 baytlık Finder bilgisi; boşsa null
        public Catal Veri, KaynakCatali;
        public long Boyut;
        public Sikistirma Sikisik;

        public bool Sembolik { get { return !Klasor && (Kip & 0xF000) == 0xA000; } }
        public Oge Kopya() { return (Oge)MemberwiseClone(); }
    }

    /// <summary>Bir çatalın parçalarını tek parça dosya gibi okutur.</summary>
    class CatalOkuyucu : IOkur
    {
        readonly HfsPlus birim;
        readonly List<long[]> harita = new List<long[]>();   // mantıksal, fiziksel, boy
        public long Boyut { get; private set; }

        public CatalOkuyucu(HfsPlus birim, long boyut, List<Parca> parcalar)
        {
            this.birim = birim;
            Boyut = boyut;
            long m = 0;
            foreach (var p in parcalar)
            {
                if ((long)p.Bas + p.Adet > birim.ToplamBlok)
                    throw new DiskHatasi("Dosya parçası birimin dışını gösteriyor (bozuk kayıt).");
                long boy = p.Adet * birim.BlokBoyu;
                harita.Add(new[] { m, p.Bas * birim.BlokBoyu, boy });
                m += boy;
            }
            if (m < boyut) throw new DiskHatasi("Dosyanın disk parçaları eksik (bozuk kayıt).");
        }

        /// <summary>Aynı aralığı bellekteki katmana yazar; dosyayı büyütmez.</summary>
        public void Yaz(long konum, byte[] b)
        {
            if (konum < 0 || konum > Boyut - b.Length) throw new DiskHatasi("Dizin dosyası sınırı aşıldı.");
            int n = 0;
            foreach (var h in harita)
            {
                if (n == b.Length) break;
                long ic = konum - h[0];
                if (ic >= h[2]) continue;
                int al = (int)Math.Min(b.Length - n, h[2] - ic);
                birim.HamYaz(h[1] + ic, Coz.Kes(b, n, al));
                n += al;
                konum += al;
            }
        }

        public byte[] Oku(long konum, int uzunluk)
        {
            uzunluk = (int)Math.Max(0, Math.Min(uzunluk, Boyut - konum));
            var s = new byte[uzunluk];
            int n = 0;
            // Çok parçalı dosyalarda ilk ilgili parçayı ikili arama ile bul
            int alt = 0, ust = harita.Count - 1;
            while (alt < ust)
            {
                int orta = (alt + ust + 1) / 2;
                if (harita[orta][0] <= konum) alt = orta; else ust = orta - 1;
            }
            for (int i = alt; n < uzunluk && i < harita.Count; i++)
            {
                long ic = konum - harita[i][0];
                int al = (int)Math.Min(uzunluk - n, harita[i][2] - ic);
                Buffer.BlockCopy(birim.Ham(harita[i][1] + ic, al), 0, s, n, al);
                n += al;
                konum += al;
            }
            return s;
        }
    }

    /// <summary>Ağaç kaydı. Hi/Lo, anahtarın sıralamada kullanılan sayısal kısmıdır.</summary>
    class Kayit
    {
        public byte[] B;
        public int Anahtar, Govde, Son;
        public ulong Hi, Lo;
    }

    partial class BAgaci
    {
        CatalOkuyucu o;
        readonly Action<Kayit> coz;
        readonly Comparison<byte[]> karsilastir;    // kayıtların başındaki anahtarları karşılaştırır
        readonly int dugumBoyu, enUzun;
        readonly uint oznitelik;
        int derinlik;
        uint kok, toplam, bosDugum, yaprakKaydi, ilkYaprak, sonYaprak;
        public readonly byte AnahtarTuru;

        public BAgaci(CatalOkuyucu o, Action<Kayit> coz, Comparison<byte[]> karsilastir)
        {
            this.karsilastir = karsilastir;
            this.o = o;
            this.coz = coz;
            var b = o.Oku(0, 512);
            if (b.Length < 512 || b[8] != 1)
                throw new DiskHatasi("Dizin ağacının başlığı okunamadı.");
            derinlik = Coz.U16(b, 14);
            kok = Coz.U32(b, 16);
            dugumBoyu = Coz.U16(b, 32);
            enUzun = Coz.U16(b, 34);
            toplam = Coz.U32(b, 36);
            bosDugum = Coz.U32(b, 40);
            yaprakKaydi = Coz.U32(b, 20);
            ilkYaprak = Coz.U32(b, 24);
            sonYaprak = Coz.U32(b, 28);
            AnahtarTuru = b[51];
            oznitelik = Coz.U32(b, 52);
            if (dugumBoyu < 512 || dugumBoyu > 32768 || (dugumBoyu & (dugumBoyu - 1)) != 0)
                throw new DiskHatasi("Dizin ağacının düğüm boyu geçersiz.");
        }

        List<Kayit> Dugum(uint no, out uint ileri, out int tur)
        {
            int n = dugumBoyu;
            var b = o.Oku((long)no * n, n);
            if (no >= toplam || b.Length != n)
                throw new DiskHatasi("Dizin düğümü " + no + " okunamadı (bozuk birim).");
            ileri = Coz.U32(b, 0);
            tur = (sbyte)b[8];
            int adet = Coz.U16(b, 10);
            if (14 + 2 * (adet + 1) > n)
                throw new DiskHatasi("Dizin düğümü " + no + " bozuk.");
            var liste = new List<Kayit>(adet);
            for (int i = 0; i < adet; i++)
            {
                int bas = Coz.U16(b, n - 2 * (i + 1)), son = Coz.U16(b, n - 2 * (i + 2));
                if (bas < 14 || bas >= son || son > n)
                    throw new DiskHatasi("Dizin düğümü " + no + " bozuk.");
                int boy = Coz.U16(b, bas);
                if (boy < 6 || bas + 2 + boy > son)
                    throw new DiskHatasi("Dizin düğümü " + no + " bozuk.");
                var k = new Kayit { B = b, Anahtar = bas + 2, Son = son };
                coz(k);
                if (tur == 0 && (oznitelik & 4) == 0) boy = enUzun;     // sabit boylu dizin anahtarı
                k.Govde = bas + 2 + boy + (boy & 1);
                liste.Add(k);
            }
            return liste;
        }

        static bool Kucuk(Kayit k, ulong hi, ulong lo)
        {
            return k.Hi < hi || k.Hi == hi && k.Lo < lo;
        }

        /// <summary>Anahtarı (hi, lo) veya daha büyük olan yaprak kayıtlarını sırayla üretir.</summary>
        public IEnumerable<Kayit> Ara(ulong hi, ulong lo)
        {
            if (derinlik == 0 || kok == 0) yield break;
            uint no = kok, ileri;
            int tur;
            List<Kayit> liste;
            for (int kat = 0; ; kat++)
            {
                if (kat == 16) throw new DiskHatasi("Dizin ağacı beklenenden derin.");
                liste = Dugum(no, out ileri, out tur);
                if (tur == -1) break;
                if (tur != 0 || liste.Count == 0) throw new DiskHatasi("Dizin ağacı bozuk.");
                Kayit secilen = null;
                foreach (var k in liste)
                {
                    // Eşitlikte bir önceki düğüm de aranan kayıtları içerebilir.
                    if (secilen != null && !Kucuk(k, hi, lo)) break;
                    secilen = k;
                }
                no = Coz.U32(secilen.B, secilen.Govde);
            }
            var gorulen = new HashSet<uint> { no };
            while (true)
            {
                foreach (var k in liste)
                    if (!Kucuk(k, hi, lo)) yield return k;
                if (ileri == 0) yield break;
                if (!gorulen.Add(ileri))
                    throw new DiskHatasi("Dizin ağacında döngü var (bozuk birim).");
                liste = Dugum(ileri, out ileri, out tur);
                if (tur != -1) throw new DiskHatasi("Dizin ağacı bozuk.");
            }
        }
    }

    public class HfsPlus : Birim
    {
        const string OzelDosya = "\0\0\0\0HFS+ Private Data";
        const string OzelKlasor = ".HFS+ Private Directory Data\r";
        const int Sikisik = 0x20;       // UF_COMPRESSED

        readonly Kaynak k;
        long bas;
        readonly long bolumBas;
        internal BAgaci tasma, katalog, ozler;
        readonly Dictionary<string, Dictionary<string, Oge>> ozel =
            new Dictionary<string, Dictionary<string, Oge>>();

        readonly Dictionary<uint, int> okunan = new Dictionary<uint, int>();

        public long BlokBoyu, ToplamBlok;
        public readonly long BolumBoyu;
        public bool Kabuklu, HarfDuyarli;
        uint oznitelik, gunlukBlogu;

        public Kaynak Kaynak { get { return k; } }
        public long Bas { get { return bas; } }
        public override string Tur { get { return HarfDuyarli ? "HFSX" : "HFS+"; } }
        public override long Bos { get { return BlokBoyu * Coz.U32(Ham(1024 + 48, 4), 0); } }
        public override string Engel(Oge o) { return HfsYazici.EngelBul(this, o); }
        public override void Denetle(System.Threading.CancellationToken iptal, Action<string> ilerleme)
        {
            HfsYazici.Denetle(this, iptal, ilerleme);
        }

        public HfsPlus(Kaynak k, long bas, long bolumBoyu)
        {
            this.k = k;
            bolumBas = bas;
            BolumBoyu = bolumBoyu;
            Yukle();
        }

        /// <summary>Birim başlığını ve ağaçları (yeniden) okur. Günlük uygulanınca birim açılamıyorsa günlük bırakılır:
        /// birim, diskteki eski ama tutarlı olabilecek haliyle ve uyarıyla açılır.</summary>
        internal void Yukle()
        {
            bool gunluktenTamam = false;
            try { YukleIc(true, ref gunluktenTamam); }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi)
            {
                if (!gunluktenTamam) throw;
                k.OkumaKatmaniSil(bolumBas, BolumBoyu);
                gunluktenTamam = false;
                YukleIc(false, ref gunluktenTamam);
            }
        }

        void YukleIc(bool gunlugeBak, ref bool gunluktenTamam)
        {
            bas = bolumBas;
            Uyarilar.Clear();
            lock (ozel) ozel.Clear();
            tasma = katalog = ozler = null;
            var b = k.Oku(bas + 1024, 512);
            if (Coz.Imza(b, 0, "BD"))           // eski HFS kabuğuna gömülü HFS+
            {
                if (!Coz.Imza(b, 124, "H+"))
                    throw new DiskHatasi("Eski tip HFS (HFS+ değil) desteklenmiyor.");
                Kabuklu = true;
                bas += Coz.U16(b, 28) * 512L + (long)Coz.U16(b, 126) * Coz.U32(b, 20);
                b = k.Oku(bas + 1024, 512);
            }
            if (!Coz.Imza(b, 0, "H+") && !Coz.Imza(b, 0, "HX"))
                throw new DiskHatasi("Burada HFS+ birimi bulunamadı.");
            SonBaslik = b;
            BaslikCoz(b);
            if (BlokBoyu < 512 || BlokBoyu > 1 << 28 || (BlokBoyu & (BlokBoyu - 1)) != 0)
                throw new DiskHatasi("Birim başlığı bozuk (blok boyu geçersiz).");
            Boyut = BlokBoyu * ToplamBlok;
            // Yalnızca okunan birimde bekleyen günlük bellekte tamamlanır; yazma bu durumda zaten açılmaz.
            if (gunlugeBak && !k.YazmayaAcik(bolumBas) && GunlukBekliyor)
            {
                var l = Gunluk.Oku(this, gunlukBlogu * BlokBoyu);
                try { if (l != null) k.OkumaKatmaniKoy(l.Select(x => new KeyValuePair<long, byte[]>(bas + x.Key, x.Value))); }
                catch (OutOfMemoryException) { l = null; }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { l = null; }        // diskin dışını gösteriyor
                if (l != null)
                {
                    gunluktenTamam = true;
                    b = k.Oku(bas + 1024, 512);
                    if (!Coz.Imza(b, 0, "H+") && !Coz.Imza(b, 0, "HX") || Coz.U32(b, 40) != BlokBoyu || Coz.U32(b, 44) != ToplamBlok)
                        throw new DiskHatasi("Birim başlığı bozuk (blok boyu geçersiz).");
                    BaslikCoz(b);
                }
            }

            tasma = new BAgaci(CatalAc(3, 0, Catal.Oku(b, 192)), x =>
            {
                x.Hi = Coz.U32(x.B, x.Anahtar + 2);
                x.Lo = (ulong)x.B[x.Anahtar] << 32 | Coz.U32(x.B, x.Anahtar + 6);
            }, (x, y) =>
            {
                int s = Coz.U32(x, 4).CompareTo(Coz.U32(y, 4));
                if (s == 0) s = x[2].CompareTo(y[2]);
                return s != 0 ? s : Coz.U32(x, 8).CompareTo(Coz.U32(y, 8));
            });
            katalog = new BAgaci(CatalAc(4, 0, Catal.Oku(b, 272)),
                x => x.Hi = Coz.U32(x.B, x.Anahtar), (x, y) =>
                {
                    int s = Coz.U32(x, 2).CompareTo(Coz.U32(y, 2));
                    return s != 0 ? s : MacAdi.Karsilastir(x, 6, y, 6, HarfDuyarli);
                });
            HarfDuyarli = Coz.Imza(b, 0, "HX") && katalog.AnahtarTuru == 0xBC;
            var oz = Catal.Oku(b, 352);
            if (oz.Boyut > 0)
                ozler = new BAgaci(CatalAc(8, 0, oz), x => x.Hi = Coz.U32(x.B, x.Anahtar + 2),
                    (x, y) =>
                    {
                        int s = Coz.U32(x, 4).CompareTo(Coz.U32(y, 4));
                        if (s == 0) s = MacAdi.Karsilastir(x, 12, y, 12, true);
                        return s != 0 ? s : Coz.U32(x, 8).CompareTo(Coz.U32(y, 8));
                    });

            foreach (var x in katalog.Ara(1, 0))
            {
                if (x.Hi == 1) Ad = Duzelt(AdOku(x.B, x.Anahtar + 4));
                break;
            }
            if ((oznitelik & 1 << 11) != 0)
                Uyarilar.Add("Bu diske yazma yarım kalmış. Yazan bilgisayara takıp bu programda açınca tamamlanır. " +
                    "O bilgisayar yoksa Mac'te İlk Yardım çalıştırın.");
            else if ((oznitelik & 1 << 13) != 0)
            {
                if (gunluktenTamam)
                    Uyarilar.Add("Disk Mac'ten düzgün çıkarılmamış. Son değişiklikler diskteki günlükten okundu; " +
                        "diske bir şey yazılmadı. Yazmak için önce Mac'te güvenli çıkarın.");
                else if (!GunlukTemiz())
                    Uyarilar.Add("Diskte tamamlanmamış günlük kaydı var: Mac'te güvenli " +
                        "çıkarılmamış. Son değişiklikler eksik veya hatalı olabilir.");
                else if ((oznitelik & 1 << 8) == 0)     // 0.6.1'in yarım bıraktığı yazma da böyle görünür
                    Uyarilar.Add("Disk düzgün çıkarılmamış veya bir yazma yarım kalmış. Mac'te İlk Yardım çalıştırın.");
            }
            else if ((oznitelik & 1 << 8) == 0)
                Uyarilar.Add("Disk Mac'ten düzgün çıkarılmamış; bazı son değişiklikler " +
                    "eksik görünebilir.");
        }

        /// <summary>Diskte olduğunu bildiğimiz son birim başlığı; yazma açılırken diskle karşılaştırılır.</summary>
        internal byte[] SonBaslik;

        internal byte[] Ham(long konum, int uzunluk) { return k.Oku(bas + konum, uzunluk); }
        internal void HamYaz(long konum, byte[] b) { k.KatmanYaz(bas + konum, b); }
        internal bool OzelMi(string ad) { return ad == OzelDosya || ad == OzelKlasor; }

        void BaslikCoz(byte[] b)
        {
            oznitelik = Coz.U32(b, 4);
            gunlukBlogu = Coz.U32(b, 12);
            BlokBoyu = Coz.U32(b, 40);
            ToplamBlok = Coz.U32(b, 44);
        }

        internal bool GunlukBekliyor { get { return (oznitelik & 1 << 13) != 0 && !GunlukTemiz(); } }

        static string AdOku(byte[] b, int o)
        {
            int n = Coz.U16(b, o);
            return Encoding.BigEndianUnicode.GetString(Coz.Kes(b, o + 2, 2 * n));
        }

        /// <summary>Mac günlüğünde işlenmemiş kayıt yoksa true. Günlük diske işlenmez.</summary>
        internal bool GunlukTemiz()
        {
            try
            {
                var b = Ham(gunlukBlogu * BlokBoyu, 52);
                uint bayrak = Coz.U32(b, 0);
                if ((bayrak & 4) != 0) return true;         // günlük henüz hiç kullanılmamış
                if ((bayrak & 1) == 0) return false;        // günlük başka bir aygıtta
                var g = Ham((long)Coz.U64(b, 36), 24);
                return Coz.K64(g, 8) == Coz.K64(g, 16);
            }
            catch (DiskHatasi) { return false; }
        }

        /// <summary>Çatalı açar; gerekirse kalan parçaları taşma ağacından toplar.</summary>
        internal CatalOkuyucu CatalAc(uint cnid, byte tur, Catal c)
        {
            var p = new List<Parca>(c.Parcalar);
            long toplam = 0, gereken = c.Boyut / BlokBoyu + (c.Boyut % BlokBoyu > 0 ? 1 : 0);
            foreach (var x in p) toplam += x.Adet;
            while (toplam < gereken && tasma != null)
            {
                ulong lo = (ulong)tur << 32 | (uint)toplam;
                Kayit bulunan = null;
                foreach (var x in tasma.Ara(cnid, lo)) { bulunan = x; break; }
                if (bulunan == null || bulunan.Hi != cnid || bulunan.Lo != lo) break;
                long eklenen = Catal.ParcaEkle(p, bulunan.B, bulunan.Govde);
                if (eklenen == 0) break;
                toplam += eklenen;
            }
            return new CatalOkuyucu(this, c.Boyut, p);
        }

        // --- katalog ---

        static Oge OgeCoz(Kayit x)
        {
            int g = x.Govde, tur = Coz.U16(x.B, g);
            if (tur != 1 && tur != 2) return null;
            if (g + (tur == 1 ? 88 : 248) > x.Son)
                throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
            uint z = Coz.U32(x.B, g + 16);
            var o = new Oge
            {
                Ad = AdOku(x.B, x.Anahtar + 4),
                Cnid = Coz.U32(x.B, g + 8),
                Klasor = tur == 1,
                Ust = Coz.U32(x.B, x.Anahtar),
                KayitBayrak = Coz.U16(x.B, g + 2),
                YoneticiBayrak = x.B[g + 40],
                Bayrak = x.B[g + 41],
                Kip = Coz.U16(x.B, g + 42),
                Ozel = Coz.U32(x.B, g + 44)
            };
            o.HamAd = o.Ad;
            var f = Coz.Kes(x.B, g + 48, 32);
            Array.Clear(f, 16, 8);      // belge no ve eklenme tarihi Finder bilgisinden sayılmaz
            Array.Clear(f, 28, 4);
            if (Array.Exists(f, y => y != 0)) o.Finder = f;
            if (z > 2082844800)
                o.Degisme = new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(z);
            if (tur == 2)
            {
                o.Tip = Encoding.GetEncoding(28591).GetString(x.B, g + 48, 8);
                o.Veri = Catal.Oku(x.B, g + 88);
                o.KaynakCatali = Catal.Oku(x.B, g + 168);
                o.Boyut = o.Veri.Boyut;
                o.Bag = o.Tip == "hlnkhfs+" || o.Tip == "fdrpMACS";
            }
            return o;
        }

        /// <summary>Tek başına duran bir katalog kaydını (anahtar + gövde) çözer.</summary>
        internal Oge KayitCoz(byte[] b)
        {
            return OgeCoz(new Kayit { B = b, Anahtar = 2, Govde = 2 + Coz.U16(b, 0), Son = b.Length });
        }

        internal IEnumerable<Oge> HamListele(uint cnid)
        {
            foreach (var x in katalog.Ara(cnid, 0))
            {
                if (x.Hi != cnid) yield break;
                var o = OgeCoz(x);
                if (o != null) yield return o;
            }
        }

        Dictionary<string, Oge> OzelIcerik(string ad)
        {
            lock (ozel)
            {
                Dictionary<string, Oge> s;
                if (ozel.TryGetValue(ad, out s)) return s;
                s = new Dictionary<string, Oge>(StringComparer.Ordinal);
                foreach (var o in HamListele(Kok))
                    if (o.Klasor && o.Ad == ad)
                    {
                        foreach (var x in HamListele(o.Cnid)) s[x.Ad] = x;
                        break;
                    }
                return ozel[ad] = s;
            }
        }

        /// <summary>Sabit bağları (dosya ve klasör) gerçek kayda çevirir.</summary>
        Oge BagCoz(Oge o)
        {
            Oge asil = null;
            if (o.Tip == "hlnkhfs+") OzelIcerik(OzelDosya).TryGetValue("iNode" + o.Ozel, out asil);
            else if (o.Tip == "fdrpMACS") OzelIcerik(OzelKlasor).TryGetValue("dir_" + o.Ozel, out asil);
            if (asil == null) return o;
            asil = asil.Kopya();
            asil.Ad = o.Ad;
            asil.HamAd = o.HamAd;
            asil.Ust = o.Ust;
            asil.Bag = true;
            return asil;
        }

        /// <summary>Ham kaydı gösterime hazırlar: bağ, sıkıştırma ve ad biçimi.</summary>
        Oge Tamamla(Oge ham)
        {
            var o = BagCoz(ham);
            if (!o.Klasor && (o.Bayrak & Sikisik) != 0)
            {
                o.Sikisik = SikistirmaBul(o.Cnid);
                if (o.Sikisik != null) o.Boyut = o.Sikisik.Boyut;
            }
            o.Ad = Duzelt(o.Ad);
            return o;
        }

        public override Oge Ara(uint ust, string ad)
        {
            lock (Kilit)
                try
                {
                    var x = katalog.Bul(HfsYazici.Anahtar(ust, MacAdi.Hazirla(ad)));
                    if (x == null || Coz.U16(katalog.Govde(x), 0) > 2) return null;
                    var o = KayitCoz(x);
                    return ust == Kok && OzelMi(o.Ad) ? null : Tamamla(o);
                }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { return null; }
        }

        internal bool OkunuyorMu(uint cnid) { lock (okunan) return okunan.ContainsKey(cnid); }

        /// <summary>Yazma açıkken elde kalmış eski bir kayıtla, başka dosyaya geçmiş bloklar okunmasın.</summary>
        bool Guncel(Oge o)
        {
            var x = katalog.Bul(HfsYazici.Anahtar(o.Ust, o.HamAd));
            if (x == null || Coz.U16(katalog.Govde(x), 0) != 2) return false;
            var y = KayitCoz(x);
            return y.Cnid == o.Cnid && y.Veri.Boyut == o.Veri.Boyut
                && y.Veri.Parcalar.Select(p => (long)p.Bas << 32 | p.Adet)
                    .SequenceEqual(o.Veri.Parcalar.Select(p => (long)p.Bas << 32 | p.Adet));
        }

        /// <summary>Dosyanın bir aralığını üretir. Okuma sürerken dosya silinemez, değiştirilemez.</summary>
        public override IEnumerable<byte[]> Icerik(Oge o, long bas, long uzunluk)
        {
            lock (Kilit)
            {
                if (katalog.Buyutucu != null && !o.Bag && !Guncel(o)) throw new DiskHatasi("Dosya bu sırada değişti.");
                lock (okunan)
                {
                    int n;
                    okunan.TryGetValue(o.Cnid, out n);
                    okunan[o.Cnid] = n + 1;
                }
            }
            try
            {
                if (o.Sikisik != null || o.Veri.Boyut != o.Boyut || o.Boyut == 0)
                {
                    long konum = 0, son = bas + uzunluk;
                    foreach (var p in Icerik(o))
                    {
                        long x = Math.Max(bas, konum), y = Math.Min(son, konum + p.Length);
                        if (x < y) yield return x == konum && y == konum + p.Length ? p
                            : Coz.Kes(p, (int)(x - konum), (int)(y - x));
                        konum += p.Length;
                        if (konum >= son) break;
                    }
                    yield break;
                }
                CatalOkuyucu c;
                lock (Kilit) c = CatalAc(o.Cnid, 0, o.Veri);
                for (long k0 = bas, son = Math.Min(bas + uzunluk, c.Boyut); k0 < son; k0 += 1 << 20)
                    yield return c.Oku(k0, (int)Math.Min(1 << 20, son - k0));
            }
            finally
            {
                lock (okunan)
                    if (--okunan[o.Cnid] == 0) okunan.Remove(o.Cnid);
            }
        }

        public override List<Oge> Listele(uint cnid)
        {
            lock (Kilit) return ListeleIc(cnid);
        }

        List<Oge> ListeleIc(uint cnid)
        {
            var s = new List<Oge>();
            foreach (var ham in HamListele(cnid))
                if (cnid != Kok || !OzelMi(ham.Ad)) s.Add(Tamamla(ham));
            Sirala(s);
            return s;
        }

        // --- Mac'e özgü ek bilgiler ---

        internal override List<EkVeri> EkVeriler(Oge o)
        {
            lock (Kilit)
            {
                var l = new List<EkVeri>();
                bool sikisik = (o.Bayrak & Sikisik) != 0;
                if (o.Finder != null) l.Add(new EkVeri { Ad = EkVeri.Finder, Veri = new BellekOkuyucu(o.Finder) });
                if (!o.Klasor && !sikisik && o.KaynakCatali.Boyut > 0)
                    l.Add(new EkVeri { Ad = EkVeri.Kaynak, Veri = CatalAc(o.Cnid, 0xFF, o.KaynakCatali) });
                if (ozler == null) return l;
                string ad = null;
                Catal c = null;
                Action bitir = () =>
                {
                    if (c != null) l.Add(new EkVeri { Ad = ad, Veri = new CatalOkuyucu(this, c.Boyut, c.Parcalar) });
                    c = null;
                };
                foreach (var x in ozler.Ara(o.Cnid, 0))
                {
                    if (x.Hi != o.Cnid) break;
                    uint tur = Coz.U32(x.B, x.Govde);
                    if (tur == 0x30)            // önceki özniteliğin kalan parçaları
                    {
                        if (c != null) Catal.ParcaEkle(c.Parcalar, x.B, x.Govde + 8);
                        continue;
                    }
                    bitir();
                    ad = AdOku(x.B, x.Anahtar + 10);
                    if (EkVeri.Onemsiz(ad) || ad == EkVeri.Finder || ad == EkVeri.Kaynak) continue;
                    if (tur == 0x20) { c = Catal.Oku(x.B, x.Govde + 8); continue; }
                    if (tur != 0x10) continue;
                    uint boy = Coz.U32(x.B, x.Govde + 12);
                    if (boy > x.Son - x.Govde - 16) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                    l.Add(new EkVeri { Ad = ad, Veri = new BellekOkuyucu(Coz.Kes(x.B, x.Govde + 16, (int)boy)) });
                }
                bitir();
                return l;
            }
        }

        // --- içerik ---

        /// <summary>macOS şeffaf sıkıştırma bilgisi veya null.</summary>
        Sikistirma SikistirmaBul(uint cnid)
        {
            if (ozler == null) return null;
            foreach (var x in ozler.Ara(cnid, 0))
            {
                if (x.Hi != cnid) return null;
                if (AdOku(x.B, x.Anahtar + 10) != "com.apple.decmpfs") continue;
                byte[] d;
                uint tur = Coz.U32(x.B, x.Govde);
                if (tur == 0x10)
                {
                    uint boy = Coz.U32(x.B, x.Govde + 12);
                    if (boy > x.Son - x.Govde - 16)
                        throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                    d = Coz.Kes(x.B, x.Govde + 16, (int)boy);
                }
                else if (tur == 0x20)
                {
                    var c = Catal.Oku(x.B, x.Govde + 8);
                    if (c.Boyut > 1 << 24) throw new DiskHatasi("Sıkıştırma bilgisi bozuk.");
                    d = new CatalOkuyucu(this, c.Boyut, c.Parcalar).Oku(0, (int)c.Boyut);
                }
                else return null;
                return Decmpfs.Baslik(d);
            }
            return null;
        }

        /// <summary>Dosyanın içeriğini parça parça üretir.</summary>
        public IEnumerable<byte[]> Icerik(Oge o)
        {
            if (o.Klasor) throw new DiskHatasi("Klasörün içeriği dosya olarak okunamaz.");
            if (o.Boyut == 0 && (o.Tip == "hlnkhfs+" || o.Tip == "fdrpMACS"))
                throw new DiskHatasi("Sabit bağın hedefi diskte bulunamadı.");
            if ((o.Bayrak & Sikisik) != 0)
            {
                var s = o.Sikisik ?? SikistirmaBul(o.Cnid);
                if (s != null)
                {
                    foreach (var p in Decmpfs.Ac(s, () => { lock (Kilit) return CatalAc(o.Cnid, 0xFF, o.KaynakCatali); }))
                        yield return p;
                    yield break;
                }
                if (o.Veri.Boyut == 0)
                    throw new DiskHatasi("Dosyanın sıkıştırma bilgisi okunamadı.");
            }
            CatalOkuyucu c;
            lock (Kilit) c = CatalAc(o.Cnid, 0, o.Veri);
            for (long konum = 0; konum < c.Boyut; konum += 1 << 20)
                yield return c.Oku(konum, 1 << 20);
        }
    }
}
