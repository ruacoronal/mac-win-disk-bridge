// "Araçlar" ekranı ve ondan açılan işler. Hepsi Mac diskini yalnızca okur.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace MacWinDiskBridge
{
    public partial class Pencere
    {
        /// <summary>Araçların çalışacağı klasör: seçili tek klasör, yoksa açık klasör; arama sonuçlarında bütün disk.</summary>
        Konum AracYeri()
        {
            var s = Secilenler();
            if (s.Count == 1 && s[0].Klasor)
                return (yer.Sonuclar == null ? yer : yer.Sonuclar.First(x => x.O == s[0]).Yer).Alt(s[0]);
            return yer.Sonuclar == null ? yer : KokKonumu(yer.B);
        }

        async Task AraclariAc()
        {
            if (Mesgul) return;
            var l = new List<KartSecenegi>();
            Action<string, string, string, Func<Task>> ekle_ = (simge, ad, alt, is_) =>
                l.Add(new KartSecenegi { Simge = simge, Ad = Dil.C(ad), Alt = Dil.C(alt), Deger = is_ });
            if (yer != null)
            {
                ekle_("\uE91B", "Fotoğraf ve videoları topla", "Hepsini bilgisayarda yıl ve ay klasörlerine kopyalar", FotolariTopla);
                ekle_("\uE895", "Klasörü eşitle", "Bilgisayara yalnızca yeni ve değişen dosyaları kopyalar", Esitle);
                ekle_("\uE9D5", "Kopyayı doğrula", "Bilgisayardaki kopyayı Mac'tekiyle dosya dosya karşılaştırır", KopyayiDogrula);
                ekle_("\uE8C8", "Yinelenen dosyaları bul", "İçeriği aynı olan dosyaları listeler", YinelenenleriBul);
                ekle_("\uEB05", "Disk kullanımı", "Neyin ne kadar yer kapladığını ve en büyük dosyaları gösterir", KullanimGoster);
                ekle_("\uE9F9", "Dosya listesini kaydet", "Excel'de açılabilen bir CSV dosyası oluşturur", ListeyiKaydet);
                if (yer.B is Apfs && !GoruntuMu(yer.B)) ekle_("\uE81C", "Anlık görüntüler", "Diskin önceki hâllerini açar", GoruntuSec);
                if (!YazmaAcik && Win == null) ekle_("\uE73E", "Diski denetle", "Disk yapısında hata arar, onarım yapmaz", Denetle);
            }
            if (!YazmaAcik) ekle_("\uE74E", "Kurtarma kopyası", "Bozulan bir diski sektör sektör imaj dosyasına alır", KurtarmaKopyasiAl);
            if (l.Count == 0) return;
            string nerede = yer == null ? "" : Dil.C("Çalışacağı yer: {0}", Satir.Goster(AracYeri().Yol == "" ? yer.B.Ad : AracYeri().Yol)) + "\n";
            var c = (Func<Task>)await Sec(Dil.C("Araçlar"), nerede + Dil.C("Hepsi diski yalnızca okur."), Dil.C("Başlat"), l);
            if (c != null) await c();
        }

        // --- yinelenen dosyalar ---

        async Task YinelenenleriBul()
        {
            if (Mesgul || yer == null) return;
            var k = AracYeri();
            var y = new Yinelenen();
            var mesaj = await Yurut(Dil.C("Yinelenen dosyalar aranıyor…"), t => y.Bul(k, t), () =>
            {
                islemSag.Text = Dil.C("{0} dosya", y.Taranan);
                if (y.Okunacak <= 0) return;
                islemCubuk.IsIndeterminate = false;
                islemCubuk.Value = Math.Min(1000, 1000.0 * y.Okunan / y.Okunacak);
                islemSag.Text += "   " + Dil.Yuzde((int)islemCubuk.Value / 10);
            });
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            string okunamayan = y.Okunamayan == 0 ? "" : "\n\n" + Dil.C("{0} dosya veya klasör okunamadı, karşılaştırılmadı.", y.Okunamayan);
            if (y.Gruplar.Count == 0)
            {
                await Kart(Dil.C("Yinelenen dosya yok"), Dil.C("{0} dosya karşılaştırıldı.", y.Taranan) + okunamayan, false, null, false, null);
                return;
            }
            var r = new StringBuilder(Dil.C("{0} dosyanın birden çok kopyası var. Birer tane kalsa {1} boşalır.", y.Gruplar.Count, Bicim.Boyut(y.Fazla)));
            if (k.B is Apfs) r.Append(" " + Dil.C("APFS'de aynı diskteki kopyalar ortak yer kullanabilir; kazanç daha az olabilir."));
            if (y.Gruplar.Sum(g => g.Count) > DiskArama.Sinir) r.Append(" " + Dil.C("Listede ilk {0} dosya gösterilir.", DiskArama.Sinir));
            r.Append(okunamayan);
            foreach (var g in y.Gruplar.Take(50))
            {
                r.Append("\n\n" + Dil.C("{0} kopya, her biri {1}", g.Count, Bicim.Boyut(g[0].O.Boyut)));
                foreach (var x in g.Take(10)) r.Append("\n• " + Satir.Goster(x.Yer.Yol + "/" + x.O.Ad));
                if (g.Count > 10) r.Append("\n… +" + (g.Count - 10));
            }
            if (y.Gruplar.Count > 50) r.Append("\n\n… +" + (y.Gruplar.Count - 50));
            if (!await Kart(Dil.C("Yinelenen dosyalar"), r.ToString(), false, Dil.C("Listede göster"), true, null, null, kartTamam, 600) || !birimler.Contains(k.B)) return;
            await Git(new Konum
            {
                B = k.B, Ust = KokKonumu(k.B), Ad = Dil.C("Yinelenen dosyalar"), Kilitli = true,
                Sonuclar = y.Gruplar.SelectMany(g => g).Take(DiskArama.Sinir).ToList()
            }, true);
            BoyutaGoreSirala();
        }

        void BoyutaGoreSirala()
        {
            siraSutun = 3;
            siraTers = true;
            SutunlariYaz();
            ListeyiGoster(null);
        }

        // --- fotoğraf ve videolar ---

        async Task FotolariTopla()
        {
            if (Mesgul || yer == null) return;
            var k = AracYeri();
            string hedef = KlasorSec(Dil.C("Fotoğraf ve videolar hangi klasörde toplansın?")), son = "";
            if (string.IsNullOrEmpty(hedef)) return;
            bool dogrula = Ayarlar.Acik("verify", true), basladi = false;
            FotoToplama f = null;
            var mesaj = await Yurut(Dil.C("Fotoğraf ve videolar aranıyor…"), t =>
            {
                f = new FotoToplama(k.B, hedef, dogrula, t, y => son = y);
                f.Tara(k);
                long bos = HedefYeri.BosYer(hedef);
                // Yeniden çalıştırmada dosyaların çoğu zaten hedeftedir; yer yetmezse kopyalama sırasında anlaşılır.
                if (f.Toplam > bos && !Directory.EnumerateFileSystemEntries(hedef).Any())
                    throw new DiskHatasi(Dil.C("Hedefte yeterli yer yok. Gereken: {0}, boş: {1}.", Bicim.Boyut(f.Toplam), Bicim.Boyut(bos)));
                basladi = true;
                f.Kopyala();
            }, () => { if (basladi) Ilerleme(f.Sonuc, Math.Max(1, f.Toplam), son); });
            if (kapanacak) return;
            if (!basladi) { await Bildir(mesaj, true); return; }
            if (f.Fotograf + f.VideoSayisi + f.Sonuc.Atlanan.Count == 0 && mesaj == null) { await Bildir(Dil.C("Burada fotoğraf veya video bulunamadı."), false); return; }
            var r = new StringBuilder(Dil.C("{0} fotoğraf ve {1} video bulundu.", f.Fotograf, f.VideoSayisi) + "\n" +
                Dil.C("{0} dosya kopyalandı ({1}).", f.Sonuc.Dosya, Bicim.Boyut(f.Sonuc.Bayt)));
            if (f.Sonuc.Dogrulanan > 0) r.Append(" " + Dil.C("{0} dosya SHA-256 ile doğrulandı.", f.Sonuc.Dogrulanan));
            if (f.Sonuc.Ayni > 0) r.Append(" " + Dil.C("{0} dosya hedefte zaten vardı.", f.Sonuc.Ayni));
            if (f.TarihiDosyadan > 0) r.Append("\n" + Dil.C("{0} dosyada çekim tarihi yok; dosya tarihi kullanıldı.", f.TarihiDosyadan));
            if (f.Okunamayan > 0) r.Append("\n" + Dil.C("{0} klasör okunamadı.", f.Okunamayan));
            if (mesaj != null) r.Append("\n\n" + Dil.C("Aynı klasörü yeniden seçerseniz kaldığı yerden sürer."));
            Dok(r, Dil.C("Atlananlar"), f.Sonuc.Atlanan);
            Dok(r, Dil.C("Kopyalanamayanlar"), f.Sonuc.Hatalar);
            Dok(r, Dil.C("Kopyalandı, ancak Mac'e özgü ek bilgisi alınmadı"), f.Sonuc.EkKayip);
            await Kart(mesaj ?? Dil.C("Fotoğraf ve videolar toplandı"), r.ToString(), mesaj != null || f.Okunamayan + f.Sonuc.Hatalar.Count > 0, null, false, null);
        }

        // --- kopya doğrulama ---

        async Task KopyayiDogrula()
        {
            if (Mesgul || yer == null) return;
            var k = AracYeri();
            string secilen = KlasorSec(Dil.C("\"{0}\" klasörünün bilgisayardaki kopyası hangisi?", Satir.Goster(k.Ad))), son = "", kopya = secilen;
            if (string.IsNullOrEmpty(secilen)) return;
            KopyaDenetimi d = null;
            var mesaj = await Yurut(Dil.C("Kopya karşılaştırılıyor…"), t =>
            {
                kopya = KopyaDenetimi.KopyaYeri(k, secilen);
                d = new KopyaDenetimi(t, y => son = y);
                d.Denetle(k, kopya);
            }, () => { islemMetin.Text = Satir.Goster(son); if (d != null) islemSag.Text = Bicim.Boyut(d.Bayt); });
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            var r = new StringBuilder(Dil.C("{0} dosyanın içeriği aynı ({1}).", d.Ayni, Bicim.Boyut(d.Bayt)) + "\n" + Dil.C("Karşılaştırılan klasör: {0}", kopya));
            Dok(r, Dil.C("Farklı"), d.Farkli);
            Dok(r, Dil.C("Kopyada olmayan"), d.Eksik);
            Dok(r, Dil.C("Okunamayan"), d.Okunamayan);
            Dok(r, Dil.C("Karşılaştırılmayan"), d.Karsilastirilmayan);
            Dok(r, Dil.C("Kopyada olmayan Mac bilgileri"), d.EkEksik);
            await Kart(Dil.C(d.Tam ? "Dosya içerikleri aynı" : "Kopya Mac'tekiyle aynı değil"), r.ToString(), !d.Tam, null, false, null);
        }

        // --- dosya listesi ---

        async Task ListeyiKaydet()
        {
            if (Mesgul || yer == null) return;
            var k = AracYeri();
            HarfleriBildir();
            string yol_, ad = Kopyalayici.GuvenliAd(k.Ad) + ".csv", son = "";
            if (KayitKancasi != null) yol_ = KayitKancasi(ad);
            else
            {
                var p = new SaveFileDialog { Title = Dil.C("Dosya listesini kaydet"), FileName = ad, Filter = "CSV|*.csv" };
                yol_ = p.ShowDialog(this) == true ? p.FileName : null;
            }
            if (string.IsNullOrEmpty(yol_)) return;
            long n = 0;
            int okunamayan = 0;
            var mesaj = await Yurut(Dil.C("Liste hazırlanıyor…"), t => n = DosyaListesi.Yaz(k, yol_, t, (a, y) => { n = a; son = y; }, out okunamayan),
                () => { islemMetin.Text = Satir.Goster(son); islemSag.Text = Dil.C("{0} öğe", n); });
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            await Kart(Dil.C("Liste kaydedildi"), Dil.C("{0} öğe", n) + "\n" + yol_ +
                (okunamayan == 0 ? "" : "\n\n" + Dil.C("{0} klasör okunamadı.", okunamayan)), okunamayan > 0, null, false, null);
        }
    }
}
