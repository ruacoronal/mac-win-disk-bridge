// HFS+ günlüğü: düzgün çıkarılmamış diskte kalan son dizin değişikliklerini yalnızca okuma için, bellekte uygular.
// Diske hiçbir şey yazılmaz. Sağlaması tutmayan veya sınır dışını gösteren günlük hiç uygulanmaz.
using System;
using System.Collections.Generic;
using System.Linq;

namespace MacWinDiskBridge
{
    static class Gunluk
    {
        const uint Imza = 0x4A4E4C78, Uc = 0x12345678;

        /// <summary>Uygulanacak içerik bundan büyükse günlük kullanılmaz; birim uyarıyla, günlüksüz açılır.</summary>
        public static long EnCokBellek = 128L << 20;

        static uint Saglama(byte[] b, int n, int alan)      // "alan"daki dört bayt sıfır sayılır
        {
            uint c = 0;
            for (int i = 0; i < n; i++) c = c << 8 ^ c + (i >= alan && i < alan + 4 ? 0u : b[i]);
            return ~c;
        }

        /// <summary>Uygulanacak sektörler (birim başına göre konum -> içerik). Günlük güvenilir değilse null.</summary>
        public static List<KeyValuePair<long, byte[]>> Oku(HfsPlus b, long bilgiYeri)
        {
            try { return OkuIc(b, bilgiYeri); }
            catch (DiskAyrildiHatasi) { throw; }
            catch (DiskHatasi) { return null; }
            catch (OverflowException) { return null; }
            catch (OutOfMemoryException) { return null; }
        }

        static List<KeyValuePair<long, byte[]>> OkuIc(HfsPlus b, long bilgiYeri)
        {
            var bilgi = b.Ham(bilgiYeri, 52);
            if ((Coz.U32(bilgi, 0) & 1) == 0) return null;      // günlük başka aygıtta
            long yer = checked((long)Coz.U64(bilgi, 36)), boy = checked((long)Coz.U64(bilgi, 44));
            if (yer <= 0 || boy <= 0 || yer > b.Boyut - boy) return null;
            var h = b.Ham(yer, 512);
            bool kucuk = Coz.K32(h, 4) == Uc;                   // günlüğü yazan Mac'in bayt sırası
            if (!kucuk && Coz.U32(h, 4) != Uc) return null;
            Func<byte[], int, uint> s32 = (x, o) => kucuk ? Coz.K32(x, o) : Coz.U32(x, o);
            Func<byte[], int, long> s64 = (x, o) => checked((long)(kucuk ? Coz.K64(x, o) : Coz.U64(x, o)));
            Func<byte[], int, int> s16 = (x, o) => kucuk ? x[o] | x[o + 1] << 8 : Coz.U16(x, o);
            long bas = s64(h, 8), son = s64(h, 16), toplam = s64(h, 24);
            int baslik = (int)Math.Min(1 << 24, s32(h, 32)), birimBoy = (int)Math.Min(1 << 20, s32(h, 40));
            if (s32(h, 0) != Imza || s32(h, 36) != Saglama(h, 44, 36) || toplam > boy || birimBoy < 512
                || (birimBoy & birimBoy - 1) != 0 || baslik < 32 || baslik % 512 != 0 || bas < birimBoy || son < birimBoy
                || bas > toplam || son > toplam || baslik > toplam - birimBoy) return null;

            Func<long, int, byte[]> dairesel = (k, n) =>        // sona gelince günlük başlığının ardına döner
            {
                var c = new byte[n];
                for (int i = 0; i < n; )
                {
                    if (k == toplam) k = birimBoy;
                    int al = (int)Math.Min(n - i, toplam - k);
                    Buffer.BlockCopy(b.Ham(yer + k, al), 0, c, i, al);
                    i += al;
                    k += al;
                }
                return c;
            };
            Func<long, long, long> ilerle = (k, n) => { k += n; return k >= toplam ? k - toplam + birimBoy : k; };

            // Aynı blok defalarca yazılmış olabilir: yalnızca sonuncusu, son sırasıyla tutulur.
            var l = new Dictionary<Tuple<long, uint>, KeyValuePair<long, byte[]>>();
            long bellek = 0, sira = 0;
            bas = ilerle(bas, 0);
            son = ilerle(son, 0);
            for (long gidilen = 0; bas != son; )
            {
                var t = dairesel(bas, baslik);
                int adet = s16(t, 2);
                long kullanilan = s32(t, 4);
                bool denetli = (s32(t, 12) & 1) != 0;
                if (s32(t, 8) != Saglama(t, 32, 8) || adet < 1 || 16 + adet * 16 > baslik || kullanilan < baslik) return null;
                gidilen += kullanilan;
                if (gidilen > toplam - birimBoy) return null;
                long veri = ilerle(bas, baslik), okunan = baslik;
                for (int i = 1; i < adet; i++)                  // ilk girdi ayrılmıştır
                {
                    int g = 16 + i * 16;
                    ulong no = kucuk ? Coz.K64(t, g) : Coz.U64(t, g);
                    uint n = s32(t, g + 8);
                    if (n == 0 || n % 512 != 0 || (okunan += n) > kullanilan) return null;
                    if (no != ulong.MaxValue)                   // iptal edilmiş blok atlanır, yeri korunur
                    {
                        long konum = checked((long)no * birimBoy);
                        if (konum > b.Boyut - n) return null;
                        var kim = Tuple.Create(konum, n);
                        if (!l.ContainsKey(kim) && (bellek += n) > EnCokBellek) return null;
                        var d = dairesel(veri, (int)n);
                        if (denetli && s32(t, g + 12) != Saglama(d, d.Length, -4)) return null;
                        l[kim] = new KeyValuePair<long, byte[]>(sira++, d);
                    }
                    veri = ilerle(veri, n);
                }
                bas = ilerle(bas, kullanilan);
            }
            return l.OrderBy(x => x.Value.Key).Select(x => new KeyValuePair<long, byte[]>(x.Key.Item1, x.Value.Value)).ToList();
        }
    }
}
