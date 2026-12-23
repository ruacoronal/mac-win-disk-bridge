// Pencerenin Windows birimlerindeki işleri: ekleme, kopyalama, adlandırma, silme.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MacWinDiskBridge
{
    partial class Pencere
    {
        async Task WinDegistir(string metin, Action<WinBirim> is_, string secilecek)
        {
            var b = Win;
            var mesaj = await Yurut(metin, t => is_(b), null);
            if (kapanacak) return;
            await Tazele(mesaj == null ? secilecek : null);
            if (mesaj != null) await Bildir(mesaj, true);
        }

        async Task WinKopyala(Func<string[]> yollar, Func<string> hedef, Func<Task> sonra)
        {
            WinKopyalayici k = null;
            long toplam = 0;
            string sonYol = "";
            bool dogrula = Ayarlar.Acik("verify", true);
            var mesaj = await Yurut(Dil.C("Boyut hesaplanıyor…"), t =>
            {
                string h = hedef();
                var l = yollar();
                var x = new WinKopyalayici(t, y => sonYol = y) { Dogrula = dogrula };
                long n = x.BoyutHesapla(l), bos = BosYer(h);
                if (n > bos) throw new DiskHatasi(Dil.C("Hedefte yeterli yer yok. Gereken: {0}, boş: {1}.", Bicim.Boyut(n), Bicim.Boyut(bos)));
                toplam = Math.Max(1, n);
                k = x;
                x.Kopyala(l, h);
            }, () => { if (k != null) Ilerleme(k.Sonuc, toplam, sonYol); });
            if (kapanacak) return;
            await sonra();
            if (k == null) await Bildir(mesaj, true); else await KopyaOzeti(mesaj, k.Sonuc);
        }

        Task WinEkle(string[] yollar)
        {
            var b = Win;
            uint c = yer.Cnid;
            return WinKopyala(() => yollar, () => b.EklemeYeri(c), () => Tazele(Path.GetFileName(yollar[0].TrimEnd('\\'))));
        }

        async Task WinIndir(List<Oge> ogeler)
        {
            string hedef = KlasorSec(Dil.C("Dosyalar nereye kopyalansın?"));
            if (string.IsNullOrEmpty(hedef)) return;
            await WinKopyala(() => ogeler.Select(o => ((WinOge)o).Yol).ToArray(), () => { HedefYeri.Denetle(hedef, -1); return hedef; }, () => Task.FromResult(0));
        }

        async Task WinSil(List<Oge> s)
        {
            var b = Win;
            string engel = s.Select(b.Engel).FirstOrDefault(x => x != null);
            if (engel != null) { await Bildir(Dil.C(engel), true); return; }
            string ne = s.Count == 1 ? "\"" + Satir.Goster(s[0].Ad) + "\"" : Dil.C("{0} seçili öğe", s.Count);
            if (!(b.KutuVar
                ? await Onayla(Dil.C("{0} silinsin mi?", ne), Dil.C("Geri Dönüşüm Kutusu'na taşınır."), Dil.C("Sil"))
                : await Onayla(Dil.C("{0} kalıcı olarak silinsin mi?", ne), Dil.C("Bu sürücünün Geri Dönüşüm Kutusu yok; silinenler geri alınamaz."), Dil.C("Kalıcı olarak sil")))) return;
            await WinDegistir(Dil.C("Siliniyor…"), x => x.Sil(s), null);
        }

        void WinGezgin()
        {
            string y = Win == null || Mesgul ? null : Win.GezginYolu(yer.Sonuclar == null ? yer.Cnid : Birim.Kok);
            if (y == null) return;
            try { DosyaAc(y); }
            catch (DiskHatasi) { }
        }
    }
}
