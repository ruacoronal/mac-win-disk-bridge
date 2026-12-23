// Drives the real window (without a mouse) against APFS and HFS+ test images.
// Usage: UiTests.exe <apfs image> <hfs image> <work folder> [folder for screenshots]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacWinDiskBridge;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static class UiTests
{
    static Pencere w;
    static FrameworkElement kok;
    static int hata;
    static string ekranlar;
    static bool surucuVar;
    static readonly List<string> kutular = new List<string>();

    static void T(string ad, bool tamam)
    {
        if (!tamam) hata++;
        Console.WriteLine((tamam ? "ok    " : "FAIL  ") + ad);
    }

    static async Task Bekle()
    {
        await Task.Delay(300);
        while (w.Mesgul) await Task.Delay(20);
        await Task.Delay(120);
    }

    static X Al<X>(string ad) where X : class { return (X)kok.FindName(ad); }
    static bool Gorunur(string ad) { return Al<FrameworkElement>(ad).Visibility == Visibility.Visible; }

    static async Task Bas(string ad)
    {
        var b = Al<ButtonBase>(ad);
        if (!b.IsEnabled) throw new Exception(ad + " is disabled");
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Bekle();
    }

    static List<Satir> L { get { return Al<ListView>("Liste").Items.Cast<Satir>().ToList(); } }
    static bool Var(string ad) { return L.Any(x => x.Ad == ad); }

    static void Sec(params string[] adlar)
    {
        var l = Al<ListView>("Liste");
        l.SelectedItems.Clear();
        foreach (var n in adlar) l.SelectedItems.Add(L.First(x => x.Ad == n));
    }

    static async Task Cagir(string yontem)
    {
        await (Task)typeof(Pencere).GetMethod(yontem, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
        await Bekle();
    }

    static async Task Gir(string ad) { Sec(ad); await Cagir("SecileneGir"); }

    static void Cek(string ad)
    {
        if (ekranlar == null) return;
        kok.UpdateLayout();
        var r = new RenderTargetBitmap((int)(kok.ActualWidth * 1.5), (int)(kok.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        r.Render(kok);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(Path.Combine(ekranlar, ad + ".png"))) e.Save(s);
    }

    static void ResimYaz(string yol)
    {
        var r = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
        var g = new DrawingVisual();
        using (var c = g.RenderOpen())
            c.DrawRectangle(new LinearGradientBrush(Colors.SteelBlue, Colors.Orange, 60), null, new Rect(0, 0, 1600, 900));
        r.Render(g);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(yol)) e.Save(s);
    }

    [STAThread]
    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string is_ = a[2], ad = "Fatura 2026", acilan = null;
        ekranlar = a.Length > 3 ? a[3] : null;
        // Keep the user's settings and recovery records out of the test.
        Ayarlar.Klasor = Path.Combine(is_, "settings");
        KurtarmaKaydi.Klasor = Path.Combine(is_, "recovery");
        KurtarmaKaydi.EskiKlasor = Path.Combine(is_, "old-recovery");
        Dil.Ingilizce = false;
        Ayarlar.Yaz("theme", "light");
        Ayarlar.Yaz("updates", false);
        string klasor = Path.Combine(is_, "Windows klasörü"), inen = Path.Combine(is_, "inen");
        Directory.CreateDirectory(Path.Combine(klasor, "alt"));
        Directory.CreateDirectory(inen);
        File.WriteAllText(Path.Combine(klasor, "alt", "şiir.txt"), "merhaba dünya");
        File.WriteAllText(Path.Combine(klasor, "bozuk.jpg"), "not an image");
        ResimYaz(Path.Combine(klasor, "resim.png"));
        string belge = Path.Combine(is_, "Özet raporu.docx"), duz = Path.Combine(is_, "duz.img");
        File.WriteAllText(belge, new string('x', 70000));
        File.WriteAllBytes(duz, new byte[3000000]);
        bool cevap = true;
        char harf = '\0', gezgin = '\0';
        Pencere.SoruKancasi = (b, m) => { kutular.Add(b + " | " + m.Replace("\n", " ")); return cevap; };
        Pencere.AdKancasi = (b, e) => ad;
        Pencere.KlasorKancasi = b => b.Contains("eklenecek") ? klasor : inen;
        Pencere.DosyaKancasi = () => new[] { belge };
        Pencere.HarfKancasi = l => harf = l.Last();
        Pencere.GezginAc = c => gezgin = c;
        Pencere.DiskKancasi = () => new System.Collections.Generic.List<DiskBilgisi>();     // never open a real disk
        Pencere.DosyaAc = y => acilan = y;
        // Windows Server (CI) has no WebClient service, so drive letters cannot be tested there.
        surucuVar = System.ServiceProcess.ServiceController.GetServices().Any(s => s.ServiceName == "WebClient");

        w = new Pencere(a[0]) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0,
            ShowActivated = false, ShowInTaskbar = false };     // off-screen: does not disturb whoever is at the PC
        kok = (FrameworkElement)w.Content;
        w.Loaded += async (s, e) =>
        {
            try
            {
                await Bekle();
                await Task.Delay(400);
                await Apfs(inen, () => acilan, () => harf, () => gezgin);
                await w.ImajAc(a[1]);
                await Bekle();
                await Hfs(inen, x => ad = x, x => cevap = x, () => harf);
                await w.ImajAc(duz);
                await Bekle();
                T("image without a Mac volume is explained", Al<TextBlock>("BosBaslik").Text == "Disk açılamadı"
                    && Al<TextBlock>("BosMetin").Text.Contains("Mac bölümü yok"));
                Cek("no-volume");
            }
            catch (Exception x) { hata++; Console.WriteLine("FAIL  " + x); }
            w.Close();
        };
        new Application().Run(w);
        T("temporary copies removed on exit", acilan != null && !File.Exists(acilan));
        foreach (var x in kutular) Console.WriteLine("      dialog: " + (x.Length > 150 ? x.Substring(0, 150) + "…" : x));
        Console.WriteLine(hata + " failures" + (surucuVar ? "" : "  (drive letter tests skipped: no WebClient service)"));
        return hata;
    }

    static async Task Apfs(string inen, Func<string> acilan, Func<char> harf, Func<char> gezgin)
    {
        T("APFS opens", Var("Belgeler") && Al<TextBlock>("AlanTur").Text == "APFS");
        T("writing is off for APFS", !Al<CheckBox>("Yazma").IsEnabled && !Al<Button>("Ekle").IsEnabled);
        Cek("apfs");
        await Gir("Belgeler");
        T("folder opens", Al<TextBlock>("Baslik").Text == "Belgeler" && L.Count >= 6);
        Sec("büyük.bin", "seyrek.dat");
        await Bekle();
        await Bas("Indir");
        string kopya = Path.Combine(inen, "büyük.bin");
        T("APFS copy", File.Exists(kopya) && new FileInfo(kopya).Length == 3000001);
        T("copy is verified", kutular.Last().Contains("2 dosya SHA-256 ile doğrulandı"));
        await Bas("Geri");
        await Gir("Çok Dosya");
        int n = L.Count;
        Al<TextBox>("Arama").Text = "00012";
        await Bekle();
        T("filter in folder", n >= 100 && L.Count == 1);
        Al<TextBox>("Arama").Text = "derin.txt";
        await Bekle();
        T("filter with no match", Gorunur("Bos"));
        await Cagir("TumDiskteAra");
        T("whole-disk search finds a deep file", L.Count == 1 && L[0].Ad == "derin.txt" && L[0].Yer.Count(c => c == '/') == 12);
        Sec("derin.txt");
        Cek("search");
        T("search results cannot be edited", !Al<Button>("Sil").IsEnabled);
        await Bekle();
        T("text preview", Gorunur("BilgiMetinKutusu") && Al<TextBlock>("BilgiMetin").Text == "derin");
        await Cagir("SecileneGir");
        T("document opens from a read-only copy", acilan() != null && File.ReadAllText(acilan()) == "derin"
            && new FileInfo(acilan()).IsReadOnly);
        await Bas("Geri");
        await Bas("Ileri");
        T("back and forward", L.Count == 1);
        await Cagir("UsteCik");
        T("up", Var("Belgeler"));
        Sec("Çok Dosya");
        await Bas("BilgiBoyut");
        T("folder size", Al<TextBlock>("BilgiBoyutu").Text.EndsWith(" B)"));
        await Cagir("Denetle");
        T("APFS check", kutular.Last().StartsWith("Disk yapısı sağlam"));
        if (!surucuVar) return;
        int soru = kutular.Count;
        await Bas("Surucu");
        string d = harf() + ":\\";
        T("APFS as drive " + d, gezgin() == harf() && File.ReadAllBytes(d + "Belgeler\\büyük.bin").SequenceEqual(File.ReadAllBytes(kopya)));
        bool red = false;
        await Task.Run(() => { try { File.WriteAllText(d + "olmaz.txt", "x"); } catch (Exception) { red = true; } });
        T("write to APFS drive is refused", red);
        await Bas("Surucu");
        T("unmount", !Directory.Exists(d));
        T("mounting and unmounting ask nothing", kutular.Count == soru);
    }

    static async Task Hfs(string inen, Action<string> ad, Action<bool> cevap, Func<char> harf)
    {
        T("HFS+ opens", Al<TextBlock>("AlanTur").Text.StartsWith("HFS") && Al<CheckBox>("Yazma").IsEnabled);
        cevap(false);
        await Bas("Yazma");
        T("writing needs consent", Al<CheckBox>("Yazma").IsChecked == false && !Al<Button>("Ekle").IsEnabled);
        cevap(true);
        await Bas("Yazma");
        T("writing on", Al<CheckBox>("Yazma").IsChecked == true && Al<Button>("Ekle").IsEnabled);
        await Cagir("YeniKlasor");
        T("new folder", Var("Fatura 2026"));
        await Gir("Fatura 2026");
        await Cagir("DosyaEkle");
        await Cagir("KlasorEkle");
        T("add file and folder", L.Count == 2);
        Sec("Özet raporu.docx");
        ad("Çok özel.docx");
        await Bas("Adlandir");
        T("rename", Var("Çok özel.docx") && ((Satir)Al<ListView>("Liste").SelectedItem).Ad == "Çok özel.docx");
        await Gir("Windows klasörü");
        Sec("resim.png");
        await Bekle();
        await Task.Delay(500);
        var r = Al<Image>("BilgiResim").Source as BitmapSource;
        T("image preview", Gorunur("BilgiResim") && r != null && r.PixelWidth == 720);
        Cek("preview");
        Sec("bozuk.jpg");
        await Bekle();
        await Task.Delay(300);
        T("damaged image is reported, not fatal", Gorunur("BilgiNot") && !Gorunur("BilgiResim"));
        await Cagir("UsteCik");
        await Cagir("UsteCik");
        Sec("Çok Dosya");
        cevap(false);
        await Bas("Sil");
        T("delete needs consent", Var("Çok Dosya"));
        cevap(true);
        await Bas("Sil");
        T("delete", !Var("Çok Dosya"));
        if (surucuVar)
        {
            await Bas("Surucu");
            await Task.Run(() => File.WriteAllText(harf() + ":\\gezginden.txt", "selam"));
            await Task.Delay(3500);
            await Bekle();
            T("change made in Explorer appears", Var("gezginden.txt"));
            await Bas("Surucu");
        }
        Sec("sabit1");
        await Bas("Sil");
        T("hard link is protected", Var("sabit1"));
        Sec("Fatura 2026");
        await Bas("Indir");
        T("HFS+ copy", File.Exists(Path.Combine(inen, "Fatura 2026", "Windows klasörü", "alt", "şiir.txt")));
        await Bas("DilDugmesi");
        await Bas("TemaDugmesi");
        T("English", (string)Al<CheckBox>("Yazma").Content == "Writing");
        // the real dialogs
        Pencere.SoruKancasi = null;
        Pencere.AdKancasi = null;
        Sec("Belgeler");
        Al<Button>("Sil").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(1200);
        T("delete dialog shown", Gorunur("Perde"));
        Cek("dialog-dark");
        await Bas("KartVazgec");
        T("cancel keeps the folder", Var("Belgeler") && !Gorunur("Perde"));
        await Bas("TemaDugmesi");
        await Bas("DilDugmesi");
        Al<Button>("Adlandir").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(600);
        Al<TextBox>("KartKutu").Text = "Belgeler 2";
        await Bas("KartTamam");
        await Bekle();
        T("rename in dialog", Var("Belgeler 2"));
        var t = (Task)typeof(Pencere).GetMethod("Hakkinda", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
        await Task.Delay(500);
        Cek("about");
        await Bas("KartVazgec");
        await t;
        w.WindowState = WindowState.Maximized;
        await Task.Delay(500);
        var ust = kok.PointToScreen(new Point(0, 0));
        T("maximized content stays on screen", ust.X >= SystemParameters.WorkArea.Left - 1 && ust.Y >= SystemParameters.WorkArea.Top - 1);
        w.WindowState = WindowState.Normal;
        Pencere.SoruKancasi = (b, m) => { kutular.Add(b + " | " + m.Replace("\n", " ")); return true; };
    }
}
