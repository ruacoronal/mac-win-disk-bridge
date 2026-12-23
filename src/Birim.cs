// Dosya sistemlerinin ortak yüzü: pencere, kopyalayıcı ve sürücü sunucusu yalnızca bunu bilir.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    public abstract class Birim
    {
        public const uint Kok = 2;      // HFS+ ve APFS'de kök klasörün numarası

        /// <summary>Pencere, sürücü sunucusu ve yazıcı aynı birimi bu kilitle paylaşır.</summary>
        internal readonly object Kilit = new object();
        public string Ad = "Adsız";
        public long Boyut;
        public readonly List<string> Uyarilar = new List<string>();

        public abstract string Tur { get; }
        /// <summary>Boş alan; bilinmiyorsa negatif.</summary>
        public abstract long Bos { get; }
        public abstract List<Oge> Listele(uint cnid);
        /// <summary>Klasördeki öğeyi adıyla bulur; bulunamazsa null.</summary>
        public abstract Oge Ara(uint ust, string ad);
        public abstract IEnumerable<byte[]> Icerik(Oge o, long bas, long uzunluk);
        /// <summary>Windows'a düz kopyada kaybolan bilgiler: kaynak çatalı, Finder bilgisi, öznitelikler.</summary>
        internal abstract List<EkVeri> EkVeriler(Oge o);
        /// <summary>Hiçbir şey yazmadan yapıyı denetler; sorun varsa hata verir.</summary>
        public abstract void Denetle(CancellationToken iptal, Action<string> ilerleme);
        /// <summary>Öğe değiştirilemiyorsa nedeni, değiştirilebiliyorsa null.</summary>
        public abstract string Engel(Oge o);

        protected static string Duzelt(string s)        // Mac ayrık harf saklar: "s" + "¸" -> "ş"
        {
            try { return s.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException) { return s; }
        }

        protected static void Sirala(List<Oge> s)
        {
            s.Sort((a, b) => a.Klasor != b.Klasor ? (a.Klasor ? -1 : 1)
                : string.Compare(a.Ad, b.Ad, StringComparison.CurrentCultureIgnoreCase));
        }
    }

    interface IOkur
    {
        long Boyut { get; }
        byte[] Oku(long konum, int uzunluk);
    }

    public class Sikistirma
    {
        public uint Yontem;
        public long Boyut;
        public byte[] Ek;
    }

    /// <summary>macOS şeffaf dosya sıkıştırması (com.apple.decmpfs).</summary>
    static class Decmpfs
    {
        const int BlokSinir = 65536;

        public static Sikistirma Baslik(byte[] d)
        {
            if (d.Length < 16 || !Coz.Imza(d, 0, "fpmc")) return null;
            var s = new Sikistirma
            {
                Yontem = Coz.K32(d, 4), Boyut = (long)Coz.K64(d, 8), Ek = Coz.Kes(d, 16, d.Length - 16)
            };
            if (s.Boyut < 0) throw new DiskHatasi("Sıkıştırma bilgisi bozuk.");
            return s;
        }

        /// <summary>İçeriği üretir; kaynak çatalı yalnızca gerekirse açılır.</summary>
        public static IEnumerable<byte[]> Ac(Sikistirma s, Func<IOkur> kaynakCatali)
        {
            long toplam = 0;
            foreach (var p in Parcalar(s, kaynakCatali))
            {
                toplam += p.Length;
                yield return p;
            }
            if (toplam != s.Boyut) throw new DiskHatasi("Sıkıştırılmış dosyanın boyutu tutmuyor (bozuk veri).");
        }

        static IEnumerable<byte[]> Parcalar(Sikistirma s, Func<IOkur> kaynakCatali)
        {
            switch (s.Yontem)
            {
                case 1:
                    yield return Coz.Kes(s.Ek, 0, (int)Math.Min(s.Ek.Length, s.Boyut));
                    break;
                case 3:
                    if (s.Boyut > 0) yield return ZlibAc(s.Ek);
                    break;
                case 4:
                    var c = kaynakCatali();
                    long taban = Coz.U32(c.Oku(0, 4), 0) + 4L;
                    uint adet = Coz.K32(c.Oku(taban, 4), 0);
                    if (adet * 8L > c.Boyut)
                        throw new DiskHatasi("Sıkıştırılmış dosyanın blok tablosu bozuk.");
                    for (uint i = 0; i < adet; i++)
                    {
                        var t = c.Oku(taban + 4 + i * 8L, 8);
                        uint boy = Coz.K32(t, 4);
                        if (boy > BlokSinir * 2)
                            throw new DiskHatasi("Sıkıştırılmış dosyanın blok tablosu bozuk.");
                        yield return ZlibAc(c.Oku(taban + Coz.K32(t, 0), (int)boy));
                    }
                    break;
                case 7:
                case 11:
                    if (s.Boyut > BlokSinir) throw new DiskHatasi("Sıkıştırma bilgisi bozuk.");
                    if (s.Boyut > 0) yield return LzAc(s.Ek, s.Yontem == 7, (int)s.Boyut);
                    break;
                case 8:
                case 12:
                    // Kaynak çatalı: blokların konumları (sonuncusu bitiş), ardından 64 KB'lık bloklar
                    var k = kaynakCatali();
                    long blok = (s.Boyut + BlokSinir - 1) / BlokSinir;
                    if (blok > k.Boyut / 4) throw new DiskHatasi("Sıkıştırılmış dosyanın blok tablosu bozuk.");
                    for (long i = 0; i < blok; i++)
                    {
                        var t = k.Oku(i * 4, 8);
                        uint bas = Coz.K32(t, 0), son = Coz.K32(t, 4);
                        if (bas < (blok + 1) * 4 || son <= bas || son > k.Boyut || son - bas > BlokSinir * 2)
                            throw new DiskHatasi("Sıkıştırılmış dosyanın blok tablosu bozuk.");
                        yield return LzAc(k.Oku(bas, (int)(son - bas)), s.Yontem == 8, (int)Math.Min(BlokSinir, s.Boyut - i * BlokSinir));
                    }
                    break;
                default:
                    throw new DiskHatasi("macOS " + "tür " + s.Yontem + " sıkıştırması henüz desteklenmiyor.");
            }
        }

        static byte[] LzAc(byte[] b, bool lzvn, int boy)
        {
            if (b.Length > 0 && b[0] == (lzvn ? 0x06 : 0xFF))       // sıkıştırılmadan saklanmış blok
            {
                if (b.Length - 1 != boy) throw new DiskHatasi("Sıkıştırılmış veri açılamadı.");
                return Coz.Kes(b, 1, boy);
            }
            return lzvn ? Lzfse.LzvnAc(b, 0, boy) : Lzfse.Ac(b, 0, boy);
        }

        static byte[] ZlibAc(byte[] b)
        {
            if (b.Length > 0 && (b[0] & 0x0F) == 0x0F)      // sıkıştırılmadan saklanmış blok
                return Coz.Kes(b, 1, b.Length - 1);
            if (b.Length < 6 || (b[0] & 0x0F) != 8 || (b[0] << 8 | b[1]) % 31 != 0)
                throw new DiskHatasi("Sıkıştırılmış veri açılamadı.");
            var cikti = new MemoryStream();
            try
            {
                using (var z = new DeflateStream(new MemoryStream(b, 2, b.Length - 6),
                        CompressionMode.Decompress))
                {
                    var t = new byte[8192];
                    int n;
                    while ((n = z.Read(t, 0, t.Length)) > 0)
                    {
                        cikti.Write(t, 0, n);
                        if (cikti.Length > BlokSinir)
                            throw new DiskHatasi("Sıkıştırılmış veri beklenenden büyük (bozuk veri).");
                    }
                }
            }
            catch (InvalidDataException) { throw new DiskHatasi("Sıkıştırılmış veri açılamadı."); }
            var s = cikti.ToArray();
            uint x = 1, y = 0;
            foreach (byte v in s) { x = (x + v) % 65521; y = (y + x) % 65521; }
            if ((y << 16 | x) != Coz.U32(b, b.Length - 4))
                throw new DiskHatasi("Sıkıştırılmış verinin sağlaması tutmuyor (bozuk veri).");
            return s;
        }
    }
}
