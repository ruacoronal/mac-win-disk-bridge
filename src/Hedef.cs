// Kopyanın yazılacağı klasörün gerçekte nerede olduğunu bulur: kısayol klasörleri (junction), subst harfleri
// ve ağ sürücüleri çözülerek kaynak diskin kendisine veya programın bağladığı Mac sürücüsüne yazma engellenir.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MacWinDiskBridge
{
    public static class HedefYeri
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string ad, uint erisim, uint paylasim, IntPtr g, uint acma, uint bayrak, IntPtr s);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder ad, uint boy, uint bicim);

        /// <summary>Testler gerçek aygıt numarası yerine bunu kullanır.</summary>
        public static Func<string, int> AygitNoKancasi;
        /// <summary>Testler çözülemeyen bir yolu veya bağlı sürücüyü bununla taklit eder.</summary>
        public static Func<string, string> YolKancasi;

        /// <summary>Programın Mac disklerine bağladığı sürücü harfleri; pencere günceller.</summary>
        public static volatile string MacHarfleri = "";

        static DiskHatasi MacSurucusu() { return new DiskHatasi("Hedef klasör Mac diskinin sürücüsünde. Bilgisayarda bir klasör seçin."); }
        static DiskHatasi Anlasilamadi() { return new DiskHatasi("Hedefin hangi diskte olduğu anlaşılamadı. Başka bir klasör seçin."); }

        static bool MacHarfi(string yol) { return yol.Length > 1 && yol[1] == ':' && MacHarfleri.IndexOf(char.ToUpperInvariant(yol[0])) >= 0; }

        static string GercekYol(string klasor, uint bicim)
        {
            using (var h = CreateFileW(Kopyalayici.UzunYol(klasor), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var s = new StringBuilder(33000);
                uint n = GetFinalPathNameByHandleW(h, s, (uint)s.Capacity, bicim);
                return n == 0 || n >= s.Capacity ? null : s.ToString();
            }
        }

        /// <summary>Var olan klasör Mac diskine açılan sürücüdeyse hata verir. kaynakDisk ≥ 0 ise o fiziksel diskteki
        /// bütün bölümler de reddedilir. Gerçekte nerede olduğu anlaşılamayan klasör hiçbir durumda kabul edilmez.</summary>
        public static void Denetle(string klasor, int kaynakDisk)
        {
            if (MacHarfi(Path.GetFullPath(klasor))) throw MacSurucusu();
            if (!Directory.Exists(Kopyalayici.UzunYol(klasor))) throw new DiskHatasi("Hedef klasör bulunamadı.");
            string dos = (YolKancasi != null ? YolKancasi(klasor) : GercekYol(klasor, 0)) ?? "", ag = "\\\\?\\UNC\\";
            if (dos == "") throw Anlasilamadi();
            if (dos.StartsWith(ag, StringComparison.OrdinalIgnoreCase))
            {
                string sunucu = dos.Substring(ag.Length).Split('\\')[0];
                if (sunucu.StartsWith("localhost@", StringComparison.OrdinalIgnoreCase) || sunucu.StartsWith("127.", StringComparison.Ordinal))
                    throw MacSurucusu();
                // Bu bilgisayarın kendi paylaşımı kaynak diskin üzerinde olabilir.
                if (kaynakDisk >= 0 && (sunucu.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                    || sunucu.Split('.')[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)))
                    throw Anlasilamadi();
                return;
            }
            if (dos.StartsWith("\\\\?\\", StringComparison.Ordinal) && MacHarfi(dos.Substring(4))) throw MacSurucusu();
            if (kaynakDisk < 0) return;
            int no;
            if (AygitNoKancasi != null) no = AygitNoKancasi(klasor);
            else
            {
                string birim = GercekYol(klasor, 1);        // \\?\Volume{...}\klasör
                int son = birim == null ? -1 : birim.IndexOf('}');
                no = son < 0 ? -1 : DiskKaynagi.AygitNo(birim.Substring(0, son + 1));
            }
            if (no < 0) throw Anlasilamadi();
            if (no == kaynakDisk) throw new DiskHatasi("Hedef, kopyalanan diskin üzerinde. Başka bir disk seçin.");
        }

        public static long BosYer(string klasor)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(klasor))).AvailableFreeSpace; }
            catch (Exception) { return long.MaxValue; }     // ağ yolu: bilinmiyor
        }
    }
}
