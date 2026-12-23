// Pencerenin yalnızca okuyan işleri: kilitli birimler, anlık görüntüler, süzgeçli arama, disk kullanımı,
// eşitleme ve kurtarma kopyası. Hiçbiri Mac diskine yazmaz.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace MacWinDiskBridge
{
    /// <summary>Kart içindeki listede bir satır.</summary>
    public class KartSecenegi
    {
        public string Ad { get; set; }
        public string Alt { get; set; }
        public string Simge { get; set; }
        public Visibility SimgeGorunur { get { return Simge == null ? Visibility.Collapsed : Visibility.Visible; } }
        internal object Deger;
        public Visibility AltGorunur { get { return string.IsNullOrEmpty(Alt) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Okunus { get { return string.IsNullOrEmpty(Alt) ? Ad : Ad + ", " + Alt; } }
        public override string ToString() { return Ad; }
    }

    public partial class Pencere
    {
        /// <summary>Testler içerikli kartı (parola, liste, süzgeç, harita) bununla doldurup yanıtlar.</summary>
        public static Func<string, FrameworkElement, Task<bool>> IcerikKancasi;
        public static Func<string, string> KayitKancasi;            // önerilen ad -> imajın yolu

        List<KilitliBirim> kilitliler = new List<KilitliBirim>();

        static bool GoruntuMu(Birim b)
        {
            var a = b as Apfs;
            return a != null && a.Goruntu != null;
        }

        /// <summary>Birimlerin anahtarlarını siler, sonra kaynağı kapatır.</summary>
        static void Kapat(Kaynak k, List<Birim> l)
        {
            foreach (var b in l.OfType<IDisposable>()) b.Dispose();
            if (k != null) k.Dispose();
        }

        void BosDurum()
        {
            if (kaynak != null && kilitliler.Count > 0)
                BosGoster(Dil.C("Disk kilitli"), Dil.C("Soldaki kilitli birime tıklayıp parolasını yazın."));
            else BosGoster(null, null);
        }

        // --- FileVault ---

        async Task KilidiAc(KilitliBirim k)
        {
            string ad = Satir.Goster(k.Ad);
            bool yanlis = false;
            while (!kapanacak && kilitliler.Contains(k))
            {
                var kutu = new PasswordBox { Style = (Style)kok.FindResource("ParolaKutusu"), MaxLength = 1024, Margin = new Thickness(52, 0, 0, 0) };
                Adlandir(kutu, "Parola veya kurtarma anahtarı");
                string m = (yanlis ? Dil.C("Parola yanlış.") + "\n\n" : "") +
                    Dil.C("Mac'teki parolayı veya kurtarma anahtarını yazın. Birim salt okunur açılır, parola kaydedilmez.") +
                    (k.Ipucu == null ? "" : "\n\n" + Dil.C("İpucu: {0}", Satir.Goster(k.Ipucu)));
                if (!await Kart(Dil.C("\"{0}\" kilitli", ad), m, yanlis, Dil.C("Kilidi aç"), true, null, kutu, kutu) || !kilitliler.Contains(k))
                {
                    kutu.Clear();
                    KenariYaz();
                    return;
                }
                Birim b = null;
                string mesaj = null;
                using (var g = kutu.SecurePassword)
                using (var p = new Parola(g))
                {
                    kutu.Clear();
                    if (p.Bos) continue;
                    mesaj = await Yurut(Dil.C("Kilit açılıyor…"), t => b = k.Ac(p, t), null);
                }
                if (b != null && (kapanacak || !kilitliler.Contains(k)))
                {
                    Kapat(null, new List<Birim> { b });
                    return;
                }
                if (kapanacak) return;
                if (mesaj != null)
                {
                    KenariYaz();
                    await Bildir(mesaj, true);
                    return;
                }
                yanlis = b == null;
                if (yanlis) continue;
                kilitliler.Remove(k);
                birimler.Add(b);
                foreach (string u in b.Uyarilar) SeriteEkle(Dil.C(u));
                SeriteEkle(Imaj.SinamaNotu("FileVault"));
                await Git(KokKonumu(b), true);
                return;
            }
        }

        // --- kart içinde liste ---

        async Task<object> Sec(string baslikMetni, string metin, string tamam, List<KartSecenegi> l)
        {
            var x = new ListBox
            {
                ItemsSource = l, SelectedIndex = 0, MaxHeight = Math.Max(140, Math.Min(440, kok.ActualHeight - 290)), Background = Brushes.Transparent, BorderThickness = new Thickness(),
                ItemContainerStyle = (Style)kok.FindResource("KartSatiri"), Margin = new Thickness(42, 0, 0, 0)
            };
            x.SetResourceReference(ForegroundProperty, "Metin");
            ScrollViewer.SetHorizontalScrollBarVisibility(x, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(x, baslikMetni);
            x.Loaded += (s, e) =>
            {
                var ilk = x.ItemContainerGenerator.ContainerFromIndex(0) as UIElement;
                if (ilk != null) ilk.Focus();           // ok tuşları hemen çalışsın
            };
            x.MouseDoubleClick += (s, e) =>
            {
                if (ItemsControl.ContainerFromElement(x, (DependencyObject)e.OriginalSource) != null) KartBitir(true);
            };
            if (!await Kart(baslikMetni, metin, false, tamam, true, null, x, x, 540)) return null;
            var o = x.SelectedItem as KartSecenegi;
            return o == null ? null : o.Deger;
        }

        // --- APFS anlık görüntüleri ---

        async Task GoruntuSec()
        {
            var a = yer == null ? null : yer.B as Apfs;
            if (Mesgul || a == null || GoruntuMu(a)) return;
            List<AnlikGoruntu> l = null;
            var mesaj = await Yurut(Dil.C("Anlık görüntüler okunuyor…"), t => l = a.Goruntuler(), null);
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            if (l.Count == 0) { await Bildir(Dil.C("Bu birimde anlık görüntü yok."), false); return; }
            Func<AnlikGoruntu, string> tarih = g => g.Zaman == null ? "" : g.Zaman.Value.ToLocalTime().ToString("d MMM yyyy HH:mm", Dil.Kultur);
            var g0 = (AnlikGoruntu)await Sec(Dil.C("Anlık görüntüler"), Dil.C("Diskin o andaki hâli salt okunur açılır; dosyaları oradan kopyalayabilirsiniz."),
                Dil.C("Aç"), l.OrderByDescending(g => g.Zaman).Select(g => new KartSecenegi { Ad = Satir.Goster(g.Ad), Alt = tarih(g), Deger = g }).ToList());
            if (g0 == null || !birimler.Contains(a)) return;
            string ad = a.Ad + " (" + (g0.Zaman == null ? g0.Ad : tarih(g0)) + ")";
            var acik = birimler.FirstOrDefault(b => GoruntuMu(b) && b.Ad == ad && ((Apfs)b).Goruntu.Ad == g0.Ad);
            if (acik != null) { await Git(KokKonumu(acik), true); return; }
            Apfs y = null;
            mesaj = await Yurut(Dil.C("Anlık görüntü açılıyor…"), t => { y = a.GoruntuAc(g0); y.Ad = ad; }, null);
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            if (!birimler.Contains(a)) return;
            birimler.Insert(birimler.IndexOf(a) + 1, y);
            SeriteEkle(Imaj.SinamaNotu(Dil.C("Anlık görüntü")));
            await Git(KokKonumu(y), true);
        }

        // --- süzgeçli arama ---

        /// <summary>Başlıklı seçenek sırası; ilki seçilidir. Seçilen düğmenin Tag'i süzgece uygulanır.</summary>
        StackPanel Secenekler(string baslikMetni, params object[] l)
        {
            var p = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var b = new TextBlock { Text = Dil.C(baslikMetni), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            b.SetResourceReference(TextBlock.ForegroundProperty, "Soluk");
            var w = new WrapPanel();
            for (int i = 0; i < l.Length; i += 2)
            {
                var r = new RadioButton
                {
                    Content = l[i], Tag = l[i + 1], GroupName = baslikMetni, IsChecked = i == 0, Style = (Style)kok.FindResource("Secenek")
                };
                AutomationProperties.SetName(r, Dil.C(baslikMetni) + ": " + l[i]);
                w.Children.Add(r);
            }
            p.Children.Add(b);
            p.Children.Add(w);
            return p;
        }

        async Task SuzgecleAra()
        {
            if (Mesgul || yer == null) return;
            Func<Action<AramaSuzgeci>, Action<AramaSuzgeci>> a = x => x;
            var turler = new List<object> { Dil.C("Tümü"), a(s => { }) };
            foreach (string t in new[] { "Görsel", "Video", "Ses", "PDF belgesi", "Belge", "Tablo", "Sunum", "Metin", "Arşiv", "Kod", "Klasör" })
            {
                string tur = t;
                turler.Add(Dil.C(t));
                turler.Add(a(s => s.Tur = tur));
            }
            const long MB = 1 << 20;
            var bugun = DateTime.Today;
            var icerik_ = new StackPanel { Margin = new Thickness(52, 0, 0, 0) };
            var ad = new TextBox { Style = (Style)kok.FindResource("Kutu"), Padding = new Thickness(9, 0, 9, 0), Text = arama.Text.Trim() };
            Adlandir(ad, "Adında geçen (boş olabilir)");
            var adBaslik = new TextBlock { Text = Dil.C("Adında geçen (boş olabilir)"), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            adBaslik.SetResourceReference(TextBlock.ForegroundProperty, "Soluk");
            icerik_.Children.Add(adBaslik);
            icerik_.Children.Add(ad);
            icerik_.Children.Add(Secenekler("Tür", turler.ToArray()));
            icerik_.Children.Add(Secenekler("Boyut", Dil.C("Tümü"), a(s => { }), "≥ 10 MB", a(s => s.EnAz = 10 * MB), "≥ 100 MB", a(s => s.EnAz = 100 * MB),
                "≥ 1 GB", a(s => s.EnAz = 1024 * MB), "≤ 1 MB", a(s => s.EnCok = MB)));
            icerik_.Children.Add(Secenekler("Değiştirilme", Dil.C("Tümü"), a(s => { }),
                Dil.C("Son 7 gün"), a(s => s.Sonra = bugun.AddDays(-7).ToUniversalTime()),
                Dil.C("Son 30 gün"), a(s => s.Sonra = bugun.AddDays(-30).ToUniversalTime()),
                Dil.C("Son 1 yıl"), a(s => s.Sonra = bugun.AddYears(-1).ToUniversalTime()),
                Dil.C("1 yıldan eski"), a(s => s.Once = bugun.AddYears(-1).ToUniversalTime())));
            if (!await Kart(Dil.C("Tüm diskte ara"), "", false, Dil.C("Ara"), true, null, icerik_, ad, 620)) return;
            var z = new AramaSuzgeci { Metin = ad.Text.Trim() };
            foreach (var r in icerik_.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<WrapPanel>())
                .SelectMany(w => w.Children.OfType<RadioButton>()).Where(r => r.IsChecked == true))
                ((Action<AramaSuzgeci>)r.Tag)(z);
            if (z.Dar || z.Metin != "") await Ara(z);
        }

        // --- PDF önizlemesi ---

        async Task PdfGoster()
        {
            var s = Secilenler();
            if (s.Count != 1 || yer == null || onizlemeIptal == null) return;
            int no = onizlemeNo;
            var b = yer.B;
            var o = s[0];
            var t = onizlemeIptal.Token;
            var dugme = Al<Button>("BilgiPdf");
            dugme.IsEnabled = false;
            Onizleme z = null;
            try { z = await Task.Run(() => Onizleme.Pdf(b, o, t)); }
            catch (Exception) { }                       // iptal veya bu arada kapanan disk
            dugme.IsEnabled = true;
            if (z != null && no == onizlemeNo) OnizlemeGoster(z);
        }

        // --- disk kullanımı ---

        const int EnCokKare = 40;

        static string Oran(long n, long toplam) { return Bicim.Boyut(n) + ", " + Dil.Yuzde(toplam <= 0 ? 0 : (int)(n * 100.0 / toplam)); }

        async Task KullanimGoster()
        {
            if (Mesgul || yer == null) return;
            var birim = yer.B;
            var diskKoku = KokKonumu(birim);
            Kullanim k = null;
            long n = 0;
            string son = "", metin = Dil.C("Klasörler ölçülüyor…");
            var mesaj = await Yurut(metin, t => k = Kullanim.Topla(diskKoku, t, (a, y) => { n = a; son = y; }),
                () => { islemMetin.Text = metin + "  " + Satir.Goster(son); islemSag.Text = Dil.C("{0} dosya", n); });
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }

            const double En = 796, Boy = 330;
            var acik = k.Kok;
            bool buyukler = false;
            var tuval = new Canvas { Width = En, Height = Boy };
            var ust = new Button { Style = (Style)kok.FindResource("Dugme"), Tag = "\uE74A", Content = Dil.C("Üst klasör") };
            var buyuk = new Button { Style = (Style)kok.FindResource("Dugme"), Tag = "\uE8CB", Content = Dil.C("En büyük dosyalar"), Margin = new Thickness() };
            var ozet = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 8, 0) };
            AutomationProperties.SetLiveSetting(ozet, AutomationLiveSetting.Polite);
            Action<KullanimDugum> ciz = null;
            ciz = d =>
            {
                acik = d;
                ust.IsEnabled = d.Ust != null;
                ozet.Text = (d.Ust == null ? Satir.Goster(d.Ad) : Satir.Goster(d.Yer.Yol)) + "  ·  " + Bicim.Boyut(d.Boyut) + "  ·  " + Dil.C("{0} dosya", d.Dosya);
                tuval.Children.Clear();
                var l = d.Alt.Where(x => x.Boyut > 0).Select(x => new { x.Ad, x.Boyut, Dugum = x }).ToList();
                if (d.Dogrudan > 0) l.Add(new { Ad = Dil.C("Bu klasördeki dosyalar"), Boyut = d.Dogrudan, Dugum = (KullanimDugum)null });
                l = l.OrderByDescending(x => x.Boyut).ToList();
                if (l.Count > EnCokKare)
                {
                    var artan = l.Skip(EnCokKare - 1).ToList();
                    l = l.Take(EnCokKare - 1).Concat(new[] { new { Ad = Dil.C("Diğer {0} klasör", artan.Count), Boyut = artan.Aggregate(0L, (n0, x) => Kullanim.Topla(n0, x.Boyut)), Dugum = (KullanimDugum)null } })
                        .OrderByDescending(x => x.Boyut).ToList();
                }
                var yerler = Kullanim.Yerlestir(l.Select(x => x.Boyut).ToList(), En, Boy);
                for (int i = 0; i < yerler.Count; i++)
                {
                    var x = l[i];
                    var r = yerler[i];
                    string ad = Satir.Goster(x.Ad), oran = Oran(x.Boyut, d.Boyut);
                    var b = new Button { Style = (Style)kok.FindResource("Kare"), Width = r.Width, Height = r.Height, ToolTip = ad + "\n" + oran };
                    AutomationProperties.SetName(b, ad + ", " + oran);
                    if (x.Dugum == null) b.SetResourceReference(BackgroundProperty, "Zemin");
                    if (r.Width > 64 && r.Height > 28)
                        b.Content = new TextBlock { Text = r.Height > 46 ? ad + "\n" + Bicim.Boyut(x.Boyut) : ad, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                    b.Click += (s, e) => { if (x.Dugum != null) { ciz(x.Dugum); if (tuval.Children.Count > 0) tuval.Children[0].Focus(); } else KartBitir(true); };
                    Canvas.SetLeft(b, r.X);
                    Canvas.SetTop(b, r.Y);
                    tuval.Children.Add(b);
                }
            };
            ust.Click += (s, e) => { if (acik.Ust != null) ciz(acik.Ust); if (tuval.Children.Count > 0) tuval.Children[0].Focus(); };
            buyuk.Click += (s, e) => { buyukler = true; KartBitir(true); };
            var satir = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(buyuk, Dock.Right);
            satir.Children.Add(ust);
            satir.Children.Add(buyuk);
            satir.Children.Add(ozet);
            var hepsi = new StackPanel();
            hepsi.Children.Add(satir);
            hepsi.Children.Add(tuval);
            ciz(k.Kok);
            string not = k.Okunamayan == 0 ? "" : Dil.C("{0} klasör okunamadığı için sayılmadı.", k.Okunamayan);
            if (!await Kart(Dil.C("Disk kullanımı"), not, false, Dil.C("Bu klasörü aç"), true, null, hepsi, kartTamam, En + 50)) return;
            if (!birimler.Contains(birim)) return;      // kart açıkken disk çıkarılmış
            if (!buyukler) { await Git(acik.Yer, true); return; }
            await Git(new Konum { B = birim, Ust = diskKoku, Ad = Dil.C("En büyük dosyalar"), Kilitli = true, Sonuclar = k.Buyukler }, true);
            BoyutaGoreSirala();
        }

        // --- bilgisayara eşitleme ---

        async Task Esitle()
        {
            if (Mesgul || yer == null) return;
            var s = Secilenler();
            var k = yer;
            if (s.Count == 1 && s[0].Klasor)
                k = (yer.Sonuclar == null ? yer : yer.Sonuclar.First(x => x.O == s[0]).Yer).Alt(s[0]);
            else if (yer.Sonuclar != null) return;
            string hedef = KlasorSec(Dil.C("\"{0}\" klasörünün içindekiler hangi klasöre eşitlensin?", Satir.Goster(k.Ad))), son = "";
            if (string.IsNullOrEmpty(hedef)) return;
            bool dogrula = Ayarlar.Acik("verify", true);
            EsitlemePlani p = null;
            string metin = Dil.C("Klasörler karşılaştırılıyor…");
            var mesaj = await Yurut(metin, t =>
            {
                p = new Esitleyici(k.B, hedef, dogrula, t, y => son = y).Planla(k.Cnid);
                long bos = HedefYeri.BosYer(hedef);
                if (p.Bayt > bos) throw new DiskHatasi(Dil.C("Hedefte yeterli yer yok. Gereken: {0}, boş: {1}.", Bicim.Boyut(p.Bayt), Bicim.Boyut(bos)));
            }, () => islemMetin.Text = metin + "  " + Satir.Goster(son));
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }

            int yeni = p.Yeni.Count, degisen = p.Degisen.Count;
            var r = new StringBuilder(Dil.C("{0} yeni, {1} değişen, {2} aynı dosya. Kopyalanacak: {3}.", yeni, degisen, p.Ayni, Bicim.Boyut(p.Bayt)));
            int sonra = p.Degisen.Count(x => x.HedefYeni);
            if (degisen > 0) r.Append("\n" + Dil.C("Değişen dosyaların bilgisayardaki eski hâli \"{0}\" klasöründe saklanır.", Esitleyici.EskiKlasoru));
            if (sonra > 0) r.Append("\n" + Dil.C("Bunlardan {0} tanesi bilgisayarda daha sonra değiştirilmiş.", sonra));
            r.Append("\n" + Dil.C("Bilgisayarda hiçbir dosya silinmez, Mac diskine hiçbir şey yazılmaz."));
            Func<EsitlemePlani.Dosya, KeyValuePair<string, string>> goster = x => new KeyValuePair<string, string>(x.Yol, Bicim.Boyut(x.O.Boyut));
            Dok(r, Dil.C("Değişen"), p.Degisen.Select(goster).ToList());
            Dok(r, Dil.C("Yeni"), p.Yeni.Select(goster).ToList());
            Dok(r, Dil.C("Eşitlenemeyecekler"), p.Sorunlar);
            Dok(r, Dil.C("Atlananlar"), p.Atlanan);
            Dok(r, Dil.C("Kopyalanmayacak Mac bilgileri"), p.EkKayip);
            if (yeni + degisen + p.Klasorler.Count == 0)
            {
                await Kart(Dil.C("Eşitlenecek yeni bir şey yok"), r.ToString(), p.Sorunlar.Count > 0, null, false, null);
                return;
            }
            if (!await Kart(Dil.C("Eşitleme önizlemesi"), r.ToString(), false, Dil.C("Eşitle"), true, null, null, kartTamam, 600) || !birimler.Contains(k.B)) return;

            Esitleyici e = null;
            mesaj = await Yurut(Dil.C("Eşitleniyor…"), t =>
            {
                e = new Esitleyici(k.B, hedef, dogrula, t, y => son = y);
                e.Uygula(p);
            }, () => { if (e != null) Ilerleme(e.Sonuc, Math.Max(1, p.Bayt), son); });
            if (kapanacak) return;
            r = new StringBuilder(e == null ? "" : Dil.C("{0} dosya kopyalandı ({1}).", e.Sonuc.Dosya, Bicim.Boyut(e.Sonuc.Bayt)));
            if (e != null && e.Sonuc.Dogrulanan > 0) r.Append(" " + Dil.C("{0} dosya SHA-256 ile doğrulandı.", e.Sonuc.Dogrulanan));
            if (e != null && e.Eskiler != null) r.Append("\n" + Dil.C("Eski sürümler: {0}", Path.Combine(hedef, e.Eskiler)));
            if (mesaj != null) r.Append("\n\n" + Dil.C("Yeniden eşitlediğinizde kaldığı yerden sürer."));
            if (e != null) Dok(r, Dil.C("Kopyalanamayanlar"), e.Sonuc.Hatalar);
            Dok(r, Dil.C("Eşitlenemeyecekler"), p.Sorunlar);
            if (e != null) Dok(r, Dil.C("Kopyalandı, ancak Mac'e özgü ek bilgisi alınmadı"), e.Sonuc.EkKayip);
            await Kart(mesaj ?? Dil.C("Eşitleme bitti"), r.ToString(), mesaj != null || e.Sonuc.Hatalar.Count + p.Sorunlar.Count > 0, null, false, null);
        }

        // --- kurtarma kopyası ---

        class KopyaKaynagi
        {
            public Func<Kaynak> Ac;
            public int Disk = -1;
            public long Bas, Boyut;
            public string Ad;
        }

        async Task KurtarmaKopyasiAl()
        {
            if (Mesgul || YazmaAcik) return;
            var l = new List<KartSecenegi>();
            var k0 = kaynak;
            int no0 = acikDisk;
            var imaj = k0 as IImaj;
            Action<DiskBilgisi> diskEkle = d => l.Add(new KartSecenegi
            {
                Simge = "\uEDA2", Ad = "Disk " + d.No + "  ·  " + Dil.C(d.Model), Alt = Dil.C("Bütün disk") + "  ·  " + Bicim.Boyut(d.Boyut) + (d.Mac == null ? "" : "  ·  " + d.Mac),
                Deger = new KopyaKaynagi { Ac = () => new DiskKaynagi(d.No), Disk = d.No, Boyut = d.Boyut, Ad = "disk-" + d.No }
            });
            foreach (var d in diskListesi.Where(x => x.No == no0 && x.No < WinDisk.Sanal)) diskEkle(d);
            if (k0 != null && !(k0 is WinKaynagi))
            {
                List<Bolum> bolumler = null;
                if (await Yurut(Dil.C("Disk okunuyor…"), t => bolumler = Bolum.Bul(k0), null) != null || kapanacak || kaynak != k0) bolumler = new List<Bolum>();
                Func<Kaynak> ac = no0 >= 0 ? (Func<Kaynak>)(() => new DiskKaynagi(no0)) : () => Imaj.Ac(imaj.Yol);
                if (no0 < 0 && imaj != null)
                    l.Add(new KartSecenegi
                    {
                        Ad = k0.Ad, Alt = Dil.C("Bütün imaj") + "  ·  " + Bicim.Boyut(k0.Boyut),
                        Deger = new KopyaKaynagi { Ac = ac, Boyut = k0.Boyut, Ad = Path.GetFileNameWithoutExtension(k0.Ad) + "-kopya" }
                    });
                if (no0 >= 0 || imaj != null)
                    foreach (var b in bolumler)
                        l.Add(new KartSecenegi
                        {
                            Ad = Dil.C("Bölüm {0}", b.No), Alt = Dil.C(b.Tur) + "  ·  " + Bicim.Boyut(b.Boyut),
                            Deger = new KopyaKaynagi { Ac = ac, Disk = no0, Bas = b.Bas, Boyut = b.Boyut, Ad = (no0 >= 0 ? "disk-" + no0 : Path.GetFileNameWithoutExtension(k0.Ad)) + "-" + b.No }
                        });
            }
            foreach (var d in diskListesi.Where(x => x.No != no0 && x.No < WinDisk.Sanal).OrderBy(x => x.Mac == null)) diskEkle(d);
            if (kapanacak) return;
            if (l.Count == 0) { await Bildir(Dil.C("Kopyalanacak disk yok. Önce bir disk takın veya imaj açın."), false); return; }
            var c = (KopyaKaynagi)await Sec(Dil.C("Kurtarma kopyası"),
                Dil.C("Disk sektör sektör imaj dosyasına alınır; okunamayan yerler atlanıp sonra yeniden denenir. Diske hiçbir şey yazılmaz."), Dil.C("Devam"), l);
            if (c == null) return;
            string yol_ = KayitSec(Kopyalayici.GuvenliAd(c.Ad) + ".img");
            if (string.IsNullOrEmpty(yol_)) return;

            KurtarmaKopyasi x_ = null;
            string adim = "";
            var mesaj = await Yurut(Dil.C("Disk açılıyor…"), t =>
            {
                using (var k = c.Ac())
                using (var y = new KurtarmaKopyasi(k, c.Disk, c.Bas, c.Boyut, yol_, t))
                {
                    y.Ilerleme = (o, m) => adim = m;
                    x_ = y;
                    y.Calistir();
                }
            }, () =>
            {
                if (x_ == null) return;
                islemCubuk.IsIndeterminate = false;
                islemCubuk.Value = 1000.0 * x_.Alinan / x_.Boyut;
                islemMetin.Text = Dil.C(adim);
                islemSag.Text = Bicim.Boyut(x_.Alinan) + " / " + Bicim.Boyut(x_.Boyut) + "   " + Dil.Yuzde((int)islemCubuk.Value / 10);
            });
            if (kapanacak) return;
            if (x_ == null) { await Bildir(mesaj, true); return; }
            string sonuc = mesaj != null ? Dil.C("{0} alındı. Aynı dosyayı yeniden seçerseniz kaldığı yerden sürer.", Bicim.Boyut(x_.Alinan))
                : x_.Kalan == 0 ? Dil.C("Diskin her yeri okundu.")
                : Dil.C("{0} okunamadı; bu yerler imajda sıfırla dolu. Yeniden denemek için aynı dosyayı seçin.", Bicim.Boyut(x_.Kalan));
            if (mesaj == null) sonuc += "\n\nSHA-256: " + x_.Sha256;
            await Kart(mesaj ?? Dil.C("Kurtarma kopyası bitti"), sonuc, mesaj != null || x_.Kalan > 0, null, false, null);
        }

        string KayitSec(string ad)
        {
            HarfleriBildir();
            if (KayitKancasi != null) return KayitKancasi(ad);
            var d = new SaveFileDialog
            {
                Title = Dil.C("İmaj nereye kaydedilsin? Yarım kalan kopyayı sürdürmek için onu seçin."), FileName = ad, OverwritePrompt = false,
                Filter = Dil.C("Disk imajları") + "|*.img"
            };
            return d.ShowDialog(this) == true ? d.FileName : null;
        }
    }
}
