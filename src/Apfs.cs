// APFS okuyucu (salt okunur).
// Biçimin herkese açık tanımına göre sıfırdan yazılmıştır. Diske hiçbir koşulda yazmaz.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    class ApfsOge : Oge
    {
        public ulong No, Akis;          // düğüm ve veri akışı numaraları
        public bool Seyrek, Bulutta, Okunamaz;
    }

    /// <summary>Okunmuş ağaç düğümü.</summary>
    class ApfsDugum
    {
        public byte[] B;
        public int Kat, Adet, Tablo, Anahtarlar, DegerSonu;
        public bool Sabit;
    }

    /// <summary>Anahtar ve değer konumları; Hi/Lo sıralamada kullanılan kısımdır.</summary>
    struct ApfsKayit
    {
        public byte[] B;
        public int A, ABoy, D, DBoy;
        public ulong Hi, Lo;
    }

    /// <summary>Birden çok birim barındırabilen APFS kapsayıcısı.</summary>
    class ApfsKap
    {
        const int EnCokDugum = 4096;
        readonly Kaynak k;
        readonly long bas;
        public readonly long BlokBoyu, BlokSayisi;
        public readonly long BosBlok = -1;
        readonly byte[] ust;            // geçerli denetim noktasının üst bloğu
        public readonly ulong Islem;
        readonly ApfsNesneHaritasi harita;
        readonly Dictionary<long, ApfsDugum> dugumler = new Dictionary<long, ApfsDugum>();

        public ApfsKap(Kaynak k, long bas, long boyut)
        {
            this.k = k;
            this.bas = bas;
            var b = k.Oku(bas, 4096);
            if (!Coz.Imza(b, 32, "NXSB")) throw new DiskHatasi("Burada APFS birimi bulunamadı.");
            BlokBoyu = Coz.K32(b, 36);
            BlokSayisi = (long)Coz.K64(b, 40);
            if (BlokBoyu < 4096 || BlokBoyu > 65536 || (BlokBoyu & (BlokBoyu - 1)) != 0 || BlokSayisi <= 0
                || BlokSayisi > boyut / BlokBoyu)
                throw new DiskHatasi("APFS başlığı bozuk.");
            uint alan = Coz.K32(b, 104);
            long alanBas = (long)Coz.K64(b, 112);
            // En yeni sağlam denetim noktası geçerlidir. Bitişik olmayan denetim alanı çok
            // nadirdir; o durumda baştaki kopya kullanılır.
            for (long i = 0; (alan & 0x80000000) == 0 && i < alan && i < 65536; i++)
            {
                byte[] x;
                try { x = HamBlok(alanBas + i); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { continue; }
                if (Coz.Imza(x, 32, "NXSB") && Coz.K64(x, 16) > Islem && Saglam(x))
                {
                    Islem = Coz.K64(x, 16);
                    ust = x;
                }
            }
            if (ust == null)
            {
                ust = HamBlok(0);
                if (!Saglam(ust)) throw new DiskHatasi("APFS başlığı bozuk.");
                Islem = Coz.K64(ust, 16);
            }
            if ((Coz.K64(ust, 64) & 0x100) != 0) throw new DiskHatasi("Fusion Drive diskleri desteklenmiyor.");
            harita = new ApfsNesneHaritasi(this, Coz.K64(ust, 160));
            BosBlok = BosBul(alanBas, alan);
        }

        /// <summary>Denetim noktasındaki alan yöneticisinden boş blok sayısı; bulunamazsa -1.</summary>
        long BosBul(long alanBas, uint alan)
        {
            try
            {
                ulong yonetici = Coz.K64(ust, 152);
                uint ilk = Coz.K32(ust, 136), adet = Coz.K32(ust, 140);
                for (uint i = 0; (alan & 0x80000000) == 0 && i < adet && i < alan; i++)
                {
                    var x = HamBlok(alanBas + (ilk + i) % alan);
                    if ((Coz.K32(x, 24) & 0xFFFF) != 0x0C || !Saglam(x)) continue;
                    for (int j = 0, n = (int)Math.Min(Coz.K32(x, 36), 101); j < n; j++)
                    {
                        int m = 40 + j * 40;
                        if (Coz.K64(x, m + 24) != yonetici) continue;
                        long bos = (long)Coz.K64(HamBlok((long)Coz.K64(x, m + 32)), 72);
                        return bos >= 0 && bos <= BlokSayisi ? bos : -1;
                    }
                }
            }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi) { }
            return -1;
        }

        public byte[] Oku(long konum, int uzunluk) { return k.Oku(bas + konum, uzunluk); }

        /// <summary>Kapsayıcının anahtar demeti; şifreli birim yoksa bulunmaz.</summary>
        internal AnahtarDemeti Anahtarlar()
        {
            return Demet((long)Coz.K64(ust, 1296), (long)Coz.K64(ust, 1304), Coz.Kes(ust, 72, 16), AnahtarDemeti.KapTuru);
        }

        internal AnahtarDemeti Demet(long blok, long adet, byte[] kimlik, uint tur)
        {
            if (blok <= 0 || adet <= 0 || adet > (1 << 20) / BlokBoyu || blok > BlokSayisi - adet)
                throw new DiskHatasi("Anahtar kaydı bozuk.");
            return new AnahtarDemeti(Oku(blok * BlokBoyu, (int)(adet * BlokBoyu)), (ulong)(blok * BlokBoyu / XtsAnahtar.Birim), kimlik, tur);
        }

        public byte[] HamBlok(long no)
        {
            if (no < 0 || no >= BlokSayisi) throw new DiskHatasi("APFS bloğu birimin dışında (bozuk birim).");
            return k.Oku(bas + no * BlokBoyu, (int)BlokBoyu);
        }

        /// <summary>Fletcher-64 sağlaması.</summary>
        public static bool Saglam(byte[] b)
        {
            const ulong m = 0xFFFFFFFF;
            ulong x = 0, y = 0;
            for (int i = 8; i < b.Length; i += 4)
            {
                x += BitConverter.ToUInt32(b, i);
                y += x;
                if ((i & 0xFFF) == 0) { x %= m; y %= m; }
            }
            x %= m;
            y %= m;
            ulong c1 = m - (x + y) % m, c2 = m - (x + c1) % m;
            return BitConverter.ToUInt64(b, 0) == (c2 << 32 | c1);
        }

        /// <summary>Nesneyi okur; sağlamasını ve (verildiyse) numarasını denetler.</summary>
        public byte[] Nesne(long blok, ulong? no, XtsAnahtar sifre = null)
        {
            var b = HamBlok(blok);
            if (sifre != null) sifre.Ac(b, (ulong)(blok * BlokBoyu / XtsAnahtar.Birim));
            if (!Saglam(b) || no != null && Coz.K64(b, 8) != no)
                throw new DiskHatasi("APFS bloğu " + blok + " bozuk.");
            return b;
        }

        public ApfsDugum Dugum(long blok, ulong? no, XtsAnahtar sifre = null)
        {
            ApfsDugum d;
            lock (dugumler)
                if (dugumler.TryGetValue(blok, out d) && (no == null || Coz.K64(d.B, 8) == no)) return d;
            var b = Nesne(blok, no, sifre);
            int tur = (int)(Coz.K32(b, 24) & 0xFFFF), bayrak = K16(b, 32);
            d = new ApfsDugum
            {
                B = b, Kat = K16(b, 34), Adet = (int)Math.Min(Coz.K32(b, 36), 1 << 20),
                Sabit = (bayrak & 4) != 0, Tablo = 56 + K16(b, 40)
            };
            d.Anahtarlar = d.Tablo + K16(b, 42);
            d.DegerSonu = b.Length - ((bayrak & 1) != 0 ? 40 : 0);      // kökün sonunda ağaç bilgisi durur
            if (tur != 2 && tur != 3 || (bayrak & 0x18) != 0 || (bayrak & 2) != 0 != (d.Kat == 0) || d.Kat > 15
                || d.Tablo + d.Adet * (d.Sabit ? 4 : 8) > d.Anahtarlar || d.Anahtarlar > d.DegerSonu)
                throw new DiskHatasi("APFS bloğu " + blok + " bozuk.");
            lock (dugumler)
            {
                if (dugumler.Count >= EnCokDugum) dugumler.Clear();
                dugumler[blok] = d;
            }
            return d;
        }

        internal void Unut() { lock (dugumler) dugumler.Clear(); }

        internal static int K16(byte[] b, int o)
        {
            if (o < 0 || o > b.Length - 2) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
            return BitConverter.ToUInt16(b, o);
        }

        /// <summary>Okunabilir birimleri açar. Açılamayanların nedeni notlara eklenir.</summary>
        public static List<Birim> BirimleriAc(Kaynak k, long bas, long boyut, List<string> notlar, List<KilitliBirim> kilitli)
        {
            var kap = new ApfsKap(k, bas, boyut);
            var s = new List<Birim>();
            uint enCok = Math.Min(Coz.K32(kap.ust, 180), 100);
            for (int i = 0; i < enCok; i++)
            {
                ulong no = Coz.K64(kap.ust, 184 + i * 8);
                if (no == 0) continue;
                try
                {
                    var b = kap.Nesne(kap.harita.Bul(no, kap.Islem), no);
                    if (!Coz.Imza(b, 32, "APSB")) throw new DiskHatasi("APFS birim başlığı bozuk.");
                    string ad = Apfs.Metin(b, 704, 256);
                    // Sanal bellek, önyükleme, kurtarma gibi iç birimlerde kullanıcı dosyası olmaz.
                    if (new[] { 0x04, 0x08, 0x10, 0x20, 0x80, 0xC0, 0x100, 0x140 }.Contains(K16(b, 964))) continue;
                    if (Coz.K64(b, 976) != 0)       // dosya içeriğinin hangi bölümünün şifreli olduğu güvenle bilinemez
                        notlar.Add(Dil.C("\"{0}\" açılmadı: şifreleme işlemi sürüyor. Mac'te bitmesini bekleyin.", ad));
                    else if ((Coz.K64(b, 264) & 1) == 0) kilitli.Add(new KilitliBirim(kap, b, ad));
                    else if ((Coz.K64(b, 56) & 0x20) != 0)
                        notlar.Add(Dil.C("\"{0}\" açılmadı: korumalı macOS sistem birimi (kişisel dosya içermez).", ad));
                    else s.Add(new Apfs(kap, b, ad));
                }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi e) { notlar.Add(e.Message); }
            }
            if (s.Count == 0 && kilitli.Count == 0 && notlar.Count == 0)
                notlar.Add(Dil.C("Bu APFS diskinde açılabilecek birim yok."));
            return s;
        }
    }

    struct ApfsYer
    {
        public long Blok;
        public bool Sifreli;
    }

    /// <summary>Sanal nesne numarasını disk bloğuna çevirir. Bulduklarını sakladığı için her anlık görüntü kendi haritasını kullanır.</summary>
    class ApfsNesneHaritasi
    {
        readonly ApfsAgac agac;
        readonly Dictionary<ulong, ApfsYer> bilinen = new Dictionary<ulong, ApfsYer>();

        public ApfsNesneHaritasi(ApfsKap kap, ulong blok)
        {
            var b = kap.Nesne((long)blok, null);
            if ((Coz.K32(b, 24) & 0xFFFF) != 0x0B) throw new DiskHatasi("APFS nesne haritası bozuk.");
            agac = new ApfsAgac(kap, new ApfsYer { Blok = (long)Coz.K64(b, 48) }, null, null, (ref ApfsKayit x) =>
            {
                x.Hi = Coz.K64(x.B, x.A);
                x.Lo = Coz.K64(x.B, x.A + 8);
            }, 16, 16);
        }

        /// <summary>Verilen işlem anında geçerli olan en yeni sürüm.</summary>
        public long Bul(ulong no, ulong islem)
        {
            var y = YerBul(no, islem);
            if (y.Sifreli) throw new DiskHatasi("APFS nesnesi " + no + " bulunamadı (bozuk birim).");
            return y.Blok;
        }

        public ApfsYer YerBul(ulong no, ulong islem)
        {
            ApfsYer y;
            lock (bilinen) if (bilinen.TryGetValue(no, out y)) return y;
            long blok = -1;
            uint bayrak = 0;
            foreach (var x in agac.Ara(no, 0))
            {
                if (x.Hi != no || x.Lo > islem) break;
                bayrak = Coz.K32(x.B, x.D);
                blok = (long)Coz.K64(x.B, x.D + 8);
            }
            if (blok < 0 || (bayrak & 1) != 0)
                throw new DiskHatasi("APFS nesnesi " + no + " bulunamadı (bozuk birim).");
            y.Blok = blok;
            y.Sifreli = (bayrak & 4) != 0;
            lock (bilinen) bilinen[no] = y;
            return y;
        }
    }

    delegate void ApfsAnahtar(ref ApfsKayit x);

    class ApfsAgac
    {
        readonly ApfsKap kap;
        readonly ApfsYer kok;
        readonly ulong? kokNo;
        readonly Func<ulong, ApfsYer> cevir;    // null: çocuk numarası doğrudan bloktur
        readonly XtsAnahtar sifre;
        readonly ApfsAnahtar coz;
        readonly int anahtarBoyu, degerBoyu;    // sabit boylu ağaçlar için

        public ApfsAgac(ApfsKap kap, ApfsYer kok, ulong? kokNo, Func<ulong, ApfsYer> cevir, ApfsAnahtar coz,
            int anahtarBoyu, int degerBoyu, XtsAnahtar sifre = null)
        {
            this.kap = kap;
            this.kok = kok;
            this.sifre = sifre;
            this.kokNo = kokNo;
            this.cevir = cevir;
            this.coz = coz;
            this.anahtarBoyu = anahtarBoyu;
            this.degerBoyu = degerBoyu;
        }

        ApfsKayit Al(ApfsDugum d, int i)
        {
            var x = new ApfsKayit { B = d.B };
            int t = d.Tablo + i * (d.Sabit ? 4 : 8), geri;
            x.A = d.Anahtarlar + ApfsKap.K16(d.B, t);
            if (d.Sabit)
            {
                x.ABoy = anahtarBoyu;
                geri = ApfsKap.K16(d.B, t + 2);
                x.DBoy = d.Kat > 0 ? 8 : degerBoyu;
            }
            else
            {
                x.ABoy = ApfsKap.K16(d.B, t + 2);
                geri = ApfsKap.K16(d.B, t + 4);
                x.DBoy = ApfsKap.K16(d.B, t + 6);
            }
            if (geri == 0xFFFF) { geri = 0; x.DBoy = 0; }       // değersiz kayıt
            x.D = d.DegerSonu - geri;
            if (x.ABoy < 8 || x.A + x.ABoy > d.DegerSonu || x.D < d.Anahtarlar || x.D + x.DBoy > d.DegerSonu
                || d.Kat > 0 && x.DBoy < 8)
                throw new DiskHatasi("APFS ağacı bozuk.");
            coz(ref x);
            return x;
        }

        /// <summary>Anahtarı (hi, lo) veya daha büyük olan kayıtlar, sırayla.</summary>
        public IEnumerable<ApfsKayit> Ara(ulong hi, ulong lo)
        {
            return Gez(DugumAl(kok, kokNo), hi, lo);
        }

        ApfsDugum DugumAl(ApfsYer y, ulong? no)
        {
            if (y.Sifreli && sifre == null) throw new DiskHatasi("Birim şifreli; anahtarı yok.");
            return kap.Dugum(y.Blok, no, y.Sifreli ? sifre : null);
        }

        IEnumerable<ApfsKayit> Gez(ApfsDugum d, ulong hi, ulong lo)
        {
            // Aranandan küçük kayıtların sayısı; son küçük kaydın çocuğunda da aranan bulunabilir.
            int alt = 0, ust = d.Adet;
            while (alt < ust)
            {
                int orta = (alt + ust) / 2;
                var x = Al(d, orta);
                if (x.Hi < hi || x.Hi == hi && x.Lo < lo) alt = orta + 1; else ust = orta;
            }
            for (int i = d.Kat == 0 ? alt : Math.Max(0, alt - 1); i < d.Adet; i++)
            {
                var x = Al(d, i);
                if (d.Kat == 0) { yield return x; continue; }
                ulong no = Coz.K64(x.B, x.D);
                var c = cevir == null ? DugumAl(new ApfsYer { Blok = (long)no }, null) : DugumAl(cevir(no), no);
                if (c.Kat != d.Kat - 1) throw new DiskHatasi("APFS ağacı bozuk.");
                foreach (var y in Gez(c, hi, lo)) yield return y;
            }
        }
    }

    /// <summary>Birimin belli bir andaki salt okunur hâli (Time Machine ve macOS güncellemeleri oluşturur).</summary>
    public class AnlikGoruntu
    {
        public string Ad;
        public DateTime? Zaman;         // UTC
        internal ulong Islem;
        internal long Blok;
    }

    public class Apfs : Birim, IDisposable
    {
        const int DugumKaydi = 3, Ozellik = 4, Uzanti = 8, KlasorKaydi = 9;     // kayıt türleri
        const uint TutamacBasi = 0x80000000;

        readonly ApfsKap kap;
        readonly ApfsAgac agac;
        readonly bool karmali;          // klasör kayıtlarında ad karması var
        readonly byte[] ustBlok;
        readonly long haritaBlok;
        readonly XtsAnahtar sifre;      // şifresiz birimde null
        public AnlikGoruntu Goruntu { get; private set; }      // canlı birimde null
        readonly List<ulong> buyukNo = new List<ulong>();
        readonly Dictionary<ulong, uint> tutamac = new Dictionary<ulong, uint>();
        // Birim salt okunur açıldığı için sonuçlar güvenle saklanabilir.
        readonly Dictionary<uint, List<Oge>> klasorler = new Dictionary<uint, List<Oge>>();
        readonly Dictionary<ulong, AkisOkuyucu> akislar = new Dictionary<ulong, AkisOkuyucu>();

        internal Apfs(ApfsKap kap, byte[] b, string ad, XtsAnahtar sifre = null)
            : this(kap, b, ad, sifre, (long)Coz.K64(b, 128), kap.Islem) { }

        Apfs(ApfsKap kap, byte[] b, string ad, XtsAnahtar sifre, long haritaBlok, ulong islem)
        {
            this.kap = kap;
            this.sifre = sifre;
            this.haritaBlok = haritaBlok;
            ustBlok = b;
            if (ad != "") Ad = Duzelt(ad);
            Boyut = kap.BlokSayisi * kap.BlokBoyu;
            karmali = (Coz.K64(b, 56) & 9) != 0;
            var harita = new ApfsNesneHaritasi(kap, (ulong)haritaBlok);
            ulong kok = Coz.K64(b, 136);
            bool fiziksel = (Coz.K32(b, 116) & 0x40000000) != 0;
            Func<ulong, ApfsYer> cevir = null;
            if (!fiziksel) cevir = no => harita.YerBul(no, islem);
            agac = new ApfsAgac(kap, fiziksel ? new ApfsYer { Blok = (long)kok } : cevir(kok), kok, cevir, (ref ApfsKayit x) =>
            {
                ulong u = Coz.K64(x.B, x.A);
                x.Hi = u & 0x0FFFFFFFFFFFFFFF;
                x.Lo = u >> 60;
            }, 0, 0, sifre);
            if (DugumOku(Kok) == null) throw new DiskHatasi("APFS kök klasörü bulunamadı (bozuk birim).");
        }

        public override string Tur { get { return "APFS"; } }
        public override long Bos { get { return kap.BosBlok * kap.BlokBoyu; } }
        public override string Engel(Oge o) { return "APFS salt okunur"; }
        public bool Sifreli { get { return sifre != null; } }

        /// <summary>Birim şifreliyse anahtarı ve çözülmüş kayıtları bırakır. Anlık görüntüler aynı anahtarı kullanır; asıl birimle kapanırlar.</summary>
        public void Dispose()
        {
            if (sifre == null) return;
            if (Goruntu == null) sifre.Dispose();
            kap.Unut();
            lock (Kilit) { klasorler.Clear(); akislar.Clear(); }
        }

        /// <summary>Birimin anlık görüntüleri, yeniden eskiye.</summary>
        public List<AnlikGoruntu> Goruntuler()
        {
            var s = new List<AnlikGoruntu>();
            ulong kok = Coz.K64(ustBlok, 152);
            if (Goruntu != null || kok == 0) return s;
            var g = new ApfsAgac(kap, new ApfsYer { Blok = (long)kok }, null, null, (ref ApfsKayit x) =>
            {
                ulong u = Coz.K64(x.B, x.A);
                x.Hi = u >> 60;         // önce tür: anlık görüntü kayıtları tarih sırasıyla ardışıktır
                x.Lo = u & 0x0FFFFFFFFFFFFFFF;
            }, 0, 0);
            foreach (var x in g.Ara(0, 0))
            {
                if (x.Hi != 1) continue;
                if (x.DBoy < 50) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                s.Add(new AnlikGoruntu
                {
                    Islem = x.Lo, Blok = (long)Coz.K64(x.B, x.D + 8), Zaman = Zaman(Coz.K64(x.B, x.D + 16)),
                    Ad = Duzelt(Metin(x.B, x.D + 50, Math.Min(ApfsKap.K16(x.B, x.D + 48), x.DBoy - 50)))
                });
                if (s.Count > 100000) throw new DiskHatasi("APFS ağacı bozuk.");
            }
            return s.OrderByDescending(x => x.Islem).ToList();
        }

        /// <summary>Anlık görüntüyü ayrı bir salt okunur birim olarak açar.</summary>
        public Apfs GoruntuAc(AnlikGoruntu g)
        {
            var b = kap.Nesne(g.Blok, null);
            if (!Coz.Imza(b, 32, "APSB")) throw new DiskHatasi("APFS birim başlığı bozuk.");
            // Nesne haritası ortaktır: birimin bugünkü haritasında o ana kadarki en yeni sürümler aranır.
            return new Apfs(kap, b, Ad, sifre, haritaBlok, g.Islem) { Goruntu = g };
        }

        internal static string Metin(byte[] b, int o, int enCok)
        {
            int n = Math.Min(enCok, b.Length - o), i = 0;
            if (n < 0) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
            while (i < n && b[o + i] != 0) i++;
            return Encoding.UTF8.GetString(b, o, i);
        }

        // Dosya numaraları 64 bittir; programın geri kalanı 32 bitlik tutamaç kullanır.
        uint TutamacAl(ulong no)
        {
            if (no < TutamacBasi) return (uint)no;
            uint t;
            if (tutamac.TryGetValue(no, out t)) return t;
            t = TutamacBasi + (uint)buyukNo.Count;
            buyukNo.Add(no);
            return tutamac[no] = t;
        }

        ulong NoAl(uint t)
        {
            if (t < TutamacBasi) return t;
            if (t - TutamacBasi >= buyukNo.Count) throw new DiskHatasi("Klasör diskte bulunamadı.");
            return buyukNo[(int)(t - TutamacBasi)];
        }

        IEnumerable<ApfsKayit> Kayitlar(ulong no, int tur)
        {
            foreach (var x in agac.Ara(no, (ulong)tur))
            {
                if (x.Hi != no || x.Lo != (ulong)tur) yield break;
                yield return x;
            }
        }

        static DateTime? Zaman(ulong ns)
        {
            if (ns == 0 || ns > 9000000000000000000) return null;
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks((long)(ns / 100));
        }

        /// <summary>Dosya veya klasörün kendi kaydı; yoksa null. Adı boş gelir.</summary>
        ApfsOge DugumOku(ulong no)
        {
            foreach (var x in Kayitlar(no, DugumKaydi))
            {
                if (x.DBoy < 92) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                int d = x.D, son = x.D + x.DBoy;
                uint bayrak = Coz.K32(x.B, d + 68);
                var o = new ApfsOge
                {
                    No = no, Akis = Coz.K64(x.B, d + 8), Cnid = TutamacAl(no), Ad = "",
                    Degisme = Zaman(Coz.K64(x.B, d + 24)), Kip = (ushort)ApfsKap.K16(x.B, d + 80),
                    Bayrak = (byte)bayrak, Bulutta = (bayrak & 0x40000000) != 0,
                    Seyrek = (Coz.K64(x.B, d + 48) & 0x200) != 0
                };
                o.Klasor = (o.Kip & 0xF000) == 0x4000;
                if (x.DBoy >= 96)
                {
                    int adet = ApfsKap.K16(x.B, d + 92), veri = d + 96 + adet * 4;
                    for (int i = 0; i < adet; i++)
                    {
                        int t = d + 96 + i * 4, boy = ApfsKap.K16(x.B, t + 2);
                        if (veri + boy > son) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                        if (x.B[t] == 8 && boy >= 8) o.Boyut = (long)Coz.K64(x.B, veri);
                        veri += (boy + 7) & ~7;
                    }
                }
                if (o.Boyut < 0) throw new DiskHatasi("Dosya boyutu geçersiz (bozuk kayıt).");
                if (!o.Klasor && (o.Bayrak & 0x20) != 0)
                {
                    var s = OzellikAc(no, "com.apple.decmpfs");
                    if (s != null)
                    {
                        if (s.Boyut > 1 << 24) throw new DiskHatasi("Sıkıştırma bilgisi bozuk.");
                        o.Sikisik = Decmpfs.Baslik(s.Oku(0, (int)s.Boyut));
                        if (o.Sikisik != null) o.Boyut = o.Sikisik.Boyut;
                    }
                }
                return o;
            }
            return null;
        }

        IOkur OzellikAc(ulong no, string ad)
        {
            return Ozellikler(no, x => x == ad).Select(x => x.Veri).FirstOrDefault();
        }

        internal override List<EkVeri> EkVeriler(Oge oge)
        {
            var o = (ApfsOge)oge;
            lock (Kilit)
                return Ozellikler(o.No, ad => !EkVeri.Onemsiz(ad) && !(ad == EkVeri.Kaynak && (o.Bayrak & 0x20) != 0)).ToList();
        }

        IEnumerable<EkVeri> Ozellikler(ulong no, Func<string, bool> istenen)
        {
            foreach (var x in Kayitlar(no, Ozellik))
            {
                string ad = Metin(x.B, x.A + 10, ApfsKap.K16(x.B, x.A + 8));
                if (!istenen(ad)) continue;
                int bayrak = ApfsKap.K16(x.B, x.D), boy = ApfsKap.K16(x.B, x.D + 2);
                if (boy > x.DBoy - 4) throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                yield return new EkVeri
                {
                    Ad = ad, Veri = (bayrak & 2) != 0 ? new BellekOkuyucu(Coz.Kes(x.B, x.D + 4, boy))
                        : (IOkur)AkisAc(Coz.K64(x.B, x.D + 4), (long)Coz.K64(x.B, x.D + 12), false)
                };
            }
        }

        /// <summary>Uzantı kayıtlarını tek parça dosya gibi okutur; seyrek boşluklar sıfırdır.</summary>
        class AkisOkuyucu : IOkur
        {
            readonly ApfsKap kap;
            readonly XtsAnahtar sifre;
            readonly List<long[]> parca = new List<long[]>();   // mantıksal, disk (boşlukta -1), boy, şifre numarası (0: şifresiz)
            public long Boyut { get; private set; }

            public AkisOkuyucu(ApfsKap kap, IEnumerable<ApfsKayit> l, long boyut, bool seyrek, XtsAnahtar sifre)
            {
                this.kap = kap;
                this.sifre = sifre;
                Boyut = boyut;
                long m = 0;
                foreach (var x in l)
                {
                    if (x.ABoy < 16 || x.DBoy < (sifre == null ? 16 : 24))
                        throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                    long yer = (long)Coz.K64(x.B, x.A + 8), blok = (long)Coz.K64(x.B, x.D + 8);
                    long boy = (long)(Coz.K64(x.B, x.D) & 0x00FFFFFFFFFFFFFF);
                    if (yer < m || boy <= 0 || boy % kap.BlokBoyu != 0 || blok < 0
                        || blok > kap.BlokSayisi - boy / kap.BlokBoyu)
                        throw new DiskHatasi("Dosya parçası birimin dışını gösteriyor (bozuk kayıt).");
                    if (yer > m) Bosluk(m, yer, seyrek);
                    parca.Add(new[] { yer, blok == 0 ? -1 : blok * kap.BlokBoyu, boy, sifre == null ? 0 : (long)Coz.K64(x.B, x.D + 16) });
                    m = yer + boy;
                }
                if (m < boyut) Bosluk(m, boyut, seyrek);
            }

            void Bosluk(long bas, long son, bool seyrek)
            {
                if (!seyrek && bas < Boyut)
                    throw new DiskHatasi("Dosyanın disk parçaları eksik (bozuk kayıt).");
                parca.Add(new[] { bas, -1, son - bas, 0 });
            }

            void Al(long[] p, long ic, byte[] s, int n, int al)
            {
                if (p[3] == 0) { Buffer.BlockCopy(kap.Oku(p[1] + ic, al), 0, s, n, al); return; }
                // Şifre 512 baytlık birimlerle çözülür; numaralama parçanın kendi başlangıcından sayılır.
                const int B = XtsAnahtar.Birim;
                long bas = ic / B * B, son = (ic + al + B - 1) / B * B;
                var b = kap.Oku(p[1] + bas, (int)(son - bas));
                sifre.Ac(b, unchecked((ulong)p[3] * (ulong)(kap.BlokBoyu / B) + (ulong)(bas / B)));
                Buffer.BlockCopy(b, (int)(ic - bas), s, n, al);
            }

            public byte[] Oku(long konum, int uzunluk)
            {
                uzunluk = (int)Math.Max(0, Math.Min(uzunluk, Boyut - konum));
                var s = new byte[uzunluk];
                int alt = 0, ust = parca.Count - 1, n = 0;
                while (alt < ust)
                {
                    int orta = (alt + ust + 1) / 2;
                    if (parca[orta][0] <= konum) alt = orta; else ust = orta - 1;
                }
                for (int i = alt; n < uzunluk; i++)
                {
                    long ic = konum - parca[i][0];
                    int al = (int)Math.Min(uzunluk - n, parca[i][2] - ic);
                    if (parca[i][1] >= 0) Al(parca[i], ic, s, n, al);
                    n += al;
                    konum += al;
                }
                return s;
            }
        }

        AkisOkuyucu AkisAc(ulong akis, long boyut, bool seyrek)
        {
            AkisOkuyucu a;
            if (akislar.TryGetValue(akis, out a) && a.Boyut == boyut) return a;
            if (boyut < 0) throw new DiskHatasi("Dosya boyutu geçersiz (bozuk kayıt).");
            a = new AkisOkuyucu(kap, Kayitlar(akis, Uzanti), boyut, seyrek, sifre);
            if (akislar.Count >= 64) akislar.Clear();
            return akislar[akis] = a;
        }

        public override List<Oge> Listele(uint cnid) { lock (Kilit) return IcListele(cnid).ToList(); }

        List<Oge> IcListele(uint cnid)
        {
            List<Oge> s;
            if (klasorler.TryGetValue(cnid, out s)) return s;
            s = new List<Oge>();
            foreach (var x in Kayitlar(NoAl(cnid), KlasorKaydi))
            {
                int yer = karmali ? 12 : 10;
                int boy = karmali ? (int)(Coz.K32(x.B, x.A + 8) & 0x3FF) : ApfsKap.K16(x.B, x.A + 8);
                if (yer + boy > x.ABoy || x.DBoy < 18)
                    throw new DiskHatasi("Kayıt beklenenden kısa (bozuk birim).");
                ulong no = Coz.K64(x.B, x.D);
                ApfsOge o = null;
                try { o = DugumOku(no); }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { }
                if (o == null)      // kaydı okunamayan öğe gizlenmez; açılınca hata verir
                    o = new ApfsOge
                    {
                        No = no, Cnid = TutamacAl(no), Kip = 0x8000, Okunamaz = true,
                        Klasor = (ApfsKap.K16(x.B, x.D + 16) & 15) == 4
                    };
                o.HamAd = Metin(x.B, x.A + yer, boy);
                o.Ad = Duzelt(o.HamAd);
                o.Ust = cnid;
                int tur = o.Kip & 0xF000;
                if (tur == 0x8000 || tur == 0x4000 || tur == 0xA000) s.Add(o);     // aygıt, soket vb. değil
            }
            Sirala(s);
            if (klasorler.Count >= 256) klasorler.Clear();
            return klasorler[cnid] = s;
        }

        public override Oge Ara(uint ust, string ad)
        {
            lock (Kilit)
                try
                {
                    var l = IcListele(ust);
                    return l.FirstOrDefault(o => o.Ad == ad)
                        ?? l.FirstOrDefault(o => string.Equals(o.Ad, ad, StringComparison.OrdinalIgnoreCase));
                }
                catch (DiskAyrildiHatasi) { throw; }
                catch (DiskHatasi) { return null; }
        }

        IOkur KaynakCatali(ApfsOge o)
        {
            lock (Kilit)
            {
                var c = OzellikAc(o.No, "com.apple.ResourceFork");
                if (c == null) throw new DiskHatasi("Dosyanın sıkıştırma bilgisi okunamadı.");
                return c;
            }
        }

        public override IEnumerable<byte[]> Icerik(Oge oge, long bas, long uzunluk)
        {
            var o = (ApfsOge)oge;
            if (o.Klasor) throw new DiskHatasi("Klasörün içeriği dosya olarak okunamaz.");
            if (o.Okunamaz) throw new DiskHatasi("Dosyanın kaydı okunamadı (bozuk birim).");
            if (o.Bulutta) throw new DiskHatasi("Dosyanın içeriği diskte değil, iCloud'da.");
            long son = Math.Min(bas + uzunluk, o.Boyut);
            if (o.Sikisik != null)
            {
                long konum = 0;
                foreach (var p in Decmpfs.Ac(o.Sikisik, () => KaynakCatali(o)))
                {
                    long x = Math.Max(bas, konum), y = Math.Min(son, konum + p.Length);
                    if (x < y) yield return Coz.Kes(p, (int)(x - konum), (int)(y - x));
                    konum += p.Length;
                    if (konum >= son && son < o.Boyut) yield break;
                }
                yield break;
            }
            if ((o.Bayrak & 0x20) != 0 && o.Boyut == 0)
                throw new DiskHatasi("Dosyanın sıkıştırma bilgisi okunamadı.");
            if (bas >= son) yield break;
            AkisOkuyucu a;
            lock (Kilit) a = AkisAc(o.Akis, o.Boyut, o.Seyrek);
            for (; bas < son; bas += 1 << 20) yield return a.Oku(bas, (int)Math.Min(1 << 20, son - bas));
        }

        /// <summary>Dosya ağacının tüm bloklarını sağlamalarıyla okur, bağlantıları denetler.</summary>
        public override void Denetle(CancellationToken iptal, Action<string> ilerleme)
        {
            lock (Kilit)
            {
                var olan = new HashSet<ulong>();
                var istenen = new HashSet<ulong>();
                ulong hi = 0, lo = 0;
                long sayac = 0;
                foreach (var x in agac.Ara(0, 0))
                {
                    iptal.ThrowIfCancellationRequested();
                    if (++sayac % 5000 == 0) ilerleme("Disk denetleniyor… " + sayac.ToString("N0") + " kayıt");
                    if (x.Hi < hi || x.Hi == hi && x.Lo < lo) throw new DiskHatasi("APFS ağacı bozuk.");
                    hi = x.Hi;
                    lo = x.Lo;
                    if (lo == DugumKaydi) olan.Add(hi);
                    else if (lo == KlasorKaydi) istenen.Add(Coz.K64(x.B, x.D));
                    else if (lo == Uzanti)
                    {
                        long boy = (long)(Coz.K64(x.B, x.D) & 0x00FFFFFFFFFFFFFF) / kap.BlokBoyu;
                        long blok = (long)Coz.K64(x.B, x.D + 8);
                        if (blok < 0 || blok > kap.BlokSayisi - boy)
                            throw new DiskHatasi("Bir dosya birimin dışını gösteriyor (bozuk disk).");
                    }
                }
                if (!istenen.IsSubsetOf(olan)) throw new DiskHatasi("Bazı dosyaların kaydı eksik (bozuk disk).");
            }
        }
    }
}
