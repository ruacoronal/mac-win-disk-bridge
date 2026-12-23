// Yeni sürüm denetimi. Yalnızca kullanıcı açarsa, günde en çok bir kez GitHub'ın sürüm listesini okur;
// hiçbir şey indirmez veya kurmaz, bilgisayar ya da diskler hakkında bilgi göndermez.
using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MacWinDiskBridge
{
    public static class Guncelleme
    {
        public const string Sayfa = "https://github.com/ruacoronal/mac-win-disk-bridge/releases";
        const string Liste = "https://api.github.com/repos/ruacoronal/mac-win-disk-bridge/releases?per_page=10";

        /// <summary>Testler internet yerine bunu kullanır.</summary>
        public static Func<string> Getir = Indir;

        static string Indir()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(Liste);
            r.UserAgent = "MacWinDiskBridge";
            r.Timeout = r.ReadWriteTimeout = 8000;
            r.AllowAutoRedirect = false;
            using (var y = r.GetResponse())
            using (var s = y.GetResponseStream())
            {
                var m = new MemoryStream();
                var b = new byte[8192];
                for (int n; (n = s.Read(b, 0, b.Length)) > 0 && m.Length < 1 << 20; ) m.Write(b, 0, n);
                return Encoding.UTF8.GetString(m.ToArray());
            }
        }

        /// <summary>Listedeki en yüksek sürüm bu programdan yeniyse onu, değilse null döndürür.</summary>
        public static string Yeni(string json, string simdiki)
        {
            Version enYeni = new Version(simdiki);
            string s = null;
            foreach (Match m in Regex.Matches(json ?? "", "\"tag_name\"\\s*:\\s*\"v(\\d{1,4}\\.\\d{1,4}\\.\\d{1,4})\""))
            {
                var v = new Version(m.Groups[1].Value);
                if (v > enYeni) { enYeni = v; s = m.Groups[1].Value; }
            }
            return s;
        }

        /// <summary>Denetim açıksa ve bugün yapılmadıysa sorar. Bağlantı yoksa sessizce null döner.</summary>
        public static string Denetle(DateTime bugun)
        {
            string gun = bugun.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!Ayarlar.Acik("updates", false) || Ayarlar.Al("update_day", "") == gun) return null;
            try
            {
                Ayarlar.Yaz("update_day", gun);     // önce: başarısız deneme de o günün denemesidir
                return Yeni(Getir(), Uygulama.Surum);
            }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
        }
    }
}
