// Program kimliği ve kullanıcı ayarları (settings.ini: her satırda ad=değer).
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace MacWinDiskBridge
{
    public static class Uygulama
    {
        public const string Ad = "Mac+Win Disk Bridge";
        public const string Surum = "0.9.0";
    }

    public static class Ayarlar
    {
        static readonly string Yerel = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        /// <summary>Testler kullanıcının ayarlarına dokunmamak için değiştirir.</summary>
        public static string Klasor = Path.Combine(Yerel, "MacWinDiskBridge");
        /// <summary>0.4 ve öncesinin (DiskKöprü) klasörü; yarım kalmış yazma kayıtları orada olabilir.</summary>
        public static string EskiKlasor = Path.Combine(Yerel, "DiskKopru");

        static Dictionary<string, string> degerler;

        static string Dosya { get { return Path.Combine(Klasor, "settings.ini"); } }

        static Dictionary<string, string> Degerler
        {
            get
            {
                if (degerler != null) return degerler;
                degerler = new Dictionary<string, string>();
                try
                {
                    if (File.Exists(Dosya))
                        foreach (var s in File.ReadAllLines(Dosya))
                        {
                            int i = s.IndexOf('=');
                            if (i > 0) degerler[s.Substring(0, i).Trim()] = s.Substring(i + 1).Trim();
                        }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return degerler;
            }
        }

        public static string Al(string ad, string yoksa)
        {
            string d;
            return Degerler.TryGetValue(ad, out d) ? d : yoksa;
        }

        public static bool Acik(string ad, bool yoksa) { return Al(ad, yoksa ? "1" : "0") == "1"; }

        public static void Yaz(string ad, string deger)
        {
            Degerler[ad] = deger;
            try
            {
                Directory.CreateDirectory(Klasor);
                var l = new List<string>();
                foreach (var x in Degerler) l.Add(x.Key + "=" + x.Value);
                File.WriteAllLines(Dosya, l);
            }
            catch (IOException) { }                     // ayar kaydedilemezse program yine çalışır
            catch (UnauthorizedAccessException) { }
        }

        public static void Yaz(string ad, bool deger) { Yaz(ad, deger ? "1" : "0"); }
    }
}
