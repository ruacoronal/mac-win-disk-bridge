// Ses ve video dosyalarının başlığından süre, boyut ve biçim bilgisi; ikili plist'in metin hâli.
// Yalnızca başlıklar okunur, içerik çözülmez. Her sayı güvenilmez sayılıp sınırlanır.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace MacWinDiskBridge
{
    class MedyaBilgisi
    {
        /// <summary>(konum, uzunluk) → baytlar; dosya sonunda kısa dönebilir.</summary>
        readonly Func<long, int, byte[]> oku;
        readonly long boyut;
        double sure;
        int en, yuk, kanal;
        double hiz;
        string goruntu, ses;

        MedyaBilgisi(Func<long, int, byte[]> oku, long boyut) { this.oku = oku; this.boyut = boyut; }

        /// <summary>Tanınan bilgiler satır satır; hiçbiri bulunamazsa null.</summary>
        public static string Al(Func<long, int, byte[]> oku, long boyut)
        {
            var m = new MedyaBilgisi(oku, boyut);
            var b = oku(0, 16);
            if (b.Length < 12) return null;
            if (Coz.Imza(b, 0, "RIFF") && Coz.Imza(b, 8, "WAVE")) m.Wav();
            else if (Coz.Imza(b, 0, "FORM") && (Coz.Imza(b, 8, "AIFF") || Coz.Imza(b, 8, "AIFC"))) m.Aiff();
            else if (Coz.Imza(b, 0, "fLaC")) m.Flac();
            else if (Coz.Imza(b, 4, "ftyp") || Coz.Imza(b, 4, "moov") || Coz.Imza(b, 4, "mdat") || Coz.Imza(b, 4, "wide")
                || Coz.Imza(b, 4, "free") || Coz.Imza(b, 4, "skip")) m.Mp4();
            else if (Coz.Imza(b, 0, "ID3") || b[0] == 0xFF && (b[1] & 0xE0) == 0xE0) m.Mp3(b);
            return m.Yaz();
        }

        string Yaz()
        {
            var s = new List<string>();
            if (sure > 0 && sure < 1e7)
            {
                var t = TimeSpan.FromSeconds(Math.Round(sure));
                s.Add(Dil.C("Süre: {0}", t.TotalHours >= 1 ? (int)t.TotalHours + t.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture)
                    : t.ToString(@"m\:ss", CultureInfo.InvariantCulture)));
            }
            if (en > 0 && yuk > 0) s.Add(Dil.C("Görüntü: {0}", en + " × " + yuk + (goruntu == null ? "" : ", " + goruntu)));
            if (ses != null || hiz > 0)
            {
                var p = new List<string>();
                if (ses != null) p.Add(ses);
                if (hiz >= 1000 && hiz < 1e7) p.Add((hiz / 1000).ToString("0.###", Dil.Kultur) + " kHz");
                if (kanal > 0 && kanal < 256) p.Add(Dil.C("{0} kanal", kanal));
                if (p.Count > 0) s.Add(Dil.C("Ses: {0}", string.Join(", ", p)));
            }
            return s.Count == 0 ? null : string.Join("\n", s);
        }

        void Wav()
        {
            long o = 12, hizi = 0;
            for (int i = 0; i < 1000 && o <= boyut - 8; i++)
            {
                var b = oku(o, 24);
                if (b.Length < 8) return;
                long boy = Coz.K32(b, 4);
                if (Coz.Imza(b, 0, "fmt ") && b.Length == 24)
                {
                    int tur = BitConverter.ToUInt16(b, 8);
                    ses = tur == 1 || tur == 3 || tur == 0xFFFE ? "PCM " + BitConverter.ToUInt16(b, 22) + " bit" : "WAV";
                    kanal = BitConverter.ToUInt16(b, 10);
                    hiz = Coz.K32(b, 12);
                    hizi = Coz.K32(b, 16);
                }
                else if (Coz.Imza(b, 0, "data"))
                {
                    if (hizi > 0) sure = (double)Math.Min(boy, boyut - o - 8) / hizi;
                    return;
                }
                o += 8 + boy + (boy & 1);
            }
        }

        void Aiff()
        {
            long o = 12;
            for (int i = 0; i < 1000 && o <= boyut - 8; i++)
            {
                var b = oku(o, 26);
                if (b.Length < 8) return;
                long boy = Coz.U32(b, 4);
                if (Coz.Imza(b, 0, "COMM") && b.Length == 26)
                {
                    kanal = Coz.U16(b, 8);
                    int us = (Coz.U16(b, 16) & 0x7FFF) - 16383 - 31;       // 80 bitlik kayan sayının üst yarısı yeter
                    hiz = Coz.U32(b, 18) * Math.Pow(2, us);
                    if (hiz >= 1) sure = Coz.U32(b, 10) / hiz;
                    ses = "AIFF " + Coz.U16(b, 14) + " bit";
                    return;
                }
                o += 8 + boy + (boy & 1);
            }
        }

        void Flac()
        {
            var b = oku(8, 18);
            if (b.Length < 18) return;
            ulong x = Coz.U64(b, 10);
            hiz = x >> 44;
            kanal = (int)(x >> 41 & 7) + 1;
            ses = "FLAC " + ((int)(x >> 36 & 31) + 1) + " bit";
            if (hiz > 0) sure = (x & 0xFFFFFFFFF) / hiz;
        }

        void Mp3(byte[] b)
        {
            long o = 0;
            if (Coz.Imza(b, 0, "ID3")) o = 10 + ((b[6] & 127) << 21 | (b[7] & 127) << 14 | (b[8] & 127) << 7 | b[9] & 127);
            b = oku(o, 4096);
            int i = 0;
            while (i < b.Length - 4 && !(b[i] == 0xFF && (b[i + 1] & 0xE6) == 0xE2 && (b[i + 2] >> 4) % 15 != 0 && (b[i + 2] >> 2 & 3) != 3)) i++;
            if (i >= b.Length - 4) return;
            int surum = b[i + 1] >> 3 & 3;                  // 3: MPEG-1, 2: MPEG-2, 0: MPEG-2.5
            if (surum == 1) return;
            int kbit = (surum == 3 ? new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 }
                : new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 })[b[i + 2] >> 4];
            hiz = new[] { 44100, 48000, 32000 }[b[i + 2] >> 2 & 3] / (surum == 3 ? 1 : surum == 2 ? 2 : 4);
            bool tek = b[i + 3] >> 6 == 3;
            kanal = tek ? 1 : 2;
            ses = "MP3";
            int x = i + 4 + (surum == 3 ? tek ? 17 : 32 : tek ? 9 : 17);
            if (x + 12 <= b.Length && (Coz.Imza(b, x, "Xing") || Coz.Imza(b, x, "Info")) && (b[x + 7] & 1) != 0)
                sure = Coz.U32(b, x + 8) * (surum == 3 ? 1152.0 : 576.0) / hiz;
            else sure = (boyut - o) * 8.0 / (kbit * 1000);  // sabit hızlı dosya
        }

        // --- MP4 / QuickTime ---

        const int MoovSinir = 32 << 20;

        void Mp4()
        {
            long o = 0;
            for (int i = 0; i < 2000 && o <= boyut - 8; i++)
            {
                var b = oku(o, 16);
                if (b.Length < 8) return;
                ulong boy = Coz.U32(b, 0);
                if (boy == 1 && b.Length == 16) boy = Coz.U64(b, 8);
                if (boy == 0) boy = (ulong)(boyut - o);
                if (boy < 8 || boy > (ulong)(boyut - o)) return;
                if (Coz.Imza(b, 4, "moov"))
                {
                    if (boy > MoovSinir) return;
                    var m = oku(o, (int)boy);
                    Kutular(m, 8, m.Length, 0);
                    return;
                }
                o += (long)boy;
            }
        }

        string iz;          // okunan izin türü: "vide", "soun"
        double izEn, izYuk;

        void Kutular(byte[] b, int o, int son, int kat)
        {
            while (o <= son - 8)
            {
                uint boy = Coz.U32(b, o);
                if (boy < 8 || boy > son - o) return;
                int ic = o + 8, bit = o + (int)boy;
                string ad = Encoding.ASCII.GetString(b, o + 4, 4);
                switch (ad)
                {
                    case "mvhd":
                        bool uzun = ic < bit && b[ic] == 1;
                        double olcek = Coz.U32(b, ic + (uzun ? 20 : 12));
                        double n = uzun ? Coz.U64(b, ic + 24) : Coz.U32(b, ic + 16);
                        if (olcek > 0) sure = n / olcek;
                        break;
                    case "trak":
                        iz = null;
                        izEn = izYuk = 0;
                        if (kat < 8) Kutular(b, ic, bit, kat + 1);
                        break;
                    case "tkhd":
                        int y = ic + (ic < bit && b[ic] == 1 ? 88 : 76);
                        izEn = Coz.U32(b, y) / 65536.0;
                        izYuk = Coz.U32(b, y + 4) / 65536.0;
                        break;
                    case "hdlr":
                        string tur = Encoding.ASCII.GetString(Coz.Kes(b, ic + 8, 4));
                        if (tur == "vide" || tur == "soun") iz = tur;
                        break;
                    case "mdia":
                    case "minf":
                    case "stbl":
                        if (kat < 8) Kutular(b, ic, bit, kat + 1);
                        break;
                    case "stsd":
                        if (Coz.U32(b, ic + 4) > 0 && ic + 16 <= bit) Tanim(b, ic + 8);
                        break;
                }
                o = bit;
            }
        }

        void Tanim(byte[] b, int o)
        {
            string kod = Encoding.ASCII.GetString(Coz.Kes(b, o + 4, 4));
            if (iz == "vide" && en == 0)
            {
                goruntu = KodAdi(kod);
                en = (int)Math.Min(izEn, 100000);
                yuk = (int)Math.Min(izYuk, 100000);
                if (en == 0 || yuk == 0) { en = Coz.U16(b, o + 32); yuk = Coz.U16(b, o + 34); }
            }
            else if (iz == "soun" && ses == null)
            {
                ses = KodAdi(kod);
                kanal = Coz.U16(b, o + 24);
                hiz = Coz.U32(b, o + 32) / 65536.0;
            }
        }

        static string KodAdi(string k)
        {
            switch (k)
            {
                case "avc1": case "avc3": return "H.264";
                case "hvc1": case "hev1": return "HEVC (H.265)";
                case "av01": return "AV1";
                case "mp4v": return "MPEG-4";
                case "jpeg": return "Motion JPEG";
                case "apch": case "apcn": case "apcs": case "apco": return "ProRes 422";
                case "ap4h": case "ap4x": return "ProRes 4444";
                case "mp4a": return "AAC";
                case "alac": return "Apple Lossless";
                case "ac-3": return "AC-3";
                case "sowt": case "twos": case "lpcm": case "in24": return "PCM";
            }
            return k.All(c => c > 32 && c < 127) ? k : null;
        }
    }

    /// <summary>İkili plist'i okunur metne çevirir.</summary>
    class IkiliPlist
    {
        const int EnCokHarf = 64 << 10, EnCokKat = 40;
        readonly byte[] b;
        readonly long[] yer;
        readonly int basvuru;
        readonly StringBuilder s = new StringBuilder();

        public static bool Mi(byte[] b) { return Coz.Imza(b, 0, "bplist0"); }

        public static string Metin(byte[] b)
        {
            var p = new IkiliPlist(b);
            p.Yaz((int)Coz.U64(b, b.Length - 16), 0);
            return p.s.Length >= EnCokHarf ? p.s.ToString(0, EnCokHarf) + "\n…" : p.s.ToString();
        }

        IkiliPlist(byte[] b)
        {
            this.b = b;
            if (b.Length < 40) throw Bozuk();
            int konumBoy = b[b.Length - 26];
            basvuru = b[b.Length - 25];
            ulong adet = Coz.U64(b, b.Length - 24), kok = Coz.U64(b, b.Length - 16), tablo = Coz.U64(b, b.Length - 8);
            if (konumBoy < 1 || konumBoy > 8 || basvuru < 1 || basvuru > 8 || adet == 0 || kok >= adet || tablo >= (ulong)b.Length
                || adet > ((ulong)b.Length - tablo) / (ulong)konumBoy) throw Bozuk();
            yer = new long[adet];
            for (int i = 0; i < yer.Length; i++)
            {
                yer[i] = (long)Sayi((long)tablo + (long)i * konumBoy, konumBoy);
                if (yer[i] < 8 || yer[i] >= b.Length) throw Bozuk();
            }
        }

        static DiskHatasi Bozuk() { return new DiskHatasi("Kayıt beklenenden kısa (bozuk birim)."); }

        ulong Sayi(long o, int boy)
        {
            if (o < 0 || o > b.Length - boy) throw Bozuk();
            ulong x = 0;
            for (int i = 0; i < boy; i++) x = x << 8 | b[o + i];
            return x;
        }

        void Yaz(int no, int kat)
        {
            // Aynı nesneye çok kez başvurup metni üstel büyüten dosya burada durur.
            if (s.Length >= EnCokHarf) return;
            if (kat > EnCokKat) { s.Append("…"); return; }
            if (no < 0 || no >= yer.Length) throw Bozuk();
            long o = yer[no];
            int tur = b[o] >> 4, n = b[o] & 15;
            o++;
            if (n == 15 && (tur == 4 || tur == 5 || tur == 6 || tur >= 10))
            {
                int boy = 1 << (b[Math.Min(o, b.Length - 1)] & 15);
                if (boy > 8) throw Bozuk();
                ulong x = Sayi(o + 1, boy);
                if (x > (ulong)b.Length) throw Bozuk();
                n = (int)x;
                o += 1 + boy;
            }
            switch (tur)
            {
                case 0: s.Append(n == 8 ? "false" : n == 9 ? "true" : "null"); break;
                case 1:
                    if (n > 4) throw Bozuk();
                    s.Append(n == 4 ? ((long)Sayi(o + 8, 8)).ToString(CultureInfo.InvariantCulture)
                        : n == 3 ? ((long)Sayi(o, 8)).ToString(CultureInfo.InvariantCulture) : Sayi(o, 1 << n).ToString(CultureInfo.InvariantCulture));
                    break;
                case 2: s.Append(Kesirli(o, n).ToString("R", CultureInfo.InvariantCulture)); break;
                case 3:
                    double t = Kesirli(o, 3);
                    s.Append(t > -6e10 && t < 1e11 ? new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToString("yyyy-MM-dd HH:mm:ss'Z'",
                        CultureInfo.InvariantCulture) : "?");
                    break;
                case 4:
                    Coz.Kes(b, (int)o, n);
                    s.Append("<" + BitConverter.ToString(b, (int)o, Math.Min(n, 32)).Replace("-", " ").ToLowerInvariant()
                        + (n > 32 ? " … " + n + " B" : "") + ">");
                    break;
                case 5: s.Append(Encoding.ASCII.GetString(Coz.Kes(b, (int)o, n))); break;
                case 6: s.Append(Encoding.BigEndianUnicode.GetString(Coz.Kes(b, (int)o, n * 2))); break;
                case 8: s.Append(Sayi(o, n + 1).ToString(CultureInfo.InvariantCulture)); break;
                case 10:
                case 12:
                    for (int i = 0; i < n && s.Length < EnCokHarf; i++) { Satir(kat); s.Append("- "); Yaz(Basvuru(o, i), kat + 1); }
                    if (n == 0) s.Append("[]");
                    break;
                case 13:
                    for (int i = 0; i < n && s.Length < EnCokHarf; i++)
                    {
                        Satir(kat);
                        Yaz(Basvuru(o, i), EnCokKat);
                        s.Append(": ");
                        Yaz(Basvuru(o, (long)n + i), kat + 1);
                    }
                    if (n == 0) s.Append("{}");
                    break;
                default: throw Bozuk();
            }
        }

        double Kesirli(long o, int n)
        {
            if (n == 2) return BitConverter.ToSingle(BitConverter.GetBytes((uint)Sayi(o, 4)), 0);
            if (n == 3) return BitConverter.Int64BitsToDouble((long)Sayi(o, 8));
            throw Bozuk();
        }

        int Basvuru(long o, long i)
        {
            if (s.Length >= EnCokHarf) return 0;
            ulong x = Sayi(o + i * basvuru, basvuru);
            return x < (ulong)yer.Length ? (int)x : -1;
        }

        void Satir(int kat)
        {
            if (s.Length > 0) s.Append('\n');
            s.Append(' ', kat * 2);
        }
    }
}
