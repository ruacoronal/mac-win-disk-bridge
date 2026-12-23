// Windows WebClient hizmetinin dosya ve klasör sınırları: sürücü bağlıyken genişletilir, sonra eski değerine döner.
// Kurulum programı da kullanır; kaldırırken yarım kalmış bir genişletmeyi geri alır.
using System;
using System.Globalization;
using System.Threading;
using Microsoft.Win32;

namespace MacWinDiskBridge
{
    public class WebClientSinir
    {
        public const long GenisDosya = 0xFFFFFFFF, GenisKlasor = 100000000;
        const string DosyaAdi = "FileSizeLimitInBytes", KlasorAdi = "FileAttributesLimitInBytes", Deger = "WebClientLimits";

        // Testler gerçek kayıt defterine dokunmamak için değiştirir.
        public RegistryKey Kok = Registry.LocalMachine;
        public string Hizmet = @"SYSTEM\CurrentControlSet\Services\WebClient\Parameters";
        public string Program = @"SOFTWARE\MacWinDiskBridge";
        public string Isaret = @"Global\MacWinDiskBridge-Limits";

        Mutex kullanim;

        long Oku(string ad)
        {
            using (var k = Kok.OpenSubKey(Hizmet))
            {
                object d = k == null ? null : k.GetValue(ad);
                return d is int ? (uint)(int)d : 0;
            }
        }

        void Koy(long dosya, long klasor)
        {
            using (var k = Kok.OpenSubKey(Hizmet, true))
            {
                if (k == null) return;
                Koy(k, DosyaAdi, dosya);
                Koy(k, KlasorAdi, klasor);
            }
        }

        static void Koy(RegistryKey k, string ad, long d)
        {
            if (d == 0) k.DeleteValue(ad, false);       // önceden yoktu
            else k.SetValue(ad, unchecked((int)d), RegistryValueKind.DWord);
        }

        /// <summary>Sınırları genişletir; hizmetin yeniden başlaması gerekiyorsa true.</summary>
        public bool Genislet()
        {
            if (kullanim == null) kullanim = new Mutex(false, Isaret);
            long dosya = Oku(DosyaAdi), klasor = Oku(KlasorAdi);
            if (dosya == GenisDosya && klasor >= 20000000) return false;
            using (var k = Kok.CreateSubKey(Program))
                if (k.GetValue(Deger) == null)          // eski değer, yarım kalmış genişletmenin üzerine yazılmaz
                    k.SetValue(Deger, dosya.ToString(CultureInfo.InvariantCulture) + "," + klasor.ToString(CultureInfo.InvariantCulture));
            Koy(GenisDosya, GenisKlasor);
            return true;
        }

        bool BaskasiKullaniyor()
        {
            Mutex m;
            try
            {
                if (!Mutex.TryOpenExisting(Isaret, out m)) return false;
                m.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException) { return true; }
        }

        /// <summary>Eski değerleri yerine koyar. Başka bir oturumdaki kopya sınırı kullanıyorsa ona bırakır.
        /// "onceki": 0.6.1'in kullanıcı ayarlarında tuttuğu değer. Geri alındıysa veya iş yoksa true.</summary>
        public bool GeriAl(string onceki)
        {
            if (kullanim != null) { kullanim.Dispose(); kullanim = null; }
            if (BaskasiKullaniyor()) return false;
            string s;
            using (var k = Kok.OpenSubKey(Program)) s = k == null ? null : k.GetValue(Deger) as string;
            var p = (s ?? onceki ?? "").Split(',');
            long dosya, klasor;
            if (p.Length != 2 || !long.TryParse(p[0], out dosya) || !long.TryParse(p[1], out klasor)) return true;
            // Değer bu arada başka biri tarafından değiştirildiyse onun kararı korunur.
            if (Oku(DosyaAdi) == GenisDosya && Oku(KlasorAdi) == GenisKlasor) Koy(dosya, klasor);
            Kok.DeleteSubKeyTree(Program, false);
            return true;
        }
    }
}
