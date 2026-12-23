// Mac'e özgü ek bilgiler (kaynak çatalı, Finder bilgisi, öznitelikler) ve bunları Windows'ta saklayan
// AppleDouble dosyası. "ad" dosyasının yanındaki "._ad" dosyasını macOS kendiliğinden geri birleştirir.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MacWinDiskBridge
{
    class EkVeri
    {
        public const string Finder = "com.apple.FinderInfo", Kaynak = "com.apple.ResourceFork";

        public string Ad;
        public IOkur Veri;

        /// <summary>İçeriğin parçası olan veya yalnızca o Mac'te anlamı bulunan bilgiler; eksikliği kayıp değildir.</summary>
        public static bool Onemsiz(string ad)
        {
            return ad == "com.apple.decmpfs" || ad == "com.apple.fs.symlink" || ad == "com.apple.quarantine"
                || ad == "com.apple.provenance" || ad == "com.apple.lastuseddate#PS" || ad == "com.apple.system.Security";
        }

        public byte[] Hepsi() { return Veri.Oku(0, (int)Veri.Boyut); }
    }

    class BellekOkuyucu : IOkur
    {
        readonly byte[] b;
        public BellekOkuyucu(byte[] b) { this.b = b; }
        public long Boyut { get { return b.Length; } }
        public byte[] Oku(long konum, int uzunluk)
        {
            return konum >= b.Length ? new byte[0]
                : Coz.Kes(b, (int)konum, (int)Math.Min(uzunluk, b.Length - konum));
        }
    }

    static class AppleDouble
    {
        const int FinderYeri = 50, OzYeri = 84, GirdiYeri = 120;
        public const int EnBuyukOz = 1 << 17;       // bundan büyük öznitelik bu dosyaya konmaz

        public static void Kaydet(string yol, List<EkVeri> l)
        {
            using (var f = new FileStream(yol, FileMode.CreateNew, FileAccess.Write)) Yazdir(f.Write, l);
        }

        /// <summary>Var olan dosya, bu bilgilerden üretilecek dosyanın aynısı mı?</summary>
        public static bool Ayni(string yol, List<EkVeri> l)
        {
            if (!File.Exists(yol)) return false;
            try
            {
                using (var f = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bool ayni = true;
                    Yazdir((b, o, n) =>
                    {
                        var x = new byte[ayni ? n : 0];
                        for (int i = 0, k; ayni && i < n; i += k)
                            if ((k = f.Read(x, i, n - i)) <= 0) ayni = false;
                        for (int i = 0; ayni && i < n; i++) ayni = x[i] == b[o + i];
                    }, l);
                    return ayni && f.Position == f.Length;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static void Yazdir(Action<byte[], int, int> yaz, List<EkVeri> l)
        {
            var finder = l.FirstOrDefault(x => x.Ad == EkVeri.Finder && x.Veri.Boyut == 32);
            var kaynak = l.FirstOrDefault(x => x.Ad == EkVeri.Kaynak);
            var ozler = l.Where(x => x != finder && x != kaynak && x.Veri.Boyut <= EnBuyukOz).ToList();
            var adlar = ozler.Select(x => Encoding.UTF8.GetBytes(x.Ad + "\0")).ToList();
            int veri = GirdiYeri + adlar.Sum(a => (11 + a.Length + 3) & ~3), son = veri + ozler.Sum(x => (int)x.Veri.Boyut);
            var b = new byte[son];
            Yaz.U32(b, 0, 0x00051607);
            Yaz.U32(b, 4, 0x00020000);
            Encoding.ASCII.GetBytes("Mac OS X        ").CopyTo(b, 8);
            Yaz.U16(b, 24, 2);
            Girdi(b, 26, 9, FinderYeri, (uint)(son - FinderYeri));
            Girdi(b, 38, 2, (uint)son, kaynak == null ? 0 : checked((uint)kaynak.Veri.Boyut));
            if (finder != null) finder.Hepsi().CopyTo(b, FinderYeri);
            Yaz.U32(b, OzYeri, 0x41545452);         // "ATTR"
            Yaz.U32(b, OzYeri + 8, (uint)son);
            Yaz.U32(b, OzYeri + 12, (uint)veri);
            Yaz.U32(b, OzYeri + 16, (uint)(son - veri));
            Yaz.U16(b, OzYeri + 34, ozler.Count);
            for (int i = 0, g = GirdiYeri; i < ozler.Count; i++)
            {
                var d = ozler[i].Hepsi();
                Yaz.U32(b, g, (uint)veri);
                Yaz.U32(b, g + 4, (uint)d.Length);
                b[g + 10] = checked((byte)adlar[i].Length);
                adlar[i].CopyTo(b, g + 11);
                d.CopyTo(b, veri);
                veri += d.Length;
                g += (11 + adlar[i].Length + 3) & ~3;
            }
            yaz(b, 0, son);
            for (long i = 0; kaynak != null && i < kaynak.Veri.Boyut; )
            {
                var p = kaynak.Veri.Oku(i, 1 << 20);
                if (p.Length == 0) throw new DiskHatasi("Dosya eksik okundu.");
                yaz(p, 0, p.Length);
                i += p.Length;
            }
        }

        static void Girdi(byte[] b, int o, uint tur, uint yer, uint boy)
        {
            Yaz.U32(b, o, tur);
            Yaz.U32(b, o + 4, yer);
            Yaz.U32(b, o + 8, boy);
        }
    }
}
