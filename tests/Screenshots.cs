// Renders the README screenshots from the fictional demo disk; no real disk names appear in them.
// Usage: Screenshots.exe <demo image> <output folder>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacWinDiskBridge;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static class Screenshots
{
    static Pencere w;
    static FrameworkElement kok;

    static async Task Bekle(int ms = 700)
    {
        await Task.Delay(ms);
        while (w.Mesgul) await Task.Delay(20);
    }

    static void Sec(string ad)
    {
        var l = (ListView)kok.FindName("Liste");
        l.SelectedItems.Clear();
        l.SelectedItems.Add(l.Items.Cast<Satir>().First(x => x.Ad == ad));
    }

    static Task Cagir(string ad)
    {
        return (Task)typeof(Pencere).GetMethod(ad, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
    }

    static void Cek(string yol)
    {
        kok.UpdateLayout();
        var r = new RenderTargetBitmap((int)(kok.ActualWidth * 1.5), (int)(kok.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        r.Render(kok);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(yol)) e.Save(s);
    }

    [STAThread]
    static int Main(string[] a)
    {
        string gecici = Path.Combine(Path.GetTempPath(), "mwdb-shots-" + Guid.NewGuid().ToString("N"));
        Ayarlar.Klasor = gecici;
        KurtarmaKaydi.Klasor = KurtarmaKaydi.EskiKlasor = Path.Combine(gecici, "recovery");
        Dil.Ingilizce = true;
        Ayarlar.Yaz("theme", "light");
        Ayarlar.Yaz("updates", false);
        Pencere.DiskKancasi = () => new List<DiskBilgisi>
        {
            new DiskBilgisi { No = 1, Model = "Portable SSD", Boyut = 1000204886016, Mac = "APFS", Usb = true },
            new DiskBilgisi { No = 0, Model = "Internal SSD", Boyut = 512110190592 }
        };
        int kod = 0;
        w = new Pencere(a[0]) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40 };
        kok = (FrameworkElement)w.Content;
        w.Loaded += async (s, e) =>
        {
            try
            {
                await Bekle(1200);
                Sec("Photos 2026");
                await Cagir("SecileneGir");
                Sec("Sunset valley.png");
                await Bekle(1500);
                Cek(Path.Combine(a[1], "light.png"));
                Sec("Night ridge.png");
                ((Button)kok.FindName("TemaDugmesi")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Bekle(1500);
                Cek(Path.Combine(a[1], "dark.png"));
            }
            catch (Exception x) { kod = 1; Console.WriteLine(x); }
            w.Close();
        };
        new Application().Run(w);
        Directory.Delete(gecici, true);
        return kod;
    }
}
