using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle(MacWinDiskBridge.Uygulama.Ad)]
[assembly: AssemblyProduct(MacWinDiskBridge.Uygulama.Ad)]
[assembly: AssemblyInformationalVersion(MacWinDiskBridge.Uygulama.Surum)]
[assembly: AssemblyDescription("Mac (HFS+, APFS) disk access for Windows")]
[assembly: AssemblyVersion("0.6.1.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace MacWinDiskBridge
{
    static class Program
    {
        [STAThread]
        static void Main(string[] arg)
        {
            SurucuHarfi.SinirGeriAl();      // önceki oturum beklenmedik biçimde kapandıysa
            var u = new Application();
            u.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true;       // yarım bırakmak yerine bildir; disk işlemleri kendi içinde korunur
                MessageBox.Show(e.Exception.Message, Uygulama.Ad, MessageBoxButton.OK, MessageBoxImage.Error);
            };
            u.Run(new Pencere(arg.Length > 0 ? arg[0] : null));
        }
    }

    public class Pencere : Window
    {
        // Testler iletişim kutularını bunlarla değiştirir; null ise gerçek pencere açılır.
        public static Func<string, string, bool> SoruKancasi;       // (başlık, metin) -> onay
        public static Func<string, string, string> AdKancasi;       // (başlık, eski ad) -> yeni ad
        public static Func<string, string> KlasorKancasi;
        public static Func<string[]> DosyaKancasi;
        public static Func<List<char>, char> HarfKancasi;
        public static Action<string> DosyaAc = SurucuHarfi.DosyaAc;
        public static Func<List<DiskBilgisi>> DiskKancasi;          // ekran görüntüleri için kurgusal diskler
        public static Action<char> GezginAc = h =>
        {
            try { SurucuHarfi.GezginAc(h); }
            catch (DiskHatasi) { }      // sürücü yine de bağlıdır
        };

        readonly FrameworkElement kok;
        readonly Button geri, ileri, indir, ekle, adlandir, sil, surucu, diger, yenile, temaDugmesi, dilDugmesi, buyut,
            iptalDugme, bosDugme, kartTamam, kartVazgec;
        readonly CheckBox yazma;
        readonly TextBox arama, kartKutu;
        readonly ListBox diskler;
        readonly ListView liste;
        readonly TextBlock baslik, durum, islemMetin, islemSag;
        readonly ProgressBar islemCubuk;
        readonly StackPanel yol;
        readonly DispatcherTimer aygitSaati = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        readonly DispatcherTimer baglantiSaati = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly SemaphoreSlim kutuSirasi = new SemaphoreSlim(1);

        readonly string baslangic;
        List<DiskBilgisi> diskListesi = new List<DiskBilgisi>();
        List<Birim> birimler = new List<Birim>();
        Kaynak kaynak;
        int acikDisk = -1;
        volatile HfsYazici yazici;
        Konum yer;
        readonly Stack<Konum> geriYigin = new Stack<Konum>(), ileriYigin = new Stack<Konum>();
        List<Oge> icerik = new List<Oge>();
        int siraSutun;
        bool siraTers, secimSessiz, kapanacak;
        CancellationTokenSource iptal;
        TaskCompletionSource<bool> kartSonucu;

        DavSunucu sunucu;
        char harf;
        int gorulenDegisim, sonDegisim;
        CancellationTokenSource onizlemeIptal;
        int onizlemeNo;

        public bool Mesgul { get; private set; }

        T Al<T>(string ad) where T : class { return (T)kok.FindName(ad); }

        public Pencere(string baslangic)
        {
            this.baslangic = baslangic;
            var d = typeof(Pencere).Assembly;
            using (var s = d.GetManifestResourceStream("Arayuz.xaml")) kok = (FrameworkElement)XamlReader.Load(s);
            using (var s = d.GetManifestResourceStream("app.ico"))
            {
                var b = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Icon = b.Frames.OrderByDescending(x => x.PixelWidth).First();
            }
            Content = kok;
            Al<Image>("Marka").Source = Icon;
            geri = Al<Button>("Geri"); ileri = Al<Button>("Ileri"); indir = Al<Button>("Indir");
            ekle = Al<Button>("Ekle"); adlandir = Al<Button>("Adlandir"); sil = Al<Button>("Sil");
            surucu = Al<Button>("Surucu"); diger = Al<Button>("Diger"); yenile = Al<Button>("Yenile");
            temaDugmesi = Al<Button>("TemaDugmesi"); dilDugmesi = Al<Button>("DilDugmesi"); buyut = Al<Button>("Buyut");
            iptalDugme = Al<Button>("Iptal"); bosDugme = Al<Button>("BosDugme");
            kartTamam = Al<Button>("KartTamam"); kartVazgec = Al<Button>("KartVazgec");
            yazma = Al<CheckBox>("Yazma"); arama = Al<TextBox>("Arama"); kartKutu = Al<TextBox>("KartKutu");
            diskler = Al<ListBox>("Diskler"); liste = Al<ListView>("Liste"); yol = Al<StackPanel>("Yol");
            baslik = Al<TextBlock>("Baslik"); durum = Al<TextBlock>("Durum");
            islemMetin = Al<TextBlock>("IslemMetin"); islemSag = Al<TextBlock>("IslemSag");
            islemCubuk = Al<ProgressBar>("IslemCubuk");

            Width = 1180;
            Height = 740;
            MinWidth = 940;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
            });
            foreach (var x in new UIElement[] { geri, ileri, arama, Al<Button>("Kucult"), buyut, Al<Button>("Kapat"),
                Al<Grid>("Perde") })
                WindowChrome.SetIsHitTestVisibleInChrome(x, true);

            Al<Border>("Bilgi").Visibility = Ayarlar.Acik("panel", true) ? Visibility.Visible : Visibility.Collapsed;
            Tema.Baslat();
            Tema.Uygula(kok.Resources);
            Olaylar();
            DiskleriYenile();
            MetinleriYaz();
        }

        void Olaylar()
        {
            Al<Button>("Kucult").Click += (s, e) => WindowState = WindowState.Minimized;
            Al<Button>("Kapat").Click += (s, e) => Close();
            buyut.Click += (s, e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal
                : WindowState.Maximized;
            StateChanged += (s, e) =>
            {
                bool tam = WindowState == WindowState.Maximized;
                buyut.Tag = tam ? "\uE923" : "\uE922";
                // Büyütülmüş pencere ekranın dışına taşar; içerik o kadar içeri alınır.
                kok.Margin = tam ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : new Thickness();
            };
            yenile.Click += async (s, e) => await TumunuYenile();
            temaDugmesi.Click += (s, e) => { Tema.Degistir(); Tema.Uygula(kok.Resources); MetinleriYaz(); };
            dilDugmesi.Click += (s, e) => { Dil.Ingilizce = !Dil.Ingilizce; MetinleriYaz(); };
            diskler.SelectionChanged += async (s, e) => { if (!secimSessiz) await KenardanSec(); };
            geri.Click += async (s, e) => await GeriGit();
            ileri.Click += async (s, e) => await IleriGit();
            arama.TextChanged += (s, e) =>
            {
                Al<TextBlock>("AramaIpucu").Visibility = arama.Text == "" ? Visibility.Visible : Visibility.Collapsed;
                ListeyiGoster(null);
            };
            indir.Click += async (s, e) => await Indir();
            ekle.Click += (s, e) => MenuAc(ekle, EkleMenusu());
            adlandir.Click += async (s, e) => await Adlandir();
            sil.Click += async (s, e) => await Sil();
            surucu.Click += async (s, e) => { if (sunucu == null) await Bagla(); else await Ayir(); };
            yazma.Click += async (s, e) => await YazmayiDegistir();
            Al<Button>("BilgiDugmesi").Click += (s, e) => PaneliDegistir();
            Al<Button>("BilgiAc").Click += async (s, e) => await SecileneGir();
            Al<Button>("BilgiBoyut").Click += async (s, e) => await KlasorBoyutu();
            diger.Click += (s, e) => MenuAc(diger, DigerMenusu());
            iptalDugme.Click += (s, e) => { if (iptal != null) iptal.Cancel(); };
            bosDugme.Click += async (s, e) => await ImajSec();
            Al<Button>("SeritKapat").Click += (s, e) => SeritGoster(null);
            kartTamam.Click += (s, e) => KartBitir(true);
            kartVazgec.Click += (s, e) => KartBitir(false);

            liste.SelectionChanged += async (s, e) => { DugmeleriAyarla(); await BilgiYaz(); };
            liste.MouseDoubleClick += async (s, e) =>
            {
                for (var x = e.OriginalSource as DependencyObject; x != null; x = VisualTreeHelper.GetParent(x))
                    if (x is ListViewItem) { await SecileneGir(); return; }
            };
            liste.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as GridViewColumnHeader;
                if (b == null || b.Column == null) return;
                int i = ((GridView)liste.View).Columns.IndexOf(b.Column);
                siraTers = i == siraSutun && !siraTers;
                siraSutun = i;
                SutunlariYaz();
                ListeyiGoster(null);
            }));
            liste.ContextMenuOpening += (s, e) =>
            {
                e.Handled = true;
                if (!Mesgul && yer != null) MenuAc(null, SatirMenusu());
            };
            liste.ContextMenu = new ContextMenu();      // olayın gelmesi için
            liste.SizeChanged += (s, e) => SutunlariSigdir();
            PreviewKeyDown += Kisayol;
            aygitSaati.Tick += async (s, e) =>
            {
                aygitSaati.Stop();
                if (Mesgul) { aygitSaati.Start(); return; }
                DiskleriYenile();
                if (kaynak == null) await MacDiskiniAc();
            };
            baglantiSaati.Tick += async (s, e) => await GezginDegisimi();
            Loaded += async (s, e) =>
            {
                if (!string.IsNullOrEmpty(baslangic) && File.Exists(baslangic)) await ImajAc(baslangic);
                else await MacDiskiniAc();
            };
        }

        // --- pencere iletileri: dosya bırakma ve aygıt değişimi ---

        [DllImport("shell32")] static extern void DragAcceptFiles(IntPtr h, bool kabul);
        [DllImport("shell32")] static extern void DragFinish(IntPtr d);
        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern uint DragQueryFileW(IntPtr d, uint i, StringBuilder ad, int boy);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint mesaj, uint islem, IntPtr s);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var h = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(h).AddHook(Ileti);
            // Program yönetici olarak çalıştığı için Gezgin'den sürükleme bu yolla alınır.
            foreach (uint m in new uint[] { 0x233, 0x4A, 0x49 }) ChangeWindowMessageFilterEx(h, m, 1, IntPtr.Zero);
            DragAcceptFiles(h, true);
        }

        IntPtr Ileti(IntPtr h, int m, IntPtr w, IntPtr l, ref bool tamam)
        {
            if (m == 0x219) { aygitSaati.Stop(); aygitSaati.Start(); }      // aygıt takıldı/çıkarıldı
            if (m != 0x233) return IntPtr.Zero;
            tamam = true;
            var yollar = new List<string>();
            uint n = DragQueryFileW(w, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < n; i++)
            {
                var s = new StringBuilder((int)DragQueryFileW(w, i, null, 0) + 1);
                DragQueryFileW(w, i, s, s.Capacity);
                yollar.Add(s.ToString());
            }
            DragFinish(w);
            if (yollar.Count > 0)
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    if (Mesgul || yer == null) return;
                    if (YazilabilirMi()) await MacaEkle(yollar.ToArray());
                    else await Bildir(Dil.C(yer.B is HfsPlus ? "Dosya eklemek için önce Yazma anahtarını açın."
                        : "APFS diskleri salt okunur açılır; dosya eklenemez."), false);
                }));
            return IntPtr.Zero;
        }

        async void Kisayol(object s, KeyEventArgs e)
        {
            if (Al<Grid>("Perde").Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Escape) { e.Handled = true; KartBitir(false); }
                else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is Button)) { e.Handled = true; KartBitir(true); }
                return;
            }
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, alt = Keyboard.Modifiers == ModifierKeys.Alt;
            var tus = e.Key == Key.System ? e.SystemKey : e.Key;
            if (ctrl && tus == Key.F) { arama.Focus(); arama.SelectAll(); e.Handled = true; return; }
            if (arama.IsKeyboardFocused)
            {
                if (tus == Key.Enter && !Mesgul) { e.Handled = true; await TumDiskteAra(); return; }
                if (tus == Key.Escape) { arama.Text = ""; liste.Focus(); e.Handled = true; }
                return;
            }
            if (Mesgul) return;
            Func<Task> is_ = null;
            if (alt && tus == Key.Left || tus == Key.Back) is_ = tus == Key.Back ? (Func<Task>)UsteCik : GeriGit;
            else if (alt && tus == Key.Right) is_ = IleriGit;
            else if (tus == Key.Space && liste.IsKeyboardFocusWithin) is_ = () => { PaneliDegistir(); return Task.FromResult(0); };
            else if (tus == Key.F1) is_ = Hakkinda;
            else if (tus == Key.F5) is_ = TumunuYenile;
            else if (tus == Key.F2 && adlandir.IsEnabled) is_ = Adlandir;
            else if (tus == Key.Delete && sil.IsEnabled) is_ = Sil;
            else if (tus == Key.Enter && liste.IsKeyboardFocusWithin && liste.SelectedItems.Count == 1) is_ = SecileneGir;
            if (is_ == null) return;
            e.Handled = true;
            await is_();
        }

        // --- metinler ---

        void MetinleriYaz()
        {
            Title = Uygulama.Ad + (kaynak == null ? "" : " - " + kaynak.Ad);
            indir.Content = Dil.C("Bilgisayara kopyala");
            ekle.Content = Dil.C("Ekle");
            yazma.Content = Dil.C("Yazma");
            iptalDugme.Content = Dil.C("İptal");
            bosDugme.Content = Dil.C("Disk imajı aç…");
            dilDugmesi.Content = Dil.Ingilizce ? "TR" : "EN";
            temaDugmesi.Tag = Tema.Koyu ? "\uE706" : "\uE708";
            Al<TextBlock>("AramaIpucu").Text = Dil.C("Ara (tüm disk için Enter)");
            Ipucu(yenile, "Yenile");
            Ipucu(temaDugmesi, Tema.Koyu ? "Açık tema" : "Koyu tema");
            Ipucu(dilDugmesi, "Dil");
            Ipucu(geri, "Geri");
            Ipucu(ileri, "İleri");
            Ipucu(adlandir, "Yeniden adlandır");
            Ipucu(sil, "Sil");
            Ipucu(diger, "Diğer işlemler");
            Ipucu(arama, "Yazınca bu klasörü süzer, Enter tüm diskte arar");
            Ipucu(Al<Button>("BilgiDugmesi"), "Bilgi paneli");
            Al<Button>("BilgiBoyut").Content = Dil.C("Klasör boyutunu hesapla");
            foreach (var x in new[] { "Tür", "Boyut", "Değiştirilme", "Yer" }) Al<TextBlock>("Bilgi" + Array.IndexOf(new[] { "Tür", "Boyut", "Değiştirilme", "Yer" }, x)).Text = Dil.C(x);
            SutunlariYaz();
            KenariYaz();
            if (yer == null) BosGoster(null, null);
            else ListeyiGoster(null);
            DugmeleriAyarla();
            var bekleme = BilgiYaz();
        }

        static void Ipucu(FrameworkElement x, string metin)
        {
            x.ToolTip = Dil.C(metin);
            System.Windows.Automation.AutomationProperties.SetName(x, Dil.C(metin));
        }

        void SutunlariYaz()
        {
            var adlar = new[] { "Ad", "Değiştirilme", "Tür", "Boyut" };
            for (int i = 0; i < 4; i++)
            {
                string ok = i == siraSutun ? siraTers ? "  ↓" : "  ↑" : "";
                ((GridView)liste.View).Columns[i].Header = Dil.C(adlar[i]) + ok;
            }
        }

        void SutunlariSigdir()
        {
            var c = ((GridView)liste.View).Columns;
            double en = liste.ActualWidth - 26;
            if (en < 100) return;
            c[1].Width = en > 440 ? 150 : 0;            // dar pencerede önce tür, sonra tarih gizlenir
            c[2].Width = en > 600 ? 120 : 0;
            c[3].Width = 96;
            c[0].Width = en - c[1].Width - c[2].Width - c[3].Width;
        }

        // --- kenar çubuğu ---

        void DiskleriYenile()
        {
            diskListesi = DiskKancasi != null ? DiskKancasi() : DiskKaynagi.Listele();
            KenariYaz();
        }

        void KenariYaz()
        {
            var l = new List<KenarOgesi>();
            KenarOgesi secili = null;
            Action birimEkle = () =>
            {
                foreach (var b in birimler)
                {
                    var k = new KenarOgesi { Ad = Satir.Goster(b.Ad), Alt = b.Tur, Simge = "\uE8B7", Birim = b };
                    if (yer != null && yer.B == b) secili = k;
                    l.Add(k);
                }
            };
            var mac = diskListesi.Where(d => d.Mac != null).ToList();
            l.Add(new KenarOgesi { Baslik = true, Ad = Dil.C("MAC DİSKLERİ") });
            if (mac.Count == 0) l.Add(new KenarOgesi { Ad = Dil.C("Takılı Mac diski yok"), Simge = "\uE8CE", Soluk = true });
            foreach (var d in mac)
            {
                l.Add(DiskSatiri(d));
                if (d.No == acikDisk) birimEkle();
            }
            if (kaynak != null && acikDisk < 0)
            {
                l.Add(new KenarOgesi { Baslik = true, Ad = Dil.C("DİSK İMAJI") });
                l.Add(new KenarOgesi { Ad = kaynak.Ad, Alt = Bicim.Boyut(kaynak.Boyut), Simge = "\uE958" });
                birimEkle();
            }
            var baska = diskListesi.Where(d => d.Mac == null).ToList();
            if (baska.Count > 0) l.Add(new KenarOgesi { Baslik = true, Ad = Dil.C("DİĞER DİSKLER") });
            foreach (var d in baska)
            {
                l.Add(DiskSatiri(d));
                if (d.No == acikDisk) birimEkle();
            }
            secimSessiz = true;
            diskler.ItemsSource = l;
            diskler.SelectedItem = secili;
            secimSessiz = false;
        }

        static KenarOgesi DiskSatiri(DiskBilgisi d)
        {
            return new KenarOgesi
            {
                Ad = Dil.C(d.Model), Alt = "Disk " + d.No + "  ·  " + Bicim.Boyut(d.Boyut) + (d.Mac == null ? "" : "  ·  " + d.Mac),
                Simge = d.Usb ? "\uE88E" : "\uEDA2", Disk = d, Soluk = d.Mac == null
            };
        }

        async Task KenardanSec()
        {
            var k = diskler.SelectedItem as KenarOgesi;
            if (k == null) return;
            if (k.Birim != null && !Mesgul) { await Git(KokKonumu(k.Birim), true); return; }
            if (k.Disk != null && !Mesgul && k.Disk.No != acikDisk)
            {
                int no = k.Disk.No;
                if (await Ayir()) { await DiskAc(no); return; }
            }
            KenariYaz();
        }

        // --- disk açma ---

        Task MacDiskiniAc()
        {
            if (kaynak != null || Mesgul) return Task.FromResult(0);
            var d = diskListesi.FirstOrDefault(x => x.Mac == "HFS+") ?? diskListesi.FirstOrDefault(x => x.Mac != null);
            return d == null ? Task.FromResult(0) : DiskAc(d.No);
        }

        Task DiskAc(int no) { return Ac(() => new DiskKaynagi(no), no); }
        public Task ImajAc(string dosya) { return Ac(() => new DosyaKaynagi(dosya), -1); }

        Task ImajSec()
        {
            if (Mesgul || sunucu != null) return Task.FromResult(0);
            var d = new OpenFileDialog
            {
                Title = Dil.C("Disk imajı seçin"),
                Filter = Dil.C("Disk imajları") + "|*.img;*.dmg;*.raw;*.dd;*.iso;*.bin|" + Dil.C("Tüm dosyalar") + "|*.*"
            };
            return d.ShowDialog(this) == true ? ImajAc(d.FileName) : Task.FromResult(0);
        }

        async Task DiskiKapat()
        {
            await YazmayiKapat();
            if (kaynak != null) { kaynak.Dispose(); kaynak = null; }
            birimler = new List<Birim>();
            icerik = new List<Oge>();
            yer = null;
            acikDisk = -1;
            geriYigin.Clear();
            ileriYigin.Clear();
            arama.Text = "";
            SeritGoster(null);
            MetinleriYaz();
        }

        async Task Ac(Func<Kaynak> acici, int diskNo)
        {
            if (Mesgul || sunucu != null) return;
            await DiskiKapat();
            acikDisk = diskNo;
            Kaynak yeni = null;
            var acilan = new List<Birim>();
            var notlar = new List<string>();
            var mesaj = await Yurut(Dil.C("Disk açılıyor…"), t =>
            {
                yeni = acici();
                var bolumler = Bolum.Bul(yeni);
                foreach (var b in bolumler.Where(x => x.Okunabilir))
                    try
                    {
                        if (b.Tur == "APFS")
                        {
                            acilan.AddRange(ApfsKap.BirimleriAc(yeni, b.Bas, b.Boyut, notlar));
                            continue;
                        }
                        if (KurtarmaKaydi.Tamamla(yeni, b.Bas, b.Boyut))
                            notlar.Add(Dil.C("Önceki oturumda yarım kalan yazma işlemi tamamlandı."));
                        acilan.Add(new HfsPlus(yeni, b.Bas, b.Boyut));
                    }
                    catch (DiskHatasi e) { notlar.Add(e.Message); }
                if (acilan.Count == 0 && notlar.Count == 0)
                    notlar.Add(Dil.C("Bu diskte okunabilir Mac bölümü yok. Bulunan biçimler: {0}",
                        bolumler.Count == 0 ? "-" : string.Join(", ", bolumler.Select(b => Dil.C(b.Tur)).Distinct())));
            }, null);
            if (mesaj != null) notlar.Add(mesaj);
            if (kapanacak || mesaj != null || acilan.Count == 0)
            {
                if (yeni != null) yeni.Dispose();
                acikDisk = -1;
                KenariYaz();
                BosGoster(Dil.C("Disk açılamadı"), string.Join("\n\n", notlar));
                DugmeleriAyarla();
                return;
            }
            kaynak = yeni;
            birimler = acilan;
            foreach (var b in birimler) notlar.AddRange(b.Uyarilar.Select(x => Dil.C(x)));
            Title = Uygulama.Ad + " - " + yeni.Ad;
            if (notlar.Count > 0) SeritGoster(string.Join("\n", notlar));
            await Git(KokKonumu(birimler[0]), false);
        }

        void BosGoster(string b, string metin)
        {
            liste.Visibility = Visibility.Collapsed;
            Al<StackPanel>("Bos").Visibility = Visibility.Visible;
            bosDugme.Visibility = yer == null ? Visibility.Visible : Visibility.Collapsed;
            Al<TextBlock>("BosBaslik").Text = b ?? Dil.C("Mac diskinizi takın");
            Al<TextBlock>("BosMetin").Text = metin ?? Dil.C("HFS+ ve APFS diskler kendiliğinden açılır.") + "\n" +
                Dil.C("Windows diski biçimlendirmeyi önerirse İptal deyin.");
            if (yer == null) { baslik.Text = ""; durum.Text = ""; yol.Children.Clear(); liste.ItemsSource = null; }
        }

        void SeritGoster(string metin)
        {
            Al<Border>("Serit").Visibility = metin == null ? Visibility.Collapsed : Visibility.Visible;
            Al<TextBlock>("SeritMetin").Text = metin ?? "";
        }

        // --- gezinme ---

        static Konum KokKonumu(Birim b) { return new Konum { B = b, Cnid = Birim.Kok, Ad = b.Ad }; }

        async Task Git(Konum k, bool gecmis)
        {
            if (Mesgul) return;
            List<Oge> l = null;
            string hata = null;
            Mesgul = true;
            Cursor = Cursors.AppStarting;
            try { l = k.Sonuclar != null ? k.Sonuclar.Select(x => x.O).ToList() : await Task.Run(() => k.B.Listele(k.Cnid)); }
            catch (Exception e) { hata = e.Message; }
            Mesgul = false;
            Cursor = null;
            if (hata != null)
            {
                KenariYaz();
                await Bildir(Dil.C("Klasör okunamadı: {0}", hata), true);
                return;
            }
            if (gecmis && yer != null)
            {
                geriYigin.Push(yer);
                ileriYigin.Clear();
            }
            yer = k;
            icerik = l;
            arama.Text = "";
            siraSutun = 0;
            siraTers = false;
            SutunlariYaz();
            KenariYaz();
            YoluYaz();
            ListeyiGoster(new HashSet<string>());
            if (liste.Items.Count > 0) liste.ScrollIntoView(liste.Items[0]);
            liste.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(140)));
        }

        async Task GeriGit()
        {
            if (Mesgul || geriYigin.Count == 0) return;
            var eski = yer;
            var k = geriYigin.Pop();
            await Git(k, false);
            if (yer == k) ileriYigin.Push(eski);
            DugmeleriAyarla();
        }

        async Task IleriGit()
        {
            if (Mesgul || ileriYigin.Count == 0) return;
            var eski = yer;
            var k = ileriYigin.Pop();
            await Git(k, false);
            if (yer == k) geriYigin.Push(eski);
            DugmeleriAyarla();
        }

        Task UsteCik() { return yer == null || yer.Ust == null ? Task.FromResult(0) : Git(yer.Ust, true); }

        Task SecileneGir()
        {
            var s = Secilenler();
            if (s.Count != 1 || yer == null || s[0].Sembolik) return Task.FromResult(0);
            if (!s[0].Klasor) return DosyayiAc(s[0]);
            var bulunan = yer.Sonuclar == null ? null : yer.Sonuclar.First(x => x.O == s[0]);
            return Git((bulunan == null ? yer : bulunan.Yer).Alt(s[0]), true);
        }

        void YoluYaz()
        {
            yol.Children.Clear();
            var l = new List<Konum>();
            for (var k = yer; k != null; k = k.Ust) l.Insert(0, k);
            if (l.Count > 5) l.RemoveRange(1, l.Count - 5);
            foreach (var k in l)
            {
                if (yol.Children.Count > 0)
                    yol.Children.Add(new TextBlock
                    {
                        Text = "\uE76C", FontFamily = (FontFamily)kok.FindResource("Simgeler"), FontSize = 9, Opacity = 0.5,
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0)
                    });
                var hedef = k;
                string ad = Satir.Goster(k.Ad);
                var b = new Button
                {
                    Style = (Style)kok.FindResource("Dugme"), Height = 24, Padding = new Thickness(6, 0, 6, 0), FontSize = 12,
                    Margin = new Thickness(), Content = ad.Length > 28 ? ad.Substring(0, 27) + "…" : ad
                };
                b.Click += async (s, e) => { if (hedef != yer) await Git(hedef, true); };
                yol.Children.Add(b);
            }
        }

        /// <summary>İçeriği arama ve sıralamaya göre gösterir. secili null ise seçim adla korunur.</summary>
        void ListeyiGoster(HashSet<string> secili)
        {
            if (yer == null) return;
            if (secili == null) secili = new HashSet<string>(Secilenler().Select(o => o.HamAd));
            string ara = arama.Text.Trim();
            var l = icerik.Where(o => ara == "" || o.Ad.IndexOf(ara, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .Select(o => new Satir(o, SonucYeri(o))).ToList();
            Comparison<Satir> f = (a, b) =>
            {
                int s = siraSutun == 1 ? Nullable.Compare(a.O.Degisme, b.O.Degisme)
                    : siraSutun == 2 ? string.Compare(a.Tur, b.Tur, StringComparison.CurrentCultureIgnoreCase)
                    : siraSutun == 3 ? a.O.Boyut.CompareTo(b.O.Boyut) : 0;
                return s != 0 ? s : string.Compare(a.Ad, b.Ad, StringComparison.CurrentCultureIgnoreCase);
            };
            l.Sort((a, b) => a.O.Klasor != b.O.Klasor ? (a.O.Klasor ? -1 : 1) : siraTers ? f(b, a) : f(a, b));
            liste.ItemsSource = l;
            foreach (var x in l) if (secili.Contains(x.O.HamAd)) liste.SelectedItems.Add(x);
            baslik.Text = Satir.Goster(yer.Ad);
            if (l.Count == 0)
                BosGoster(Dil.C(ara == "" ? "Bu klasör boş" : "Sonuç yok"), ara == "" ? "" : Dil.C("\"{0}\" bu klasörde bulunamadı.", ara));
            else
            {
                Al<StackPanel>("Bos").Visibility = Visibility.Collapsed;
                liste.Visibility = Visibility.Visible;
            }
            DugmeleriAyarla();
        }

        /// <summary>Açık klasörü diskten yeniden okur; silinmişse var olan en yakın üst klasöre çıkar.</summary>
        async Task Tazele(string secilecek = null)
        {
            if (Mesgul || yer == null || yer.Sonuclar != null) return;
            Mesgul = true;
            Konum k = yer;
            List<Oge> l = null;
            string hata = null;
            try
            {
                l = await Task.Run(() =>
                {
                    var zincir = new List<Konum>();
                    for (var x = yer; x != null; x = x.Ust) zincir.Insert(0, x);
                    k = zincir[0];
                    var s = k.B.Listele(k.Cnid);
                    foreach (var x in zincir.Skip(1))
                    {
                        if (!s.Any(o => o.Klasor && o.Cnid == x.Cnid)) break;
                        k = x;
                        s = k.B.Listele(k.Cnid);
                    }
                    return s;
                });
            }
            catch (Exception e) { hata = e.Message; }
            Mesgul = false;
            if (hata != null) { await Bildir(Dil.C("Klasör okunamadı: {0}", hata), true); return; }
            yer = k;
            icerik = l;
            YoluYaz();
            ListeyiGoster(secilecek == null ? null : new HashSet<string>(l.Where(o => o.Ad == secilecek).Select(o => o.HamAd)));
            if (secilecek != null && liste.SelectedItem != null) liste.ScrollIntoView(liste.SelectedItem);
        }

        async Task TumunuYenile()
        {
            if (Mesgul) return;
            DiskleriYenile();
            if (kaynak == null) await MacDiskiniAc(); else await Tazele();
        }

        // --- ortak işlem düzeni ---

        List<Oge> Secilenler() { return liste.SelectedItems.Cast<Satir>().Select(x => x.O).ToList(); }

        bool YazmaAcik { get { var y = yazici; return y != null && !y.Kapali; } }

        bool YazilabilirMi()
        {
            return !Mesgul && YazmaAcik && yer != null && yer.B == yazici.Birim && !yer.Kilitli;
        }

        void DugmeleriAyarla()
        {
            iptalDugme.IsEnabled = true;
            Al<Button>("BilgiAc").IsEnabled = Al<Button>("BilgiBoyut").IsEnabled = Al<Button>("BilgiDugmesi").IsEnabled = !Mesgul;
            bool y = YazilabilirMi(), hazir = !Mesgul && yer != null, hfs = yer != null && yer.B is HfsPlus;
            int secili = liste.SelectedItems.Count;
            dilDugmesi.IsEnabled = temaDugmesi.IsEnabled = yenile.IsEnabled = !Mesgul;
            diskler.IsEnabled = liste.IsEnabled = arama.IsEnabled = bosDugme.IsEnabled = !Mesgul;
            geri.IsEnabled = !Mesgul && geriYigin.Count > 0;
            ileri.IsEnabled = !Mesgul && ileriYigin.Count > 0;
            indir.IsEnabled = hazir && liste.Items.Count > 0;
            indir.Content = Dil.C(secili > 0 ? "Seçilenleri kopyala" : "Tümünü kopyala");
            ekle.IsEnabled = y;
            adlandir.IsEnabled = y && secili == 1;
            sil.IsEnabled = y && secili > 0;
            yazma.IsEnabled = hazir && hfs;
            yazma.IsChecked = YazmaAcik;
            yazma.ToolTip = Dil.C(yer != null && !hfs ? "APFS diskleri salt okunur açılır"
                : YazmaAcik ? "Yazma açık" : "Salt okunur");
            surucu.IsEnabled = hazir;
            surucu.Content = sunucu == null ? Dil.C("Sürücü olarak bağla") : Dil.C("{0}: sürücüsünü ayır", harf);
            diger.IsEnabled = !Mesgul;
            if (yer != null)
            {
                int klasor = liste.Items.Cast<Satir>().Count(x => x.O.Klasor);
                durum.Text = secili > 0
                    ? Dil.C("{0} öğe seçili", secili) + (Secilenler().Any(o => o.Klasor) ? ""
                        : "  ·  " + Bicim.Boyut(Secilenler().Sum(o => o.Boyut)))
                    : Dil.C("{0} klasör, {1} dosya", klasor, liste.Items.Count - klasor);
            }
            AlaniYaz();
        }

        void AlaniYaz()
        {
            Al<Border>("AlanKarti").Visibility = yer == null ? Visibility.Collapsed : Visibility.Visible;
            if (yer == null) return;
            long bos;
            try { bos = yer.B.Bos; }
            catch (DiskHatasi) { bos = -1; }
            Al<TextBlock>("AlanAd").Text = Satir.Goster(yer.B.Ad);
            Al<TextBlock>("AlanTur").Text = yer.B.Tur;
            var c = Al<ProgressBar>("AlanCubuk");
            c.Visibility = bos < 0 ? Visibility.Collapsed : Visibility.Visible;
            c.Value = yer.B.Boyut <= 0 || bos < 0 ? 0 : 1000.0 * (yer.B.Boyut - bos) / yer.B.Boyut;
            Al<TextBlock>("AlanMetin").Text = bos < 0 ? Bicim.Boyut(yer.B.Boyut)
                : Dil.C("{0} boş, toplam {1}", Bicim.Boyut(bos), Bicim.Boyut(yer.B.Boyut));
        }

        /// <summary>İşi arka planda yürütür; hata veya iptal metnini döndürür (sorunsuzsa null).</summary>
        async Task<string> Yurut(string metin, Action<CancellationToken> is_, Action tik)
        {
            string mesaj = null;
            iptal = new CancellationTokenSource();
            Mesgul = true;
            islemMetin.Text = metin;
            islemSag.Text = "";
            islemCubuk.IsIndeterminate = true;
            DugmeleriAyarla();
            var kart = Al<Border>("Islem");
            var saat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            saat.Tick += (s, e) => { kart.Visibility = Visibility.Visible; if (tik != null) tik(); };
            saat.Start();       // kısa işlerde kart hiç görünmesin
            var t = iptal.Token;
            try { await Task.Run(() => is_(t)); }
            catch (OperationCanceledException) { mesaj = Dil.C("İptal edildi."); }
            catch (Exception e) { mesaj = e.Message; }
            saat.Stop();
            kart.Visibility = Visibility.Collapsed;
            islemCubuk.IsIndeterminate = false;
            iptal.Dispose();
            iptal = null;
            Mesgul = false;
            if (yazici != null && yazici.Kapali) yazici = null;
            DugmeleriAyarla();
            if (kapanacak) Close();
            return mesaj;
        }

        void Ilerleme(Sonuc s, long toplam, string sonYol)
        {
            if (toplam <= 0) return;
            islemCubuk.IsIndeterminate = false;
            islemCubuk.Value = Math.Max(0, Math.Min(1000, s.Bayt * 1000.0 / toplam));
            islemMetin.Text = Satir.Goster(sonYol);
            islemSag.Text = Dil.C("{0} dosya, {1} / {2}", s.Dosya, Bicim.Boyut(s.Bayt), Bicim.Boyut(toplam)) +
                "   %" + (int)islemCubuk.Value / 10;
        }

        Task KopyaOzeti(string mesaj, Sonuc s)
        {
            var r = new StringBuilder(Dil.C("{0} dosya kopyalandı ({1}).", s.Dosya, Bicim.Boyut(s.Bayt)));
            if (s.Dogrulanan > 0) r.Append(" " + Dil.C("{0} dosya SHA-256 ile doğrulandı.", s.Dogrulanan));
            if (s.Ayni > 0) r.Append(" " + Dil.C("{0} dosya hedefte zaten vardı.", s.Ayni));
            Dok(r, Dil.C("Atlananlar"), s.Atlanan);
            Dok(r, Dil.C("Kopyalanamayanlar"), s.Hatalar);
            return Kart(mesaj ?? Dil.C("Kopyalama bitti"), r.ToString(), mesaj != null || s.Hatalar.Count > 0, null, false, null);
        }

        static void Dok(StringBuilder r, string baslik, List<KeyValuePair<string, string>> l)
        {
            if (l.Count == 0) return;
            r.Append("\n\n" + baslik + " (" + l.Count + "):");
            foreach (var x in l.Take(100)) r.Append("\n• " + Satir.Goster(x.Key) + ": " + Dil.C(x.Value));
            if (l.Count > 100) r.Append("\n… +" + (l.Count - 100));
        }

        // --- pencere içi iletişim kutusu ---

        void KartBitir(bool sonuc)
        {
            var k = kartSonucu;
            if (k != null) k.TrySetResult(sonuc);
        }

        /// <summary>vazgec null ise yalnızca bilgi verir. ad verilirse metin kutusu gösterir.</summary>
        async Task<bool> Kart(string baslikMetni, string metin, bool uyari, string tamam, bool vazgecVar, string ad)
        {
            if (ad == null && SoruKancasi != null) return SoruKancasi(baslikMetni, metin);
            await kutuSirasi.WaitAsync();
            try
            {
                Al<TextBlock>("KartBaslik").Text = baslikMetni;
                Al<TextBlock>("KartMetin").Text = metin;
                Al<TextBlock>("KartMetin").Visibility = metin == "" ? Visibility.Collapsed : Visibility.Visible;
                var simge = Al<TextBlock>("KartSimge");
                simge.Text = uyari ? "\uE7BA" : ad != null ? "\uE8AC" : vazgecVar ? "\uE897" : "\uE73E";
                simge.SetResourceReference(TextBlock.ForegroundProperty, uyari ? "Uyari" : "Vurgu");
                kartKutu.Visibility = ad == null ? Visibility.Collapsed : Visibility.Visible;
                kartKutu.Text = ad ?? "";
                kartTamam.Content = tamam ?? Dil.C("Tamam");
                bool tehlike = tamam == Dil.C("Kalıcı olarak sil");
                kartTamam.SetResourceReference(BackgroundProperty, tehlike ? "Tehlike" : "Vurgu");
                if (tehlike) kartTamam.Foreground = Brushes.White;
                else kartTamam.SetResourceReference(ForegroundProperty, "VurguYazi");
                bool hakkinda = baslikMetni == Uygulama.Ad && vazgecVar;
                kartVazgec.Content = Dil.C(hakkinda ? "Kapat" : "İptal");
                if (hakkinda) simge.Text = "\uE946";
                kartVazgec.Visibility = vazgecVar ? Visibility.Visible : Visibility.Collapsed;
                kartSonucu = new TaskCompletionSource<bool>();
                var perde = Al<Grid>("Perde");
                perde.Visibility = Visibility.Visible;
                perde.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)));
                perde.UpdateLayout();
                if (ad != null)
                {
                    kartKutu.Focus();
                    int n = Path.GetFileNameWithoutExtension(ad.Trim('.')).Length;
                    kartKutu.Select(0, n == 0 ? ad.Length : Math.Min(n, ad.Length));
                }
                else if (vazgecVar) kartVazgec.Focus();     // yanlışlıkla Enter ile onaylanmasın
                else kartTamam.Focus();
                bool s = await kartSonucu.Task;
                perde.Visibility = Visibility.Collapsed;
                liste.Focus();
                return s;
            }
            finally
            {
                kartSonucu = null;
                kutuSirasi.Release();
            }
        }

        Task Bildir(string metin, bool uyari) { return Kart(uyari ? Dil.C("Bir sorun var") : Uygulama.Ad, metin, uyari, null, false, null); }

        Task<bool> Onayla(string soru, string metin, string tamam) { return Kart(soru, metin, true, tamam, true, null); }

        async Task<string> AdSor(string baslikMetni, string ad, string tamam)
        {
            if (AdKancasi != null) return AdKancasi(baslikMetni, ad);
            return await Kart(baslikMetni, "", false, tamam, true, ad) ? kartKutu.Text.Trim() : null;
        }

        string KlasorSec(string b)
        {
            return KlasorKancasi != null ? KlasorKancasi(b)
                : KlasorPenceresi.Sec(new WindowInteropHelper(this).Handle, b);
        }

        // --- menüler ---

        void MenuAc(FrameworkElement yani, ContextMenu m)
        {
            m.Resources.MergedDictionaries.Add(kok.Resources);
            m.FontFamily = TextElement_Yazi();
            m.FontSize = 13;
            m.PlacementTarget = (UIElement)yani ?? liste;
            m.Placement = yani == null ? PlacementMode.MousePoint : PlacementMode.Bottom;
            m.HorizontalOffset = yani == null ? 0 : -6;
            m.IsOpen = true;
        }

        static FontFamily TextElement_Yazi() { return new FontFamily("Segoe UI Variable Text, Segoe UI"); }

        static void MenuEkle(ContextMenu m, string simge, string ad, bool etkin, Func<Task> is_)
        {
            var x = new MenuItem { Header = ad, Tag = simge, IsEnabled = etkin };
            x.Click += async (s, e) => await is_();
            m.Items.Add(x);
        }

        ContextMenu EkleMenusu()
        {
            var m = new ContextMenu();
            MenuEkle(m, "\uE8A5", Dil.C("Dosya ekle…"), true, DosyaEkle);
            MenuEkle(m, "\uE8B7", Dil.C("Klasör ekle…"), true, KlasorEkle);
            MenuEkle(m, "\uE8F4", Dil.C("Yeni klasör"), true, YeniKlasor);
            return m;
        }

        ContextMenu DigerMenusu()
        {
            var m = new ContextMenu();
            var d = diskListesi.FirstOrDefault(x => x.No == acikDisk);
            MenuEkle(m, "\uE73E", Dil.C("Diski denetle"), yer != null && !YazmaAcik, Denetle);
            if (sunucu != null) MenuEkle(m, "\uE8B7", Dil.C("Sürücüyü Gezgin'de aç"), true, GezgindeAc);
            else MenuEkle(m, "\uEDA2", Dil.C("Başka harfle bağla…"), surucu.IsEnabled, HarfleBagla);
            MenuEkle(m, "\uF847", Dil.C("Güvenle çıkar"), kaynak != null && d != null && d.Usb, Cikar);
            MenuEkle(m, "\uE8E5", Dil.C("Disk imajı aç…"), sunucu == null, ImajSec);
            bool dogrula = Ayarlar.Acik("verify", true);
            MenuEkle(m, dogrula ? "\uE73A" : "\uE739", Dil.C("Kopyaları doğrula (SHA-256)"), true,
                () => { Ayarlar.Yaz("verify", !dogrula); return Task.FromResult(0); });
            MenuEkle(m, "\uE946", Dil.C("Hakkında ve kısayollar"), true, Hakkinda);
            return m;
        }

        ContextMenu SatirMenusu()
        {
            var m = new ContextMenu();
            var s = Secilenler();
            if (s.Count == 1 && (s[0].Klasor || !s[0].Sembolik && GeciciAcma.Acilabilir(s[0].Ad))) MenuEkle(m, "\uE8B7", Dil.C("Aç"), true, SecileneGir);
            MenuEkle(m, "\uE896", Dil.C("Bilgisayara kopyala"), indir.IsEnabled, Indir);
            if (!YazmaAcik) return m;
            MenuEkle(m, "\uE8F4", Dil.C("Yeni klasör"), ekle.IsEnabled, YeniKlasor);
            MenuEkle(m, "\uE8AC", Dil.C("Yeniden adlandır"), adlandir.IsEnabled, Adlandir);
            MenuEkle(m, "\uE74D", Dil.C("Sil"), sil.IsEnabled, Sil);
            return m;
        }

        // --- Mac'ten bilgisayara ---

        static long BosYer(string hedef)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(hedef))).AvailableFreeSpace; }
            catch (Exception) { return long.MaxValue; }     // ağ yolu: bilinmiyor
        }

        async Task Indir()
        {
            var ogeler = Secilenler();
            if (ogeler.Count == 0) ogeler = liste.Items.Cast<Satir>().Select(x => x.O).ToList();
            if (Mesgul || ogeler.Count == 0) return;
            var birim = yer.B;
            bool dogrula = Ayarlar.Acik("verify", true);
            string hedef = KlasorSec(Dil.C("Dosyalar nereye kopyalansın?")), sonYol = "";
            if (string.IsNullOrEmpty(hedef)) return;
            Kopyalayici k = null;
            long toplam = 0;
            var mesaj = await Yurut(Dil.C("Boyut hesaplanıyor…"), t =>
            {
                k = new Kopyalayici(birim, t, y => sonYol = y) { Dogrula = dogrula };
                long n = k.BoyutHesapla(ogeler), bos = BosYer(hedef);
                if (n > bos && !Directory.EnumerateFileSystemEntries(hedef).Any())
                    throw new DiskHatasi(Dil.C("Hedefte yeterli yer yok. Gereken: {0}, boş: {1}.",
                        Bicim.Boyut(n), Bicim.Boyut(bos)));
                toplam = Math.Max(1, n);
                k.Kopyala(ogeler, hedef);
            }, () => { if (k != null) Ilerleme(k.Sonuc, toplam, sonYol); });
            if (!kapanacak) await KopyaOzeti(mesaj, k.Sonuc);
        }

        // --- arama, bilgi paneli, dosya açma ---

        string SonucYeri(Oge o)
        {
            if (yer.Sonuclar == null) return "";
            string y = yer.Sonuclar.First(x => x.O == o).Yer.Yol;
            return y == "" ? "/" : y;
        }

        async Task TumDiskteAra()
        {
            string metin = arama.Text.Trim();
            if (metin == "" || yer == null) return;
            var diskKoku = KokKonumu(yer.B);
            List<Bulunan> l = null;
            int okunamayan = 0, n = 0;
            string son = "";
            var mesaj = await Yurut(Dil.C("Tüm diskte aranıyor…"),
                t => l = DiskArama.Ara(diskKoku, metin, t, (a, y) => { n = a; son = y; }, out okunamayan),
                () => { islemMetin.Text = Dil.C("Tüm diskte aranıyor…") + "  " + Satir.Goster(son); islemSag.Text = Dil.C("{0} sonuç", n); });
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            await Git(new Konum
            {
                B = diskKoku.B, Ust = diskKoku, Ad = Dil.C("Sonuçlar: {0}", metin), Kilitli = true, Aranan = metin, Sonuclar = l
            }, true);
            if (l.Count >= DiskArama.Sinir) SeritGoster(Dil.C("İlk {0} sonuç gösteriliyor. Daha belirli bir ad yazın.", DiskArama.Sinir));
            else if (okunamayan > 0) SeritGoster(Dil.C("{0} klasör okunamadığı için aranmadı.", okunamayan));
        }

        void PaneliDegistir()
        {
            var p = Al<Border>("Bilgi");
            bool ac = p.Visibility != Visibility.Visible;
            p.Visibility = ac ? Visibility.Visible : Visibility.Collapsed;
            Ayarlar.Yaz("panel", ac);
            var bekleme = BilgiYaz();
        }

        /// <summary>Seçime göre bilgi panelini doldurur; önizleme arka planda gelir.</summary>
        async Task BilgiYaz()
        {
            int no = ++onizlemeNo;
            if (onizlemeIptal != null) onizlemeIptal.Cancel();
            var iptalKaynagi = onizlemeIptal = new CancellationTokenSource();
            if (Al<Border>("Bilgi").Visibility != Visibility.Visible) return;
            var s = Secilenler();
            bool tek = s.Count == 1 && yer != null;
            Al<StackPanel>("BilgiDolu").Visibility = tek ? Visibility.Visible : Visibility.Collapsed;
            var bos = Al<TextBlock>("BilgiBos");
            bos.Visibility = tek ? Visibility.Collapsed : Visibility.Visible;
            bos.Text = s.Count > 1 ? Dil.C("{0} öğe seçili", s.Count) : Dil.C("Ayrıntıları ve önizlemeyi görmek için bir öğe seçin.");
            if (!tek) return;
            var o = s[0];
            var x = (Satir)liste.SelectedItem;
            var b = yer.B;
            var resim = Al<Image>("BilgiResim");
            var metin = Al<TextBlock>("BilgiMetin");
            var not = Al<TextBlock>("BilgiNot");
            resim.Source = null;
            metin.Text = "";
            Al<Border>("BilgiMetinKutusu").Visibility = not.Visibility = resim.Visibility = Visibility.Collapsed;
            Al<TextBlock>("BilgiAd").Text = x.Ad;
            Al<TextBlock>("BilgiTur").Text = x.Tur;
            Al<TextBlock>("BilgiBoyutu").Text = o.Klasor ? "-" : Bicim.Boyut(o.Boyut) + " (" + o.Boyut.ToString("N0", Dil.Kultur) + " B)";
            Al<TextBlock>("BilgiTarih").Text = x.Tarih == "" ? "-" : x.Tarih;
            Al<TextBlock>("BilgiYer").Text = x.Yer != "" ? x.Yer : yer.Ust == null ? "/" : Satir.Goster(yer.Yol);
            var ac = Al<Button>("BilgiAc");
            ac.Visibility = o.Klasor || !o.Sembolik && GeciciAcma.Acilabilir(o.Ad) ? Visibility.Visible : Visibility.Collapsed;
            ac.Content = Dil.C("Aç");
            Al<Button>("BilgiBoyut").Visibility = o.Klasor ? Visibility.Visible : Visibility.Collapsed;
            await Task.Delay(140);                      // okla hızlı gezerken diski yorma
            if (no != onizlemeNo) return;
            Onizleme z;
            var t = iptalKaynagi.Token;
            try { z = await Task.Run(() => Onizleme.Uret(b, o, t)); }
            catch (Exception) { return; }               // iptal veya bu arada kapanan disk
            if (no != onizlemeNo) return;
            if (z.Resim != null) { resim.Source = z.Resim; resim.Visibility = Visibility.Visible; }
            if (z.Metin != null) { metin.Text = z.Metin; Al<Border>("BilgiMetinKutusu").Visibility = Visibility.Visible; }
            if (z.Not != null) { not.Text = Dil.C(z.Not); not.Visibility = Visibility.Visible; }
        }

        async Task KlasorBoyutu()
        {
            var s = Secilenler();
            if (Mesgul || s.Count != 1 || !s[0].Klasor) return;
            var b = yer.B;
            long n = 0;
            var mesaj = await Yurut(Dil.C("Boyut hesaplanıyor…"), t => n = new Kopyalayici(b, t, null).BoyutHesapla(s), null);
            if (kapanacak) return;
            if (mesaj == null) Al<TextBlock>("BilgiBoyutu").Text = Bicim.Boyut(n) + " (" + n.ToString("N0", Dil.Kultur) + " B)";
            else await Bildir(mesaj, true);
        }

        /// <summary>Belgeyi geçici klasöre kopyalayıp Windows'taki programıyla açar; Mac'teki asıl dosya değişmez.</summary>
        async Task DosyayiAc(Oge o)
        {
            if (Mesgul) return;
            if (!GeciciAcma.Acilabilir(o.Ad))
            {
                await Bildir(Dil.C("Bu tür dosyalar doğrudan açılmaz. Önce bilgisayara kopyalayın."), false);
                return;
            }
            var b = yer.B;
            Kopyalayici k = null;
            var mesaj = await Yurut(Dil.C("Dosya açılıyor…"), t =>
            {
                string klasor = GeciciAcma.YeniKlasor();
                if (o.Boyut > BosYer(klasor)) throw new DiskHatasi("Hedef diskte yer kalmadı.");
                k = new Kopyalayici(b, t, null);
                k.Kopyala(new[] { o }, klasor);
                if (k.Sonuc.Hatalar.Count > 0) throw new DiskHatasi(k.Sonuc.Hatalar[0].Value);
                string yol_ = Directory.GetFiles(klasor)[0];
                GeciciAcma.Isaretle(yol_);
                File.SetAttributes(yol_, FileAttributes.ReadOnly);      // burada yapılan değişiklik Mac'e gitmez
                DosyaAc(yol_);
            }, () => { if (k != null) Ilerleme(k.Sonuc, Math.Max(1, o.Boyut), o.Ad); });
            if (mesaj != null && !kapanacak) await Bildir(Dil.C(mesaj), true);
        }

        async Task Hakkinda()
        {
            string m = Dil.C("Sürüm {0}", Uygulama.Surum) + "  ·  MIT\n" +
                Dil.C("HFS+ ve APFS diskler için bağımsız, açık kaynaklı bir araç. Apple, Microsoft veya Paragon ile bağlantısı yoktur.") + "\n\n" +
                Dil.C("Kısayollar") + "\n" +
                "Ctrl+F  " + Dil.C("Ara") + "   ·   Enter  " + Dil.C("Aç") + "   ·   Backspace  " + Dil.C("Üst klasör") + "\n" +
                "Space  " + Dil.C("Bilgi paneli") + "   ·   F2  " + Dil.C("Yeniden adlandır") + "   ·   Del  " + Dil.C("Sil") + "\n" +
                "Alt+←/→  " + Dil.C("Geri / ileri") + "   ·   F5  " + Dil.C("Yenile");
            if (!await Kart(Uygulama.Ad, m, false, Dil.C("Tanılama bilgisini kopyala"), true, null)) return;
            try { Clipboard.SetText(Tanilama()); }
            catch (ExternalException) { return; }       // pano başka programda
            await Bildir(Dil.C("Panoya kopyalandı. Dosya veya disk adı içermez; hata bildirirken yapıştırabilirsiniz."), false);
        }

        /// <summary>Hata bildirimi için özet. Dosya, birim ve disk adları bilerek yazılmaz.</summary>
        string Tanilama()
        {
            var r = new StringBuilder();
            r.AppendLine(Uygulama.Ad + " " + Uygulama.Surum);
            r.AppendLine("Windows: " + Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
                "CurrentBuildNumber", "?") + ", .NET " + Environment.Version + ", x64: " + Environment.Is64BitProcess);
            r.AppendLine("Administrator: " + SurucuHarfi.YoneticiMi() + ", language: " + (Dil.Ingilizce ? "en" : "tr"));
            foreach (var d in diskListesi)
                r.AppendLine("Disk " + d.No + ": " + Bicim.Boyut(d.Boyut) + ", USB: " + d.Usb + ", Mac: " + (d.Mac ?? "-"));
            foreach (var b in birimler)
                r.AppendLine("Volume: " + b.Tur + ", " + Bicim.Boyut(b.Boyut) + ", warnings: " + b.Uyarilar.Count);
            r.AppendLine("Writing: " + YazmaAcik + ", mounted: " + (sunucu != null));
            return r.ToString();
        }

        // --- yazma ---

        async Task YazmayiKapat()
        {
            var y = yazici;
            yazici = null;
            if (y == null || y.Kapali) return;
            string hata = await Task.Run(() => SonYazmalar(y));
            if (hata != null) await Bildir(hata, true);
        }

        /// <summary>Gezgin'den gelmiş son yazmaları tamamlayıp yazıcıyı kapatır.</summary>
        static string SonYazmalar(HfsYazici y)
        {
            string hata = null;
            lock (y.Birim.Kilit)
            {
                try { if (!y.Kapali) y.Bitir(); }
                catch (DiskHatasi e) { hata = e.Message; }
                if (!y.Kapali) y.Kapat();
            }
            return hata;
        }

        async Task YazmayiDegistir()
        {
            yazma.IsChecked = YazmaAcik;        // anahtar yalnızca gerçek duruma göre oynar
            if (Mesgul || yer == null || !(yer.B is HfsPlus)) return;
            if (yazici != null)
            {
                await YazmayiKapat();
                DugmeleriAyarla();
                return;
            }
            if (!Ayarlar.Acik("write_accepted", false) && !await Onayla(Dil.C("Yazma açılsın mı?"),
                Dil.C("Bu özellik yenidir ve henüz gerçek bir Mac'te doğrulanmadı. Diskteki önemli " +
                    "dosyaların başka yerde yedeği yoksa devam etmeyin.") +
                "\n\n" + Dil.C("Bu uyarı bir kez gösterilir."), Dil.C("Yazmayı aç"))) return;
            Ayarlar.Yaz("write_accepted", true);
            var birim = (HfsPlus)yer.B;
            HfsYazici y = null;
            string son = Dil.C("Disk denetleniyor…");
            var mesaj = await Yurut(son, t => y = HfsYazici.Ac(birim, t, x => son = Dil.C(x)), () => islemMetin.Text = son);
            if (kapanacak) { if (y != null) y.Kapat(); return; }
            yazici = y;
            if (mesaj == null) await Tazele();
            else await Bildir(Dil.C("Yazma açılmadı; diske hiçbir şey yazılmadı.") + "\n\n" + mesaj, true);
            DugmeleriAyarla();
        }

        /// <summary>Diski değiştiren kısa işler: yap, kesinleştir, listeyi tazele.</summary>
        async Task Degistir(string metin, Action<HfsYazici, CancellationToken> is_, string secilecek)
        {
            var y = yazici;
            var mesaj = await Yurut(metin, t =>
            {
                try { is_(y, t); }
                catch (YazmaDurduHatasi) { throw; }
                catch (Exception) { y.Bitir(); throw; }     // yapılan kısım tutarlı; kesinleştir
                y.Bitir();
            }, null);
            if (kapanacak) return;
            await Tazele(mesaj == null ? secilecek : null);
            if (mesaj != null) await Bildir(mesaj, true);
        }

        Task DosyaEkle()
        {
            if (DosyaKancasi != null) return MacaEkle(DosyaKancasi());
            var d = new OpenFileDialog
            {
                Multiselect = true, Title = Dil.C("Mac diskine eklenecek dosyalar"), Filter = Dil.C("Tüm dosyalar") + "|*.*",
                DereferenceLinks = false
            };
            return MacaEkle(d.ShowDialog(this) == true ? d.FileNames : null);
        }

        Task KlasorEkle()
        {
            string k = KlasorSec(Dil.C("Mac diskine eklenecek klasör"));
            return MacaEkle(string.IsNullOrEmpty(k) ? null : new[] { k });
        }

        async Task MacaEkle(string[] yollar)
        {
            if (yollar == null || yollar.Length == 0 || !YazilabilirMi()) return;
            var y = yazici;
            uint hedef = yer.Cnid;
            string sonYol = "";
            MacaKopyalayici k = null;
            long toplam = 0;
            var mesaj = await Yurut(Dil.C("Boyut hesaplanıyor…"), t =>
            {
                k = new MacaKopyalayici(y, t, x => sonYol = x);
                long n = k.BoyutHesapla(yollar);
                if (n > y.KullanilabilirBayt && !yollar.Any(x => VarMi(y, hedef, Path.GetFileName(x))))
                    throw new DiskHatasi(Dil.C("Hedefte yeterli yer yok. Gereken: {0}, boş: {1}.",
                        Bicim.Boyut(n), Bicim.Boyut(y.KullanilabilirBayt)));
                toplam = Math.Max(1, n);
                k.Kopyala(yollar, hedef);
            }, () => { if (k != null) Ilerleme(k.Sonuc, toplam, sonYol); });
            if (kapanacak) return;
            await Tazele(Path.GetFileName(yollar[0].TrimEnd('\\')));
            await KopyaOzeti(mesaj, k.Sonuc);
        }

        static bool VarMi(HfsYazici y, uint ust, string ad)
        {
            try { return y.Ara(ust, ad) != null; }
            catch (DiskHatasi) { return false; }
        }

        async Task YeniKlasor()
        {
            if (!YazilabilirMi()) return;
            uint c = yer.Cnid;
            string ad = await AdSor(Dil.C("Yeni klasör"), Dil.C("Yeni klasör"), Dil.C("Oluştur"));
            if (!string.IsNullOrEmpty(ad)) await Degistir(Dil.C("Klasör oluşturuluyor…"), (y, t) => y.KlasorAc(c, ad), ad);
        }

        async Task Adlandir()
        {
            var s = Secilenler();
            if (!YazilabilirMi() || s.Count != 1) return;
            string ad = await AdSor(Dil.C("Yeniden adlandır"), s[0].Ad, Dil.C("Yeniden adlandır"));
            if (!string.IsNullOrEmpty(ad) && ad != s[0].Ad)
                await Degistir(Dil.C("Yeniden adlandırılıyor…"), (y, t) => y.YenidenAdlandir(s[0], ad), ad);
        }

        async Task Sil()
        {
            var s = Secilenler();
            if (!YazilabilirMi() || s.Count == 0) return;
            var y0 = yazici;
            long adet = 0;
            var mesaj = await Yurut(Dil.C("Siliniyor…"), t => adet = s.Sum(o => y0.SilmeyiDenetle(o, t)), null);
            if (kapanacak) return;
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            string ne = s.Count == 1 ? "\"" + Satir.Goster(s[0].Ad) + "\"" : Dil.C("{0} seçili öğe", s.Count);
            if (!await Onayla(Dil.C("{0} kalıcı olarak silinsin mi?", ne),
                Dil.C("Alt öğelerle birlikte toplam {0} öğe silinecek.", adet) + "\n\n" +
                Dil.C("Mac'in Çöp Sepeti'ne taşınmaz ve geri alınamaz."), Dil.C("Kalıcı olarak sil"))) return;
            await Degistir(Dil.C("Siliniyor…"), (y, t) => { foreach (var o in s) y.Sil(o, t, () => { }); }, null);
        }

        // --- sürücü harfi, denetim, çıkarma ---

        Task<char> HarfSec(List<char> harfler)
        {
            var s = new TaskCompletionSource<char>();
            var m = new ContextMenu();
            foreach (char h in harfler)
            {
                char x = h;
                MenuEkle(m, "\uEDA2", h + ":", true, () => { s.TrySetResult(x); return Task.FromResult(0); });
            }
            // Kapanma, tıklamadan önce bildirilebilir; seçimin işlenmesi beklenir.
            m.Closed += (o, e) => Dispatcher.BeginInvoke(new Action(() => s.TrySetResult('\0')), DispatcherPriority.Background);
            MenuAc(surucu, m);
            return s.Task;
        }

        /// <summary>Tek tıkla bağlar: boş harfi kendisi seçer ve Gezgin'i açar.</summary>
        Task Bagla() { return Bagla('\0'); }

        async Task Bagla(char istenen)
        {
            if (Mesgul || yer == null || sunucu != null) return;
            var birim = yer.B;
            DavSunucu yeni = null;
            char h = '\0';
            var mesaj = await Yurut(Dil.C("Sürücü bağlanıyor…"), t =>
            {
                var acik = SurucuHarfi.Baglantilar();
                SurucuHarfi.OluleriKaldir(acik);
                SurucuHarfi.SinirGenislet(acik);
                if (SurucuHarfi.YoneticiMi()) SurucuHarfi.HizmetiBaslat();
                var harfler = SurucuHarfi.BosHarfler(acik);
                if (HarfKancasi != null) istenen = HarfKancasi(harfler);
                if (istenen != '\0') harfler = new List<char> { istenen };
                yeni = new DavSunucu(birim, () =>
                {
                    var y = yazici;
                    return y != null && y.Birim == birim ? y : null;
                });
                try { h = SurucuHarfi.Bagla(harfler, yeni.Unc); }
                catch { yeni.Dispose(); SurucuHarfi.SinirGeriAl(); throw; }
            }, null);
            if (mesaj != null) { await Bildir(mesaj, true); return; }
            sunucu = yeni;
            harf = h;
            Ayarlar.Yaz("drive", h.ToString());
            gorulenDegisim = sonDegisim = 0;
            sunucu.Hata += m => Dispatcher.BeginInvoke(new Action(() => YazmaHatasi(m)));
            baglantiSaati.Start();
            DugmeleriAyarla();
            if (kapanacak) { Close(); return; }
            GezginAc(h);
        }

        async Task HarfleBagla()
        {
            List<char> l = null;
            if (await Yurut(Dil.C("Sürücü bağlanıyor…"), t => l = SurucuHarfi.BosHarfler(), null) != null || l == null) return;
            char h = await HarfSec(l.OrderBy(x => x).ToList());
            if (h != '\0') await Bagla(h);
        }

        Task GezgindeAc()
        {
            if (sunucu != null) GezginAc(harf);
            return Task.FromResult(0);
        }

        /// <summary>Sürücü harfini kaldırır; bekleyen yazmalar tamamlanır. Kullanıcı vazgeçerse false.</summary>
        async Task<bool> Ayir(bool zorla = false)
        {
            if (Mesgul) return false;
            if (sunucu == null) return true;
            var s = sunucu;
            bool ayrildi = false;
            string metin = Dil.C("Sürücü ayrılıyor…");
            await Yurut(metin, t => ayrildi = SurucuHarfi.Ayir(harf, zorla), null);
            if (!ayrildi && !zorla)
            {
                // Yalnızca açık bir Gezgin penceresi varsa kaybedilecek bir şey yoktur; sorulmaz.
                if (s.AcikYazma && !await Onayla(Dil.C("{0}: sürücüsü yine de ayrılsın mı?", harf),
                    Dil.C("Sürücüde yazmak için açık bir dosya var.") + " " +
                    Dil.C("Açık dosyalardaki kaydedilmemiş değişiklikler kaybolur."), Dil.C("Yine de ayır"))) return false;
                await Yurut(metin, t => SurucuHarfi.Ayir(harf, true), null);
            }
            baglantiSaati.Stop();
            await Yurut(metin, t => { s.Dispose(); SurucuHarfi.SinirGeriAl(); }, null);
            sunucu = null;
            await Tazele();
            DugmeleriAyarla();
            return true;
        }

        /// <summary>Gezgin üzerinden yazarken disk hatası: sürücü ayrılır, disk kurtarma için yeniden açılır.</summary>
        async void YazmaHatasi(string m)
        {
            if (sunucu == null || !baglantiSaati.IsEnabled) return;
            baglantiSaati.Stop();
            while (Mesgul) await Task.Delay(100);
            await Ayir(true);
            await Bildir(m, true);
            var dosya = kaynak as DosyaKaynagi;
            if (acikDisk >= 0) await DiskAc(acikDisk);
            else if (dosya != null) await ImajAc(dosya.Yol);
        }

        /// <summary>Gezgin'deki değişiklikler durulunca pencereyi tazeler.</summary>
        async Task GezginDegisimi()
        {
            if (sunucu == null || Mesgul) return;
            int n = sunucu.Degisim;
            bool taze = n != gorulenDegisim && n == sonDegisim;
            sonDegisim = n;
            if (!taze) return;
            gorulenDegisim = n;
            await Tazele();
        }

        async Task Denetle()
        {
            if (Mesgul || yer == null) return;
            var birim = yer.B;
            string son = Dil.C("Disk denetleniyor…");
            var mesaj = await Yurut(son, t => birim.Denetle(t, x => son = Dil.C(x)), () => islemMetin.Text = son);
            if (kapanacak) return;
            await Kart(mesaj == null ? Dil.C("Disk yapısı sağlam") : Dil.C("Denetim tamamlanamadı"),
                mesaj ?? Dil.C("Dosya ve klasör kayıtlarında sorun bulunmadı. Diske hiçbir şey yazılmadı."),
                mesaj != null, null, false, null);
        }

        async Task Cikar()
        {
            int no = acikDisk;
            if (Mesgul || no < 0 || !await Ayir()) return;
            await DiskiKapat();
            var mesaj = await Yurut(Dil.C("Disk çıkarılıyor…"), t => DiskCikarma.Cikar(no), null);
            if (kapanacak) return;
            DiskleriYenile();
            if (mesaj == null) await Kart(Dil.C("Diski artık çıkarabilirsiniz"), "", false, null, false, null);
            else await Bildir(mesaj, true);
        }

        // --- kapanış ---

        async void KapanmayiSor()
        {
            if (await Onayla(Dil.C("Program kapatılsın mı?"), Dil.C("Süren işlem durdurulacak."), Dil.C("Durdur ve kapat")))
            {
                kapanacak = true;
                if (iptal != null) iptal.Cancel(); else Close();
            }
        }

        async void AyirVeKapat() { if (await Ayir()) Close(); }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (kartSonucu != null) KartBitir(false);
            if (Mesgul)
            {
                e.Cancel = true;
                if (iptal != null && !kapanacak) KapanmayiSor();
            }
            else if (sunucu != null)
            {
                e.Cancel = true;
                kapanacak = false;
                AyirVeKapat();
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            baglantiSaati.Stop();
            aygitSaati.Stop();
            if (onizlemeIptal != null) onizlemeIptal.Cancel();
            GeciciAcma.Temizle();
            if (sunucu != null) sunucu.Dispose();
            var y = yazici;
            yazici = null;
            string hata = y == null ? null : SonYazmalar(y);
            if (kaynak != null) kaynak.Dispose();
            if (hata != null && SoruKancasi == null)
                MessageBox.Show(hata, Uygulama.Ad, MessageBoxButton.OK, MessageBoxImage.Warning);
            base.OnClosed(e);
        }
    }
}
