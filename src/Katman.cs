// Sürücü harfi arka ucunun arayüzü. Pencere yalnızca bunu bilir; bugünkü arka uç Windows'un WebDAV istemcisidir.
// Başka bir arka ucun (WinFsp) tasarımı: docs/WINFSP.md
using System;
using System.Collections.Generic;

namespace MacWinDiskBridge
{
    /// <summary>Bağlı bir sürücü harfi.</summary>
    public interface ISurucu : IDisposable
    {
        char Harf { get; }
        /// <summary>Yazmak için açık tutulan dosya var mı?</summary>
        bool AcikYazma { get; }
        /// <summary>Sürücü üzerinden yapılan her değişiklikte artar.</summary>
        int Degisim { get; }
        /// <summary>Diske yazma tümüyle durdu (arka plan iş parçacığında).</summary>
        event Action<string> Hata;
        /// <summary>Tek bir dosya eklenemedi (arka plan iş parçacığında).</summary>
        event Action<string> Yuklenemedi;
        /// <summary>Harfi kaldırır; açık dosya varsa ve zorla değilse false. Ardından Dispose çağrılır.</summary>
        bool Ayir(bool zorla);
    }

    public interface ISurucuKatmani
    {
        /// <summary>Kullanılabilir harfler, en uygunu başta.</summary>
        List<char> BosHarfler();
        /// <summary>Birimi bağlar. yazici null döndürdüğü sürece sürücü salt okunurdur ve değişiklikleri reddeder.
        /// istenen '\0' ise harfi katman seçer.</summary>
        ISurucu Bagla(Birim b, Func<HfsYazici> yazici, char istenen);
        /// <summary>Önceki oturum beklenmedik biçimde kapandıysa geride kalanları düzeltir.</summary>
        void Topla();
    }

    /// <summary>localhost'taki DavSunucu ile Windows'un WebClient hizmeti.</summary>
    public class DavKatmani : ISurucuKatmani
    {
        readonly object kilit = new object();
        int bagli;          // sınırlar son sürücü de ayrılınca geri alınır

        public List<char> BosHarfler() { return SurucuHarfi.BosHarfler(); }
        public void Topla() { lock (kilit) if (bagli == 0) SurucuHarfi.SinirGeriAl(); }

        public ISurucu Bagla(Birim b, Func<HfsYazici> yazici, char istenen)
        {
            var acik = SurucuHarfi.Baglantilar();
            SurucuHarfi.OluleriKaldir(acik);
            lock (kilit)
            {
                if (bagli == 0) SurucuHarfi.SinirGenislet(acik);
                bagli++;
            }
            DavSunucu s = null;
            try
            {
                if (SurucuHarfi.YoneticiMi()) SurucuHarfi.HizmetiBaslat();
                var harfler = istenen != '\0' ? new List<char> { istenen } : SurucuHarfi.BosHarfler(acik);
                s = new DavSunucu(b, yazici);
                return new Surucu(this, s, SurucuHarfi.Bagla(harfler, s.Unc));
            }
            catch
            {
                if (s != null) s.Dispose();
                Birak();
                throw;
            }
        }

        void Birak()
        {
            lock (kilit) if (--bagli == 0) SurucuHarfi.SinirGeriAl();
        }

        class Surucu : ISurucu
        {
            readonly DavKatmani katman;
            readonly DavSunucu s;
            bool bitti;

            public Surucu(DavKatmani katman, DavSunucu s, char harf) { this.katman = katman; this.s = s; Harf = harf; }

            public char Harf { get; private set; }
            public bool AcikYazma { get { return s.AcikYazma; } }
            public int Degisim { get { return s.Degisim; } }
            public event Action<string> Hata { add { s.Hata += value; } remove { s.Hata -= value; } }
            public event Action<string> Yuklenemedi { add { s.Yuklenemedi += value; } remove { s.Yuklenemedi -= value; } }
            public bool Ayir(bool zorla) { return SurucuHarfi.Ayir(Harf, zorla); }

            public void Dispose()
            {
                if (bitti) return;
                bitti = true;
                s.Dispose();
                katman.Birak();
            }
        }
    }
}
