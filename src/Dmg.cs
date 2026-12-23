// Sıkıştırılmış disk imajları (UDIF .dmg). Yalnızca okunur; yazmaya hiçbir koşulda açılmaz.
// Dosyanın sonundaki 512 baytlık kayıt bir plist'i, o da parça tablolarını gösterir.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;

namespace MacWinDiskBridge
{
    /// <summary>Dosyadan açılan disk.</summary>
    public interface IImaj
    {
        string Yol { get; }
    }

    public static class Imaj
    {
        const int KayitBoyu = 512;

        /// <summary>Dosyayı türüne göre açar. Ham imaj yazılabilir, sıkıştırılmış olan salt okunurdur.</summary>
        public static Kaynak Ac(string yol)
        {
            using (var f = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var bas = Parca(f, 0, 8);
                if (Coz.Imza(bas, 0, "encrcdsa") || Coz.Imza(Parca(f, f.Length - 8, 8), 0, "cdsaencr"))
                    throw new DiskHatasi("Bu DMG parola ile şifreli; şifreli disk imajları desteklenmiyor. " +
                        "Mac'te açıp Disk İzlencesi ile şifresiz bir kopyasını oluşturabilirsiniz.");
                if (Coz.Imza(bas, 0, "sprs"))
                    throw new DiskHatasi("Seyrek disk imajları (.sparseimage) desteklenmiyor. " +
                        "Mac'te Disk İzlencesi ile salt okunur bir DMG'ye dönüştürebilirsiniz.");
                var son = Parca(f, f.Length - KayitBoyu, KayitBoyu);
                // Ham imajın da kaydı olabilir; veri bölümü diskin kendisi kadarsa sıkıştırılmamıştır.
                if (!Coz.Imza(son, 0, "koly") || Coz.U64(son, 492) == 0
                    || Coz.U64(son, 24) == 0 && Coz.U64(son, 32) / 512 >= Coz.U64(son, 492)) return new DosyaKaynagi(yol);
            }
            return new DmgKaynagi(yol);
        }

        /// <summary>macOS'in ürettiği örneklerle denenmemiş biçimler açılınca gösterilir.</summary>
        public static string SinamaNotu(string tur)
        {
            return Dil.C("{0} desteği yalnızca bu projenin ürettiği imajlarla sınandı; kopyaladığınız dosyaları kontrol edin.", tur);
        }

        static byte[] Parca(FileStream f, long konum, int boy)
        {
            if (konum < 0 || konum > f.Length - boy) return new byte[0];
            var b = new byte[boy];
            f.Position = konum;
            for (int n = 0, k; n < boy && (k = f.Read(b, n, boy - n)) > 0; ) n += k;
            return b;
        }
    }

    public class DmgKaynagi : Kaynak, IImaj
    {
        const int EnBuyukPlist = 64 << 20, EnBuyukParca = 64 << 20;
        const uint Sifir = 0, Ham = 1, Yoksay = 2, Adc = 0x80000004, Zlib = 0x80000005, Bz2 = 0x80000006,
            Lzfse_ = 0x80000007, Lzma = 0x80000008, Yorum = 0x7FFFFFFE, Bitis = 0xFFFFFFFF;

        struct DmgParca
        {
            public uint Tur;
            public long Bas, Boy, Yer, YerBoy;      // Bas ve Boy diskte, Yer ve YerBoy dosyada (bayt)
        }

        class Bolge
        {
            public long Bas, Boy;
            public uint Saglama;
            public bool SaglamaVar;
            /// <summary>Tablodaki bazı yerlerin içeriği tanımsız. Sıfır sayılınca sağlama tutarsa içerik kanıtlanmış olur;
            /// tutmazsa dosyanın bozuk olup olmadığı söylenemez.</summary>
            public bool Belirsiz;
        }

        readonly FileStream f;
        readonly List<DmgParca> parcalar = new List<DmgParca>();
        readonly List<Bolge> bolgeler = new List<Bolge>();
        // Bir parça genellikle birden çok okumaya bölünür; son açılanlar elde tutulur.
        readonly LinkedList<KeyValuePair<int, byte[]>> acik = new LinkedList<KeyValuePair<int, byte[]>>();

        public string Yol { get; private set; }

        public DmgKaynagi(string yol)
        {
            Yol = yol;
            Ad = Path.GetFileName(yol);
            f = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.Read);
            try { Yukle(); }
            catch (XmlException) { f.Dispose(); throw Bozuk(); }
            catch (FormatException) { f.Dispose(); throw Bozuk(); }
            catch { f.Dispose(); throw; }
        }

        static DiskHatasi Bozuk() { return new DiskHatasi("DMG'nin parça tablosu bozuk."); }

        byte[] Al(long konum, long boy)
        {
            if (konum < 0 || boy < 0 || boy > int.MaxValue || konum > f.Length - boy) throw Bozuk();
            var b = new byte[boy];
            Doldur(konum, b, 0, (int)boy);
            return b;
        }

        void Doldur(long konum, byte[] b, int o, int boy)
        {
            f.Position = konum;
            for (int n = 0, k; n < boy; n += k)
                if ((k = f.Read(b, o + n, boy - n)) <= 0) throw new DiskHatasi("Diskten veri okunamadı.");
        }

        void Yukle()
        {
            var k = Al(f.Length - 512, 512);
            ulong sektor = Coz.U64(k, 492), veri = Coz.U64(k, 24), plist = Coz.U64(k, 216), plistBoy = Coz.U64(k, 224);
            if (!Coz.Imza(k, 0, "koly") || sektor == 0 || sektor > long.MaxValue / 1024 || veri > (ulong)f.Length) throw Bozuk();
            if (Coz.U32(k, 60) > 1) throw new DiskHatasi("Birden çok dosyaya bölünmüş DMG'ler desteklenmiyor.");
            if (plistBoy == 0) throw new DiskHatasi("Bu eski DMG biçimi desteklenmiyor.");
            if (plistBoy > EnBuyukPlist || plist > (ulong)f.Length) throw Bozuk();
            Boyut = (long)sektor * 512;
            foreach (var t in Tablolar(Al((long)plist, (long)plistBoy))) TabloEkle(t, (long)veri);
            parcalar.Sort((a, b) => a.Bas.CompareTo(b.Bas));
            for (int i = 1; i < parcalar.Count; i++)
                if (parcalar[i].Bas < parcalar[i - 1].Bas + parcalar[i - 1].Boy) throw Bozuk();
            if (parcalar.Count == 0) throw Bozuk();
        }

        /// <summary>resource-fork / blkx dizisindeki Data alanları.</summary>
        static IEnumerable<byte[]> Tablolar(byte[] plist)
        {
            var ayar = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using (var r = XmlReader.Create(new MemoryStream(plist), ayar))
            {
                string anahtar = "";
                int dizi = -1;                                  // blkx dizisinin derinliği
                bool var_ = r.Read();
                while (var_)
                {
                    if (r.NodeType == XmlNodeType.EndElement && r.Depth == dizi) dizi = -1;
                    if (r.NodeType == XmlNodeType.Element)
                    {
                        if (r.Name == "key") { anahtar = r.ReadElementContentAsString(); continue; }
                        if (r.Name == "array" && anahtar == "blkx" && !r.IsEmptyElement) dizi = r.Depth;
                        else if (r.Name == "data" && anahtar == "Data" && dizi >= 0)
                        {
                            yield return Convert.FromBase64String(r.ReadElementContentAsString());
                            continue;
                        }
                    }
                    var_ = r.Read();
                }
            }
        }

        void TabloEkle(byte[] t, long veri)
        {
            if (!Coz.Imza(t, 0, "mish")) throw Bozuk();
            ulong ilk = Coz.U64(t, 8), sayi = Coz.U64(t, 16), ek = Coz.U64(t, 24), sinir = (ulong)(Boyut / 512);
            uint adet = Coz.U32(t, 200);
            if (ilk > sinir || sayi > sinir - ilk || ek > (ulong)f.Length || adet > (t.Length - 204) / 40) throw Bozuk();
            var b = new Bolge { Bas = (long)ilk * 512, Boy = (long)sayi * 512 };
            b.SaglamaVar = Coz.U32(t, 64) == 2 && Coz.U32(t, 68) == 32;
            b.Saglama = Coz.U32(t, 72);
            long dolu = 0;
            for (int o = 204; o < 204 + adet * 40; o += 40)
            {
                uint tur = Coz.U32(t, o);
                if (tur == Bitis) break;
                if (tur == Yorum) continue;
                ulong bas = Coz.U64(t, o + 8), boy = Coz.U64(t, o + 16), yer = Coz.U64(t, o + 24), yerBoy = Coz.U64(t, o + 32);
                if (bas > sayi || boy > sayi - bas) throw Bozuk();
                if (boy == 0) continue;
                var p = new DmgParca { Tur = tur, Bas = (long)(ilk + bas) * 512, Boy = (long)boy * 512 };
                if (tur != Sifir && tur != Yoksay)
                {
                    if (!new[] { Ham, Adc, Zlib, Bz2, Lzfse_, Lzma }.Contains(tur))
                        throw new DiskHatasi("Bu DMG'nin sıkıştırma türü desteklenmiyor.");
                    if (yer > (ulong)f.Length || yerBoy > (ulong)f.Length) throw Bozuk();
                    p.Yer = veri + (long)ek + (long)yer;
                    p.YerBoy = (long)yerBoy;
                    if (p.Yer > f.Length - p.YerBoy || tur == Ham && p.YerBoy < p.Boy
                        || tur != Ham && (p.Boy > EnBuyukParca || p.YerBoy > EnBuyukParca)) throw Bozuk();
                }
                else if (tur == Yoksay) b.Belirsiz = true;
                parcalar.Add(p);
                dolu += p.Boy;
            }
            if (dolu != b.Boy) b.Belirsiz = true;
            if (b.Boy > 0) bolgeler.Add(b);
        }

        byte[] ParcaAc(int i)
        {
            for (var d = acik.First; d != null; d = d.Next)
                if (d.Value.Key == i) { acik.Remove(d); acik.AddLast(d); return d.Value.Value; }
            var p = parcalar[i];
            var b = Al(p.Yer, p.YerBoy);
            int boy = (int)p.Boy;
            byte[] s = p.Tur == Zlib ? Acici.Zlib(b, boy) : p.Tur == Bz2 ? Bzip2.Ac(b, boy)
                : p.Tur == Lzma ? Xz.Ac(b, boy) : p.Tur == Adc ? Acici.Adc(b, boy) : Lzfse.Ac(b, 0, boy);
            acik.AddLast(new KeyValuePair<int, byte[]>(i, s));
            while (acik.Count > 1 && (acik.Count > 8 || acik.Sum(x => (long)x.Value.Length) > EnBuyukParca)) acik.RemoveFirst();
            return s;
        }

        protected override int HamOku(long konum, byte[] tampon, int uzunluk)
        {
            int alt = 0, ust = parcalar.Count, n = 0;           // sonu konumdan büyük olan ilk parça
            while (alt < ust)
            {
                int orta = (alt + ust) / 2;
                if (parcalar[orta].Bas + parcalar[orta].Boy <= konum) alt = orta + 1; else ust = orta;
            }
            Array.Clear(tampon, 0, uzunluk);                    // tabloda olmayan yerler sıfırdır
            for (int i = alt; i < parcalar.Count && n < uzunluk; i++)
            {
                var p = parcalar[i];
                if (p.Bas > konum + n) n = (int)Math.Min(uzunluk, p.Bas - konum);
                long ic = konum + n - p.Bas;
                int al = (int)Math.Min(uzunluk - n, p.Boy - ic);
                if (al <= 0) break;
                if (p.Tur == Ham) Doldur(p.Yer + ic, tampon, n, al);
                else if (p.Tur != Sifir && p.Tur != Yoksay) Buffer.BlockCopy(ParcaAc(i), (int)ic, tampon, n, al);
                n += al;
            }
            return uzunluk;
        }

        public int BolgeSayisi { get { return bolgeler.Count; } }

        /// <summary>İmajın içindeki sağlamaları denetler, tutmazsa hata verir. Sağlaması kesin olarak tutan bölge sayısını döndürür;
        /// BolgeSayisi'ndan azsa kalanların içeriği doğrulanamamıştır.</summary>
        public int Dogrula(CancellationToken iptal, Action<string> ilerleme)
        {
            int s = 0;
            foreach (var b in bolgeler.Where(x => x.SaglamaVar))
            {
                uint c = 0;
                for (long o = 0; o < b.Boy; )
                {
                    iptal.ThrowIfCancellationRequested();
                    int al = (int)Math.Min(1 << 20, b.Boy - o);
                    c = Crc.C32(c, Oku(b.Bas + o, al), 0, al);
                    o += al;
                    ilerleme("İmajın sağlaması denetleniyor… " + Bicim.Boyut(b.Bas + o));
                }
                if (c != b.Saglama && b.Belirsiz) continue;
                if (c != b.Saglama) throw new DiskHatasi("DMG'nin sağlaması tutmuyor; dosya bozuk.");
                s++;
            }
            return s;
        }

        /// <summary>Denetimin sonucu; bütün sağlamalar tuttuysa null.</summary>
        public string Eksigi(int tutan)
        {
            return tutan > 0 && tutan == BolgeSayisi ? null : tutan == 0 ? Dil.C("DMG'nin sağlaması denetlenemedi; içindekilerin bozulmamış olduğu doğrulanamadı.")
                : Dil.C("DMG'nin {0} bölgesinden yalnızca {1} tanesinin sağlaması denetlenebildi.", BolgeSayisi, tutan);
        }

        static DiskHatasi SaltOkunur() { return new DiskHatasi("Sıkıştırılmış disk imajları salt okunurdur."); }
        protected override void HamYazmayaAc(long bas, long boyut) { throw SaltOkunur(); }
        protected override void HamYazmayiKapat() { }
        protected override void HamYaz(long konum, byte[] b, int uzunluk) { throw SaltOkunur(); }
        protected override void HamBosalt() { throw SaltOkunur(); }
        public override void Dispose() { f.Dispose(); }
    }
}
