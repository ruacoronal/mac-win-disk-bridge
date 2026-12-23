// Pencerenin görünüm yardımcıları: renk teması, dosya türleri, liste satırları, klasör seçici.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace MacWinDiskBridge
{
    static class Tema
    {
        // ad, açık, koyu
        static readonly string[,] Renkler =
        {
            { "Zemin", "#F4F6F8", "#1A1E22" }, { "Kenar", "#EAEDF1", "#14171A" },
            { "Yuzey", "#FFFFFF", "#22272C" }, { "Metin", "#1B2329", "#E9EDF0" },
            { "Soluk", "#66727D", "#98A4AE" }, { "Vurgu", "#0C7580", "#45BDC6" },
            { "VurguYazi", "#FFFFFF", "#0C2225" }, { "Cizgi", "#DCE1E6", "#30373E" },
            { "Ustu", "#DFE4E9", "#2D343A" }, { "Secim", "#D3E9EB", "#1F444A" },
            { "Kapali", "#CBD2D9", "#434C55" }, { "Uyari", "#C2620E", "#E8954A" },
            { "Tehlike", "#B3362B", "#C9483C" },
            { "UyariZemin", "#FBEEDF", "#3A2C1E" }, { "KlasorArka", "#C98A2B", "#B87F2C" },
            { "KlasorOn", "#F0B653", "#E3AA4B" }, { "Kagit", "#FFFFFF", "#2C3339" },
            { "KagitCizgi", "#CDD4DB", "#48525C" }
        };

        public static bool Koyu { get; private set; }
        /// <summary>Testler yüksek karşıtlığı Windows ayarına dokunmadan dener.</summary>
        public static Func<bool> Karsitlik = () => SystemParameters.HighContrast;

        public static void Baslat()
        {
            string a = Ayarlar.Al("theme", "");
            if (a != "") { Koyu = a == "dark"; return; }
            object d = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            Koyu = d is int && (int)d == 0;
        }

        public static void Degistir()
        {
            Koyu = !Koyu;
            Ayarlar.Yaz("theme", Koyu ? "dark" : "light");
        }

        /// <summary>Yüksek karşıtlıkta kullanıcının Windows'ta seçtiği renkler geçer.</summary>
        static Color SistemRengi(string ad)
        {
            switch (ad)
            {
                case "Metin": case "Soluk": case "Cizgi": case "KagitCizgi": case "Uyari": case "Tehlike": case "Vurgu":
                case "KlasorArka": case "KlasorOn":
                    return SystemColors.WindowTextColor;
                case "Kapali": return SystemColors.GrayTextColor;
                default: return SystemColors.WindowColor;
            }
        }

        public static void Uygula(ResourceDictionary r)
        {
            bool karsit = Karsitlik();
            // Seçili satır ve menü: zemin ile yazı birlikte değişir, çünkü sistem renkleri yalnızca çift olarak okunur.
            r["SeciliZemin"] = Dondur(karsit ? SystemColors.HighlightColor : Renk("Secim"));
            r["SeciliSoluk"] = Dondur(karsit ? SystemColors.HighlightTextColor : Renk("Soluk"));
            r["SeciliVurgu"] = Dondur(karsit ? SystemColors.HighlightTextColor : Renk("Vurgu"));
            r["MenuZemin"] = Dondur(karsit ? SystemColors.HighlightColor : Renk("Ustu"));
            r["SeciliMetin"] = Dondur(karsit ? SystemColors.HighlightTextColor : Renk("Metin"));
            for (int i = 0; i < Renkler.GetLength(0); i++)
            {
                string ad = Renkler[i, 0];
                r[ad] = Dondur(karsit ? SistemRengi(ad) : Renk(ad));
            }
        }

        static Color Renk(string ad)
        {
            for (int i = 0; i < Renkler.GetLength(0); i++)
                if (Renkler[i, 0] == ad) return (Color)ColorConverter.ConvertFromString(Renkler[i, Koyu ? 2 : 1]);
            throw new ArgumentException(ad);
        }

        static Brush Dondur(Color c)
        {
            var f = new SolidColorBrush(c);
            f.Freeze();
            return f;
        }
    }

    /// <summary>Dosya uzantısından simge, renk ve tür adı.</summary>
    class DosyaTuru
    {
        public string Simge, Ad;
        public Brush Renk;

        static readonly Dictionary<string, DosyaTuru> Turler = new Dictionary<string, DosyaTuru>(StringComparer.OrdinalIgnoreCase);
        static readonly DosyaTuru Genel = new DosyaTuru { Simge = "\uE8A5", Ad = "Dosya", Renk = Firca("#7D8A96") };

        static Brush Firca(string s)
        {
            var f = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
            f.Freeze();
            return f;
        }

        static void Ekle(string simge, string renk, string ad, string uzantilar)
        {
            var t = new DosyaTuru { Simge = simge, Ad = ad, Renk = Firca(renk) };
            foreach (string u in uzantilar.Split(' ')) Turler["." + u] = t;
        }

        static DosyaTuru()
        {
            Ekle("\uE91B", "#3E8E5A", "Görsel", "jpg jpeg png gif heic heif tif tiff bmp webp svg raw cr2 cr3 nef arw dng psd ai");
            Ekle("\uE714", "#8A55B5", "Video", "mov mp4 m4v avi mkv mts m2ts mpg mpeg webm wmv prproj fcpbundle");
            Ekle("\uE8D6", "#C24A78", "Ses", "mp3 m4a wav aif aiff flac aac ogg wma caf");
            Ekle("\uEA90", "#C0412F", "PDF belgesi", "pdf");
            Ekle("\uE8A5", "#2F6FB5", "Belge", "doc docx rtf odt pages");
            Ekle("\uE8A5", "#6B7782", "Metin", "txt md log csv json xml yaml yml ini plist strings");
            Ekle("\uE80A", "#2E8B57", "Tablo", "xls xlsx numbers ods");
            Ekle("\uE8A1", "#C9702B", "Sunum", "ppt pptx key odp");
            Ekle("\uE7B8", "#9A7431", "Arşiv", "zip rar 7z tar gz tgz bz2 xz dmg iso pkg");
            Ekle("\uE943", "#46809B", "Kod", "c h cpp cs js ts py java swift m mm sh html css php rb go rs sql");
            Ekle("\uE8D2", "#6B7782", "Yazı tipi", "ttf otf ttc woff woff2");
        }

        public static DosyaTuru Bul(string ad)
        {
            int i = ad.LastIndexOf('.');
            DosyaTuru t;
            return i > 0 && Turler.TryGetValue(ad.Substring(i), out t) ? t : Genel;
        }
    }

    /// <summary>Dosya listesindeki bir satır.</summary>
    public class Satir
    {
        public Oge O { get; private set; }
        public string Ad { get; private set; }
        public string Tarih { get; private set; }
        public string Tur { get; private set; }
        public string Boyut { get; private set; }
        public string Simge { get; private set; }
        public Brush Renk { get; private set; }
        public double Koyuluk { get; private set; }
        public Visibility KlasorGorunur { get; private set; }
        public Visibility DosyaGorunur { get; private set; }

        /// <summary>Arama sonucunda öğenin klasörü; değilse boş.</summary>
        public string Yer { get; private set; }
        public Visibility YerGorunur { get { return Yer == "" ? Visibility.Collapsed : Visibility.Visible; } }

        public Satir(Oge o, string yer = "")
        {
            O = o;
            Yer = Goster(yer);
            Ad = Goster(o.Ad);
            var t = DosyaTuru.Bul(o.Ad);
            Simge = o.Sembolik ? "\uE71B" : t.Simge;
            Renk = t.Renk;
            Tur = Dil.C(o.Klasor ? "Klasör" : o.Sembolik ? "Bağlantı" : t.Ad);
            Boyut = o.Klasor || o.Sembolik ? "" : Bicim.Boyut(o.Boyut);
            Tarih = o.Degisme == null ? "" : o.Degisme.Value.ToLocalTime().ToString("d MMM yyyy HH:mm", Dil.Kultur);
            Koyuluk = o.Ad.StartsWith(".", StringComparison.Ordinal) ? 0.55 : 1;
            KlasorGorunur = o.Klasor ? Visibility.Visible : Visibility.Collapsed;
            DosyaGorunur = o.Klasor ? Visibility.Collapsed : Visibility.Visible;
        }

        public static string Goster(string ad)
        {
            var c = ad.ToCharArray();
            for (int i = 0; i < c.Length; i++) if (c[i] < 32) c[i] = '␣';
            return new string(c);
        }

        public override string ToString() { return Ad; }        // harfle arama
        /// <summary>Ekran okuyucunun satır için söylediği.</summary>
        public string Okunus { get { return string.Join(", ", new[] { Ad, Tur, Boyut, Tarih, Yer }.Where(x => x != "")); } }
    }

    /// <summary>Kenar çubuğundaki başlık, disk veya birim.</summary>
    public class KenarOgesi
    {
        public string Ad { get; set; }
        public string Alt { get; set; }
        public string Simge { get; set; }
        public bool Baslik { get; set; }
        public bool Soluk { get; set; }
        internal DiskBilgisi Disk;
        internal Birim Birim;
        internal Oturum Oturum;
        internal KilitliBirim Kilitli;
        public string Okunus { get { return string.IsNullOrEmpty(Alt) ? Ad : Ad + ", " + Alt; } }

        public Thickness Girinti { get { return new Thickness(Birim != null || Kilitli != null ? 16 : 0, 0, 0, 0); } }
        public Visibility SimgeGorunur { get { return Baslik ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility AltGorunur { get { return string.IsNullOrEmpty(Alt) ? Visibility.Collapsed : Visibility.Visible; } }
        public FontWeight Kalinlik { get { return Baslik ? FontWeights.SemiBold : FontWeights.Normal; } }
        public double Punto { get { return Baslik ? 11.5 : 13; } }
        public double Koyuluk { get { return Baslik || Soluk ? 0.6 : 1; } }
        public override string ToString() { return Ad; }
    }

    /// <summary>Windows'un güncel klasör seçme penceresi.</summary>
    static class KlasorPenceresi
    {
        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class DosyaAcPenceresi { }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDosyaPenceresi
        {
            [PreserveSig] int Show(IntPtr sahip);
            void SetFileTypes(uint n, IntPtr l);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr o, out uint c);
            void Unadvise(uint c);
            void SetOptions(uint s);
            void GetOptions(out uint s);
            void SetDefaultFolder(IntPtr k);
            void SetFolder(IntPtr k);
            void GetFolder(out IntPtr k);
            void GetCurrentSelection(out IntPtr k);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string ad);
            void GetFileName(out IntPtr ad);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string ad);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string ad);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string ad);
            void GetResult(out IKabukOgesi o);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IKabukOgesi
        {
            void BindToHandler(IntPtr a, ref Guid b, ref Guid c, out IntPtr d);
            void GetParent(out IntPtr u);
            void GetDisplayName(uint tur, [MarshalAs(UnmanagedType.LPWStr)] out string ad);
        }

        public static string Sec(IntPtr sahip, string baslik)
        {
            var p = (IDosyaPenceresi)new DosyaAcPenceresi();
            uint s;
            p.GetOptions(out s);
            p.SetOptions(s | 0x20 | 0x40 | 0x800);      // klasör seç, yalnızca dosya sistemi, yol var olmalı
            p.SetTitle(baslik);
            if (p.Show(sahip) != 0) return null;
            IKabukOgesi o;
            p.GetResult(out o);
            string yol;
            o.GetDisplayName(0x80058000, out yol);
            return yol;
        }
    }
}
