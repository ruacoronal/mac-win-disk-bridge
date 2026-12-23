// FileVault ile şifreli APFS birimini, sahibinin parolası veya kurtarma anahtarıyla salt okunur açmak için
// gereken standart yöntemler: PBKDF2-HMAC-SHA256 (RFC 8018), AES anahtar sarma (RFC 3394) ve AES-XTS (IEEE 1619).
// Parola ve anahtarlar yalnızca bellekte durur, iş bitince silinir; hiçbir iletiye yazılmaz.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MacWinDiskBridge
{
    /// <summary>Silinebilen parola. string kullanılmaz: string bellekten silinemez.</summary>
    public sealed class Parola : IDisposable
    {
        readonly char[] c;

        public Parola(char[] c) { this.c = (char[])c.Clone(); }

        public Parola(SecureString s)
        {
            c = new char[s.Length];
            IntPtr p = Marshal.SecureStringToGlobalAllocUnicode(s);
            try { Marshal.Copy(p, c, 0, c.Length); }
            finally { Marshal.ZeroFreeGlobalAllocUnicode(p); }
        }

        public bool Bos { get { return c.Length == 0; } }

        [DllImport("normaliz", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int NormalizeString(int bicim, char[] kaynak, int boy, char[] hedef, int hedefBoy);

        static char[] Bicimle(char[] k, int bicim)
        {
            if (k.Length == 0) return null;
            var h = new char[k.Length * 4 + 16];
            int n = NormalizeString(bicim, k, k.Length, h, h.Length);
            char[] s = null;
            if (n > 0) { s = new char[n]; Array.Copy(h, s, n); }
            Array.Clear(h, 0, h.Length);
            return s;
        }

        /// <summary>Denenecek yazımlar (UTF-8): yazıldığı gibi, aksanlı harflerin öbür biçimi ve kurtarma anahtarı düzeni.
        /// Diziler çağırana aittir; işi bitince silmelidir.</summary>
        internal List<byte[]> Adaylar()
        {
            var s = new List<byte[]>();
            foreach (var x in new[] { (char[])c.Clone(), Bicimle(c, 1), Bicimle(c, 2), KurtarmaAnahtari() })
            {
                if (x == null) continue;
                try
                {
                    var b = Encoding.UTF8.GetBytes(x);
                    if (s.Any(y => y.SequenceEqual(b))) Array.Clear(b, 0, b.Length); else s.Add(b);
                }
                finally { Array.Clear(x, 0, x.Length); }
            }
            return s;
        }

        /// <summary>Kurtarma anahtarı altı adet dörtlüdür. Küçük harfle, boşlukla veya tiresiz yazılmışsa düzeltilir.</summary>
        char[] KurtarmaAnahtari()
        {
            var h = new char[29];
            int n = 0;
            foreach (char x in c)
            {
                if (x == '-' || x == ' ') continue;
                char u = x >= 'a' && x <= 'z' ? (char)(x - 32) : x;
                if (n == 29 || !(u >= 'A' && u <= 'Z' || u >= '0' && u <= '9')) { Array.Clear(h, 0, h.Length); return null; }
                if (n % 5 == 4) h[n++] = '-';
                h[n++] = u;
            }
            if (n == 29) return h;
            Array.Clear(h, 0, h.Length);
            return null;
        }

        public void Dispose() { Array.Clear(c, 0, c.Length); }
    }

    static class Sifre
    {
        public const int EnCokTur = 20000000;

        public static void Sil(byte[] b) { if (b != null) Array.Clear(b, 0, b.Length); }

        static Aes AesYap(byte[] anahtar)
        {
            var a = new AesCryptoServiceProvider { Mode = CipherMode.ECB, Padding = PaddingMode.None };
            a.Key = anahtar;
            return a;
        }

        internal static ICryptoTransform Donusum(byte[] anahtar, bool sifrele)
        {
            using (var a = AesYap(anahtar)) return sifrele ? a.CreateEncryptor() : a.CreateDecryptor();
        }

        /// <summary>PBKDF2-HMAC-SHA256'nın ilk 32 baytı.</summary>
        public static byte[] Pbkdf2(byte[] parola, byte[] tuz, long tur, CancellationToken iptal)
        {
            if (tur < 1 || tur > EnCokTur) throw new DiskHatasi("Anahtar kaydı bozuk.");
            using (var h = new HMACSHA256(parola))
            {
                var u = h.ComputeHash(tuz.Concat(new byte[] { 0, 0, 0, 1 }).ToArray());
                var s = (byte[])u.Clone();
                for (long i = 1; i < tur; i++)
                {
                    if ((i & 1023) == 0 && iptal.IsCancellationRequested)
                    {
                        Sil(u);
                        Sil(s);
                        iptal.ThrowIfCancellationRequested();
                    }
                    var y = h.ComputeHash(u);
                    Sil(u);
                    u = y;
                    for (int j = 0; j < 32; j++) s[j] ^= u[j];
                }
                Sil(u);
                return s;
            }
        }

        /// <summary>RFC 3394. Bütünlük denetimi tutmazsa (yanlış anahtar) null.</summary>
        public static byte[] AnahtarAc(byte[] anahtar, byte[] sarili)
        {
            int n = sarili.Length / 8 - 1;
            if (n < 2 || sarili.Length % 8 != 0) return null;
            var a = Coz.Kes(sarili, 0, 8);
            var r = Coz.Kes(sarili, 8, n * 8);
            var b = new byte[16];
            using (var d = Donusum(anahtar, false))
                for (int j = 5; j >= 0; j--)
                    for (int i = n; i >= 1; i--)
                    {
                        int t = n * j + i;
                        a[7] ^= (byte)t;
                        a[6] ^= (byte)(t >> 8);
                        Buffer.BlockCopy(a, 0, b, 0, 8);
                        Buffer.BlockCopy(r, (i - 1) * 8, b, 8, 8);
                        d.TransformBlock(b, 0, 16, b, 0);
                        Buffer.BlockCopy(b, 0, a, 0, 8);
                        Buffer.BlockCopy(b, 8, r, (i - 1) * 8, 8);
                    }
            Sil(b);
            if (a.All(x => x == 0xA6)) return r;
            Sil(r);
            return null;
        }
    }

    /// <summary>AES-128-XTS, 512 baytlık birimlerle. Silinince yeniden kullanılamaz.</summary>
    sealed class XtsAnahtar : IDisposable
    {
        public const int Birim = 512;
        readonly object kilit = new object();
        ICryptoTransform veri, ince;

        public XtsAnahtar(byte[] anahtar)
        {
            var a = Coz.Kes(anahtar, 0, 16);
            var b = Coz.Kes(anahtar, 16, 16);
            veri = Sifre.Donusum(a, false);
            ince = Sifre.Donusum(b, true);
            Sifre.Sil(a);
            Sifre.Sil(b);
        }

        /// <summary>Şifreyi yerinde çözer; sektor, ilk 512 baytın numarasıdır.</summary>
        public void Ac(byte[] b, ulong sektor)
        {
            if (b.Length == 0) return;
            if (b.Length % Birim != 0) throw new ArgumentException("b");
            var t = new byte[b.Length];
            int adet = b.Length / Birim;
            var bas = new byte[adet * 16];
            for (int i = 0; i < adet; i++) BitConverter.GetBytes(unchecked(sektor + (ulong)i)).CopyTo(bas, i * 16);
            lock (kilit)
            {
                if (veri == null) throw new DiskHatasi("Birim kilitlendi; diski yeniden açın.");
                ince.TransformBlock(bas, 0, bas.Length, bas, 0);
                for (int i = 0; i < adet; i++)
                {
                    ulong x = BitConverter.ToUInt64(bas, i * 16), y = BitConverter.ToUInt64(bas, i * 16 + 8);
                    for (int o = i * Birim; o < (i + 1) * Birim; o += 16)
                    {
                        Koy(t, o, x, y);
                        ulong tasan = y >> 63;
                        y = y << 1 | x >> 63;
                        x = x << 1 ^ (tasan == 0 ? 0 : 0x87UL);
                    }
                }
                Karistir(b, t);
                veri.TransformBlock(b, 0, b.Length, b, 0);
                Karistir(b, t);
            }
        }

        static void Koy(byte[] t, int o, ulong x, ulong y)
        {
            for (int i = 0; i < 8; i++) { t[o + i] = (byte)(x >> 8 * i); t[o + 8 + i] = (byte)(y >> 8 * i); }
        }

        static void Karistir(byte[] b, byte[] t) { for (int i = 0; i < b.Length; i++) b[i] ^= t[i]; }

        public void Dispose()
        {
            lock (kilit)
            {
                if (veri == null) return;
                veri.Dispose();
                ince.Dispose();
                veri = ince = null;
            }
        }
    }

    /// <summary>Anahtar demeti: kapsayıcıda birim anahtarları, birimde parola kayıtları durur.</summary>
    class AnahtarDemeti
    {
        public const int BirimAnahtari = 2, KilitKaydi = 3, Ipucu = 4;
        public const uint KapTuru = 0x6B657973, BirimTuru = 0x72656373;

        public class Kayit
        {
            public byte[] Kimlik, Veri;
            public int Etiket;
        }

        public readonly List<Kayit> Kayitlar = new List<Kayit>();

        /// <summary>b, demetin bulunduğu blokların tamamıdır. Kimliğiyle (UUID) şifrelenmiştir; bazı araçlar açık bırakır.</summary>
        public AnahtarDemeti(byte[] b, ulong sektor, byte[] kimlik, uint tur)
        {
            if (Coz.K32(b, 24) != tur)
                using (var x = new XtsAnahtar(kimlik.Concat(kimlik).ToArray())) x.Ac(b, sektor);
            if (Coz.K32(b, 24) != tur || !ApfsKap.Saglam(b)) throw new DiskHatasi("Anahtar kaydı bozuk.");
            int surum = ApfsKap.K16(b, 32), adet = ApfsKap.K16(b, 34);
            if (surum != 2) throw new DiskHatasi("Anahtar kaydı bozuk.");
            for (int i = 0, o = 48; i < adet; i++)
            {
                int boy = ApfsKap.K16(b, o + 18);
                Kayitlar.Add(new Kayit { Kimlik = Coz.Kes(b, o, 16), Etiket = ApfsKap.K16(b, o + 16), Veri = Coz.Kes(b, o + 24, boy) });
                o += 24 + boy + 15 & ~15;
            }
        }

        public IEnumerable<Kayit> Bul(int etiket) { return Kayitlar.Where(x => x.Etiket == etiket); }
    }

    /// <summary>Sarılmış anahtar: DER biçimli iç içe alanlar.</summary>
    class SariliAnahtar
    {
        public byte[] Kimlik, Veri, Tuz;
        public long Tur;
        public bool Aes128;             // eski (CoreStorage'dan dönüştürülmüş) birimler

        public SariliAnahtar(byte[] b)
        {
            byte[] ic = null;
            foreach (var x in Alanlar(Tek(b, 0x30))) if (x.Key == 0xA3) ic = x.Value;
            if (ic == null) throw Bozuk();
            foreach (var x in Alanlar(ic))
                switch (x.Key)
                {
                    case 0x81: Kimlik = x.Value; break;
                    case 0x82: Aes128 = (Coz.K32(x.Value, 0) & 2) != 0; break;
                    case 0x83: Veri = x.Value; break;
                    case 0x84:
                        if (x.Value.Length > 8) throw Bozuk();
                        foreach (byte v in x.Value) Tur = Tur << 8 | v;
                        break;
                    case 0x85: Tuz = x.Value; break;
                }
            // AES-128 kaydında alan 24 bayt gerektirir; 40 baytlık alanın kalanı dolgudur.
            int boy = Aes128 ? 24 : 40;
            if (Kimlik == null || Kimlik.Length != 16 || Veri == null || Veri.Length < boy) throw Bozuk();
            Veri = Coz.Kes(Veri, 0, boy);
        }

        static DiskHatasi Bozuk() { return new DiskHatasi("Anahtar kaydı bozuk."); }

        static byte[] Tek(byte[] b, int etiket)
        {
            foreach (var x in Alanlar(b)) if (x.Key == etiket) return x.Value;
            throw Bozuk();
        }

        static IEnumerable<KeyValuePair<int, byte[]>> Alanlar(byte[] b)
        {
            for (int o = 0; o < b.Length - 1; )
            {
                int etiket = b[o++], boy = b[o++];
                if (etiket == 0 && boy == 0) yield break;
                if (boy >= 0x80)
                {
                    int n = boy & 0x7F;
                    if (n < 1 || n > 3 || n > b.Length - o) throw Bozuk();
                    for (boy = 0; n > 0; n--) boy = boy << 8 | b[o++];
                }
                yield return new KeyValuePair<int, byte[]>(etiket, Coz.Kes(b, o, boy));
                o += boy;
            }
        }
    }

    /// <summary>Parola bekleyen birim.</summary>
    public sealed class KilitliBirim
    {
        const int EnCokKayit = 64;
        readonly ApfsKap kap;
        readonly byte[] ust;
        readonly SariliAnahtar birimAnahtari;
        readonly List<SariliAnahtar> kayitlar = new List<SariliAnahtar>();

        public string Ad { get; private set; }
        /// <summary>Kullanıcının Mac'te yazdığı parola ipucu; yoksa null.</summary>
        public string Ipucu { get; private set; }

        internal KilitliBirim(ApfsKap kap, byte[] ust, string ad)
        {
            this.kap = kap;
            this.ust = ust;
            Ad = ad;
            var kimlik = Coz.Kes(ust, 240, 16);
            var benim = kap.Anahtarlar().Kayitlar.Where(x => x.Kimlik.SequenceEqual(kimlik)).ToList();
            var a = benim.FirstOrDefault(x => x.Etiket == AnahtarDemeti.BirimAnahtari);
            var yer = benim.FirstOrDefault(x => x.Etiket == AnahtarDemeti.KilitKaydi);
            // Donanımla şifrelenmiş iç disklerin anahtarı Mac'in yongasındadır.
            if ((Coz.K64(ust, 264) & 8) == 0 || a == null || yer == null)
                throw new DiskHatasi(Dil.C("\"{0}\" yalnızca kendi Mac'inde açılabilir: şifresi o Mac'in donanımına bağlı.", ad));
            birimAnahtari = new SariliAnahtar(a.Veri);
            var d = kap.Demet((long)Coz.K64(yer.Veri, 0), (long)Coz.K64(yer.Veri, 8), kimlik, AnahtarDemeti.BirimTuru);
            foreach (var x in d.Bul(AnahtarDemeti.KilitKaydi).Take(EnCokKayit))
                try { kayitlar.Add(new SariliAnahtar(x.Veri)); }
                catch (DiskHatasi) { }                          // tek bozuk kayıt öbür kullanıcıları engellemesin
            var ip = d.Bul(AnahtarDemeti.Ipucu).FirstOrDefault();
            if (ip != null) Ipucu = Apfs.Metin(ip.Veri, 0, ip.Veri.Length).Trim();
            if (string.IsNullOrEmpty(Ipucu)) Ipucu = null;
            if (kayitlar.Count == 0) throw new DiskHatasi("Anahtar kaydı bozuk.");
        }

        /// <summary>Parola tutmazsa null. Dönen birim salt okunurdur ve kapatılınca anahtarını siler.</summary>
        public Birim Ac(Parola parola, CancellationToken iptal)
        {
            var adaylar = parola.Adaylar();
            byte[] anahtar = null;
            try
            {
                foreach (var p in adaylar)
                    foreach (var k in kayitlar)
                        if ((anahtar = Dene(k, p, iptal)) != null)
                        {
                            var x = new XtsAnahtar(anahtar);
                            try { return new Apfs(kap, ust, Ad, x); }
                            catch { x.Dispose(); throw; }
                        }
                return null;
            }
            finally
            {
                Sifre.Sil(anahtar);
                foreach (var p in adaylar) Sifre.Sil(p);
            }
        }

        byte[] Dene(SariliAnahtar k, byte[] parola, CancellationToken iptal)
        {
            if (k.Tuz == null || k.Tuz.Length == 0 || k.Tur < 1 || k.Tur > Sifre.EnCokTur) return null;     // bozuk kayıt öbürlerini engellemesin
            byte[] turev = Sifre.Pbkdf2(parola, k.Tuz, k.Tur, iptal), ara = null, a = null;
            try
            {
                if (k.Aes128)
                {
                    var yari = Coz.Kes(turev, 0, 16);
                    Sifre.Sil(turev);
                    turev = yari;
                }
                if ((ara = Sifre.AnahtarAc(turev, k.Veri)) == null) return null;
                a = Sifre.AnahtarAc(ara, birimAnahtari.Veri);
                if (a == null || !birimAnahtari.Aes128) return a;
                // Eski düzende ikinci yarı saklanmaz, birinciden ve kimlikten türetilir.
                using (var h = SHA256.Create())
                {
                    var g = a.Concat(birimAnahtari.Kimlik).ToArray();
                    var o = h.ComputeHash(g);
                    var s = new byte[32];
                    Buffer.BlockCopy(a, 0, s, 0, 16);
                    Buffer.BlockCopy(o, 0, s, 16, 16);
                    Sifre.Sil(g);
                    Sifre.Sil(o);
                    Sifre.Sil(a);
                    return s;
                }
            }
            finally { Sifre.Sil(turev); Sifre.Sil(ara); }
        }
    }
}
