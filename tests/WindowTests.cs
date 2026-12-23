// The window is built but never shown. Drive letters come from a fake layer and disks from memory, so no real
// disk, drive letter, service or tray icon is touched and the internet is not used.
// Usage: WindowTests.exe <HFS+ image folder> <work folder> <APFS image folder> <folder from extras_make.py>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MacWinDiskBridge;
using Microsoft.Win32;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

class FakeDrive : ISurucu
{
    public Func<HfsYazici> Writer;
    public bool Unmounted, Disposed, Busy;
    public char Harf { get; set; }
    public bool AcikYazma { get { return Busy; } }
    public int Degisim { get { return 0; } }
    public event Action<string> Hata;
    public event Action<string> Yuklenemedi;
    public bool Ayir(bool zorla) { Unmounted = true; return true; }
    public void Dispose() { Disposed = true; }
    public void Fail(string m) { Hata(m); }
    public void FailUpload(string m) { Yuklenemedi(m); }
}

class FakeLayer : ISurucuKatmani
{
    public readonly List<FakeDrive> Drives = new List<FakeDrive>();
    public List<char> BosHarfler() { return "MNOP".Where(c => !Drives.Any(d => d.Harf == c && !d.Unmounted)).ToList(); }
    public void Topla() { }
    public ISurucu Bagla(Birim b, Func<HfsYazici> yazici, char istenen)
    {
        var d = new FakeDrive { Writer = yazici, Harf = istenen != '\0' ? istenen : BosHarfler()[0] };
        Drives.Add(d);
        return d;
    }
}

class FakeTray : ITepsi
{
    public string Text, News = "";
    public void Haber(string metin) { News = metin; }
    public void Goster(string metin, string ac, string kapat) { Text = metin; }
    public void Gizle() { Text = null; }
    public void Dispose() { Gizle(); }
}

/// <summary>A disk in memory that can be pulled out.</summary>
class PullableDisk : FakeDisk
{
    public bool Gone, Closed;
    public ManualResetEvent CheckGate;      // holds the answer to "is it still the same disk?"
    public Action OnWrite;
    public PullableDisk(Pages p) : base(p) { Ad = "Disk"; }
    public override bool HalaAyni()
    {
        bool same = !Gone;
        if (CheckGate != null) CheckGate.WaitOne();
        return same;
    }
    protected override void HamYaz(long konum, byte[] b, int n)
    {
        if (OnWrite != null) OnWrite();
        base.HamYaz(konum, b, n);
    }
    public override void Dispose() { Closed = true; }
}

static partial class WindowTests
{
    static int failed;
    static Pencere w;
    static FrameworkElement root;
    static readonly FakeLayer layer = new FakeLayer();
    static bool answer = true;
    static readonly List<string> questions = new List<string>();

    static string last = "the start";
    static int steps;
    static void T(string name, bool ok)
    {
        if (!ok) failed++;
        last = name;
        steps++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
    }

    /// <summary>A window that waits for itself would hang the whole run without a word.</summary>
    static void Watch()
    {
        new Thread(() =>
        {
            for (int seen = -1; seen != steps; )
            {
                seen = steps;
                Thread.Sleep(60000);
            }
            Console.WriteLine("FAIL  no progress for a minute after: " + last);
            Environment.Exit(1);
        }) { IsBackground = true }.Start();
    }

    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static object Field(string name) { return typeof(Pencere).GetField(name, Any).GetValue(w); }
    static int Waiting { get { return ((System.Collections.ICollection)Field("bekleyen")).Count; } }

    static Task Call(string name, params object[] a)
    {
        var m = typeof(Pencere).GetMethods(Any).First(x => x.Name == name && x.GetParameters().Length == a.Length);
        return m.Invoke(w, a) as Task ?? Task.FromResult(0);
    }

    static string Strip { get { return ((Border)root.FindName("Serit")).Visibility == Visibility.Visible ? ((TextBlock)root.FindName("SeritMetin")).Text : ""; } }

    static void Draw(string file, int width = 1180, int height = 740)
    {
        ((UIElement)root.FindName("Liste")).BeginAnimation(UIElement.OpacityProperty, null);      // skip the fade-in
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var r = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        r.Render(root);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(file)) e.Save(s);
    }

    static async Task Run(string images, string work)
    {
        string a = Path.Combine(work, "a.img"), b = Path.Combine(work, "b.img");
        File.Copy(Path.Combine(images, "gunluk.img"), a, true);
        File.Copy(Path.Combine(images, "hfsx.img"), b, true);
        Ayarlar.Yaz("write_accepted", true);

        await w.ImajAc(a);
        T("image opens without a window", Field("yer") != null);
        await Call("Bagla");
        var first = layer.Drives[0];
        T("one click mounts", Field("sunucu") == first && questions.Count == 0);
        await Call("YazmayiDegistir");
        T("writing reaches the drive", first.Writer() != null);
        first.FailUpload("big.bin: too large");
        await Dispatcher.Yield(DispatcherPriority.Background);
        T("a failed upload is shown", Strip.Contains("big.bin"));

        await w.ImajAc(b);
        T("opening another disk keeps the drive, read-only", Waiting == 1 && !first.Unmounted && first.Writer() == null);
        await Call("Bagla");
        var second = layer.Drives[1];
        T("two disks have two letters", second.Harf != first.Harf && Field("sunucu") == second);
        T("no question was asked", questions.Count == 0);
        Draw(Path.Combine(work, "two-drives.png"));

        await w.ImajAc(Path.Combine(work, ".", "A.IMG"));
        T("the same image is not opened twice", layer.Drives.Count == 2 && Field("sunucu") == first && Waiting == 1);
        await Call("YazmayiDegistir");
        T("writing can be enabled again", first.Writer() != null && second.Writer() == null);
        first.Busy = true;
        answer = false;
        await w.ImajAc(b);
        T("a copy in progress is not cut off without asking", questions.Count == 1 && Field("sunucu") == first && first.Writer() != null);
        first.Busy = false;
        answer = true;
        questions.Clear();

        var disk = new PullableDisk(Pages.Load(Path.Combine(images, "kucuk.img")));
        await Call("Ac", (Func<Kaynak>)(() => disk), 7, null);
        await Call("Bagla");
        var third = layer.Drives[2];
        await w.ImajAc(b);
        T("three disks", Waiting == 2 && Field("sunucu") == second);
        disk.Gone = true;
        await Call("AygitDenetle");
        T("a pulled-out disk in the background is unmounted", third.Unmounted && third.Disposed && disk.Closed && Waiting == 1);

        disk = new PullableDisk(Pages.Load(Path.Combine(images, "kucuk.img")));
        await Call("Ac", (Func<Kaynak>)(() => disk), 7, null);
        await Call("YazmayiDegistir");
        await Call("Bagla");
        var fourth = layer.Drives[3];
        fourth.Writer().KlasorAc(2, "pending");            // changed in memory, not on the disk yet
        int events = disk.Events;
        T("there is a pending change", fourth.Writer().Bekleyen > 0);
        disk.Gone = true;
        await Call("AygitDenetle");
        T("the open disk pulled out: nothing more is written", fourth.Unmounted && fourth.Writer() == null && disk.Closed &&
            disk.Events == events && Field("kaynak") == null && Strip != "");

        // The answer about the old disk arrives after another disk was opened
        Func<PullableDisk> insert = () => new PullableDisk(Pages.Load(Path.Combine(images, "gunluk.img")));
        string c = Path.Combine(work, "c.img"), big = Path.Combine(work, "big.bin");
        File.Copy(Path.Combine(images, "gunluk.img"), c, true);
        File.WriteAllBytes(big, new byte[5 << 20]);
        disk = insert();
        await Call("Ac", (Func<Kaynak>)(() => disk), 7, null);
        disk.Gone = true;
        disk.CheckGate = new ManualResetEvent(false);
        var check = Call("AygitDenetle");
        await w.ImajAc(c);
        await Call("YazmayiDegistir");
        var writer = (HfsYazici)Field("yazici");
        disk.CheckGate.Set();
        await check;
        T("a late answer about the old disk does not touch the new one", writer != null && !writer.Kapali && Field("yazici") == writer
            && Field("kaynak") is DosyaKaynagi);

        // ... or after a copy was started
        disk = insert();
        await Call("Ac", (Func<Kaynak>)(() => disk), 7, null);
        await Call("YazmayiDegistir");
        disk.Gone = true;
        disk.CheckGate = new ManualResetEvent(false);
        check = Call("AygitDenetle");
        var writing = new ManualResetEvent(false);
        var goOn = new ManualResetEvent(false);
        disk.OnWrite = () => { writing.Set(); goOn.WaitOne(); };
        var copy = Call("MacaEkle", (object)new[] { big });
        await Task.Run(() => writing.WaitOne());
        disk.CheckGate.Set();
        await Task.WhenAny(check, Task.Delay(1000));
        T("a late answer does not close the disk under a running copy", !disk.Closed && w.Mesgul && Field("kaynak") == disk);
        goOn.Set();
        await copy;
        await check;
        await Call("AygitDenetle");
        T("the disk is closed after the copy", disk.Closed && Field("kaynak") == null);

        // The same for a disk in the background
        var back = insert();
        await Call("Ac", (Func<Kaynak>)(() => back), 7, null);
        await Call("Bagla");
        var backDrive = layer.Drives.Last();
        disk = insert();
        await Call("Ac", (Func<Kaynak>)(() => disk), 8, null);
        await Call("YazmayiDegistir");
        writing = new ManualResetEvent(false);
        goOn = new ManualResetEvent(false);
        disk.OnWrite = () => { writing.Set(); goOn.WaitOne(); };
        back.Gone = true;
        back.CheckGate = new ManualResetEvent(false);
        check = Call("AygitDenetle");
        copy = Call("MacaEkle", (object)new[] { big });
        await Task.Run(() => writing.WaitOne());
        back.CheckGate.Set();
        await Task.WhenAny(check, Task.Delay(1000));
        T("a late answer about a disk in the background leaves a running copy alone", !backDrive.Unmounted && !back.Closed && w.Mesgul);
        goOn.Set();
        await copy;
        await check;
        await Call("AygitDenetle");
        T("it is unmounted after the copy, and the copy is complete", backDrive.Unmounted && back.Closed && !disk.Closed
            && ((HfsYazici)Field("yazici")).Ara(2, "big.bin").Boyut == 5 << 20);

        // The open disk moves to the background while it is being checked
        disk = insert();
        await Call("Ac", (Func<Kaynak>)(() => disk), 7, null);
        await Call("Bagla");
        backDrive = layer.Drives.Last();
        int before = Waiting;
        disk.Gone = true;
        disk.CheckGate = new ManualResetEvent(false);
        check = Call("AygitDenetle");
        await w.ImajAc(c);
        disk.CheckGate.Set();
        await check;
        await Call("AygitDenetle");
        T("a disk that moved to the background meanwhile is unmounted there", backDrive.Unmounted && disk.Closed && Waiting == before
            && Field("kaynak") is DosyaKaynagi);
        questions.Clear();

        // Sleep in the middle of a copy
        disk = insert();
        await Call("Ac", (Func<Kaynak>)(() => disk), 7, null);
        await Call("YazmayiDegistir");
        writer = (HfsYazici)Field("yazici");
        writing = new ManualResetEvent(false);
        goOn = new ManualResetEvent(false);
        disk.OnWrite = () => { writing.Set(); goOn.WaitOne(); };
        copy = Call("MacaEkle", (object)new[] { big });
        await Task.Run(() => writing.WaitOne());
        var release = Task.Delay(200).ContinueWith(x => goOn.Set());
        await Call("UykuOncesi");
        events = disk.Events;
        T("sleep closes writing during a copy", writer.Kapali);
        await copy;
        T("nothing is written after that", disk.Events == events && new HfsPlus(disk, 0, disk.Boyut).Ara(2, "big.bin") == null);
        await Call("UykuSonrasi");
        T("the reason is shown after waking up", Strip.Contains("sleep") && Field("yazici") == null);
        questions.Clear();

        // Turning writing off while Explorer still has a file open
        await w.ImajAc(c);
        await Call("YazmayiDegistir");
        await Call("Bagla");
        var fifth = layer.Drives.Last();
        fifth.Busy = true;
        answer = false;
        await Call("YazmayiDegistir");
        T("turning writing off asks while a file is open", questions.Count == 1 && fifth.Writer() != null);
        answer = true;
        await Call("YazmayiDegistir");
        T("and does it after a yes", questions.Count == 2 && fifth.Writer() == null);
        fifth.Busy = false;
        questions.Clear();

        await w.ImajAc(a);
        await Call("YazmayiDegistir");
        await Call("UykuOncesi");
        T("sleep closes writing", first.Writer().Kapali);
        await Call("UykuSonrasi");
        T("and says so afterwards", Strip != "");

        // An interrupted write whose record no longer fits the disk
        string halfway = Path.Combine(Path.GetDirectoryName(a), "halfway.img");
        File.Copy(a, halfway, true);
        using (var k = new DosyaKaynagi(halfway))
        {
            var d = new Degisim { Konum = 1024, Eski = new byte[512], Yeni = new byte[512] };
            KurtarmaKaydi.Yaz(KurtarmaKaydi.Kimlik(k, 0), new List<Degisim> { d });
        }
        await w.ImajAc(halfway);
        T("a write that cannot be completed is mentioned, with First Aid", Strip.Contains("could not be completed") && Strip.Contains("First Aid"));
        await w.ImajAc(a);

        // Copies that a crash left behind
        string rest = Path.Combine(Ayarlar.Klasor, "not-copied", "0123.part");
        Directory.CreateDirectory(Path.GetDirectoryName(rest));
        File.WriteAllText(rest, "half");
        bool tells = typeof(Pencere).GetMethods(Any).Any(x => x.Name == "KalanlariBildir");
        if (tells) await Call("KalanlariBildir");
        T("a copy left by a crash is mentioned and kept", tells && Strip.Contains(Path.GetDirectoryName(rest)) && File.Exists(rest));

        // Accessible names
        foreach (string n in new[] { "Kucult", "Buyut", "Kapat", "Geri", "Ileri", "Yenile", "TemaDugmesi", "DilDugmesi", "Adlandir", "Sil",
            "Diger", "BilgiDugmesi", "SeritKapat", "Diskler", "Araclar", "Suzgec", "Liste", "IslemCubuk", "AlanCubuk", "Arama" })
            if (string.IsNullOrEmpty(AutomationProperties.GetName((DependencyObject)root.FindName(n)))) T("accessible name: " + n, false);
        var row = ((ListView)root.FindName("Liste")).Items.Cast<Satir>().First(x => !x.O.Klasor);
        T("rows are read with type and size", row.Okunus.StartsWith(row.Ad + ", ") && row.Okunus.Contains(row.Boyut));

        T("percent sign follows the language", Percent(true) == "45%" && Percent(false) == "%45");

        // High contrast
        Dil.Ingilizce = true;
        var theme = typeof(Pencere).Assembly.GetType("MacWinDiskBridge.Tema");
        var normal = ((SolidColorBrush)root.Resources["SeciliMetin"]).Color;
        T("normal theme: selected text keeps its color", normal == ((SolidColorBrush)root.Resources["Metin"]).Color);
        theme.GetField("Karsitlik").SetValue(null, (Func<bool>)(() => true));
        theme.GetMethod("Uygula").Invoke(null, new object[] { root.Resources });
        Func<string, Color> color = n => ((SolidColorBrush)root.Resources[n]).Color;
        T("high contrast uses the colors of Windows", color("Zemin") == SystemColors.WindowColor && color("Metin") == SystemColors.WindowTextColor
            && color("SeciliZemin") == SystemColors.HighlightColor && color("SeciliMetin") == SystemColors.HighlightTextColor);
        Draw(Path.Combine(work, "high-contrast.png"));
        theme.GetField("Karsitlik").SetValue(null, (Func<bool>)(() => false));
        theme.GetMethod("Uygula").Invoke(null, new object[] { root.Resources });

        // New versions
        int asked = 0;
        Ayarlar.Yaz("updates", false);
        Guncelleme.Getir = () => { asked++; return "[{\"tag_name\": \"v99.1.0\"},{\"tag_name\":\"v0.1.0\"}]"; };
        await Call("SurumDenetle");
        T("the internet is not used when turned off", asked == 0);
        Ayarlar.Yaz("updates", true);
        await Call("SurumDenetle");
        await Call("SurumDenetle");
        T("at most one check a day, and the new version is shown", asked == 1 && NewStrip.Contains("99.1.0"));
        asked = 0;
        Guncelleme.Getir = () => { asked++; throw new IOException(); };
        T("a failed check is not repeated the same day", Guncelleme.Denetle(new DateTime(2030, 1, 1)) == null
            && Guncelleme.Denetle(new DateTime(2030, 1, 1)) == null && asked == 1);
        T("versions are compared as numbers", Guncelleme.Yeni("{\"tag_name\":\"v0.10.0\"}", "0.9.1") == "0.10.0" &&
            Guncelleme.Yeni("{\"tag_name\":\"v0.9.0\"}", "0.9.1") == null && Guncelleme.Yeni("<html>", "0.9.1") == null);

        await Updates(work);
        await WindowsDisks(Path.Combine(work, "windows"));

        // Closing
        var tray = new FakeTray();
        Pencere.TepsiKancasi = () => tray;
        Ayarlar.Yaz("tray", true);
        disk = insert();
        await Call("Ac", (Func<Kaynak>)(() => disk), 9, null);
        await Call("YazmayiDegistir");
        await Call("Bagla");
        int mounted = layer.Drives.Count(d => !d.Unmounted);
        w.Close();
        T("closing keeps the drives when chosen", tray.Text != null && layer.Drives.Count(d => !d.Unmounted) == mounted && mounted >= 2);
        layer.Drives.Last(d => !d.Unmounted).FailUpload("lost.bin: kept");
        await Dispatcher.Yield(DispatcherPriority.Background);
        T("the tray icon tells about a failed upload", tray.News.Contains("lost.bin"));
        await Call("UykuOncesi");
        await Call("UykuSonrasi");
        T("the tray icon tells that sleep closed writing", tray.News.Contains("sleep"));
        disk.Gone = true;
        await Call("AygitDenetle");
        T("the tray icon tells that the disk is gone", disk.Closed && tray.News.Contains("connection") && tray.News == Strip.Split('\n')[0]);
        bool closed = false;
        w.Closed += (s, e) => closed = true;
        Ayarlar.Yaz("tray", false);
        w.Close();
        for (int i = 0; i < 100 && !closed; i++) await Task.Delay(50);
        T("otherwise every drive is unmounted first", closed && layer.Drives.All(d => d.Unmounted && d.Disposed));
        T("no question was asked at all", questions.Count == 0);
    }

    static string extras;

    static string NewStrip { get { return ((UIElement)root.FindName("YeniSerit")).Visibility == Visibility.Visible ? ((TextBlock)root.FindName("YeniMetin")).Text : ""; } }

    /// <summary>The network and the installed folder are replaced; the setup file is the real one, but is never started.</summary>
    static async Task Updates(string work)
    {
        string here = AppDomain.CurrentDomain.BaseDirectory, now = Uygulama.Surum;
        byte[] setup = File.ReadAllBytes(Path.Combine(here, "MacWinDiskBridge-Setup.exe")), sent = setup;
        string hash;
        using (var h = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(h.ComputeHash(setup)).Replace("-", "").ToLowerInvariant();
        string sums = new string('0', 64) + "  MacWinDiskBridge.exe\r\n" + hash + "  MacWinDiskBridge-Setup.exe\r\n";
        string good = "https://release-assets.githubusercontent.com/x?name=", storage = good;
        var visited = new List<string>();
        Guncelleme.Klasor = Path.Combine(work, "Program Files", "MacWinDiskBridge");
        Guncelleme.Iste = u =>
        {
            visited.Add(u.AbsoluteUri);
            string name = u.AbsoluteUri.Substring(u.AbsoluteUri.LastIndexOfAny(new[] { '/', '=' }) + 1);
            if (u.Host == "github.com") return new Guncelleme.Yanit { Yeni = new Uri(storage + name) };
            byte[] b = name == "SHA256SUMS.txt" ? Encoding.ASCII.GetBytes(sums) : sent;
            return new Guncelleme.Yanit { Govde = new MemoryStream(b), Boyut = b.Length };
        };
        string folder = Path.Combine(Guncelleme.Klasor, "update");
        Func<string, string> get = v => { try { return Guncelleme.Indir(v, CancellationToken.None, (x, y) => { }); } catch (DiskHatasi e) { return "refused: " + e.Message; } };
        Func<string, bool> refused = why => { string r = get(now); return r.StartsWith("refused: ") && r.Contains(why) && !Directory.Exists(folder); };

        string file = get(now);
        T("update: a matching setup file is accepted", file == Path.Combine(folder, "MacWinDiskBridge-Setup.exe") && File.ReadAllBytes(file).SequenceEqual(setup));
        T("update: only the release of that version is asked for", visited[0] == "https://github.com/ruacoronal/mac-win-disk-bridge/releases/download/v" + now + "/SHA256SUMS.txt");
        sent = (byte[])setup.Clone();
        sent[sent.Length / 2] ^= 1;
        T("update: one changed bit is refused, the file is deleted", refused("could not be verified"));
        sent = setup.Take(setup.Length - 1).ToArray();
        T("update: an incomplete file is refused", refused("could not be verified"));
        sent = setup;
        string all = sums;
        sums = new string('0', 64) + "  MacWinDiskBridge.exe\r\n";
        T("update: without a checksum nothing is accepted", refused("could not be verified"));
        sums = hash + "  evil-MacWinDiskBridge-Setup.exe\n" + hash + "  MacWinDiskBridge-Setup.exe.txt\n";
        T("update: the checksum of another file does not count", refused("could not be verified"));
        sums = new string('x', 1 << 17);
        T("update: an oversized checksum file is refused", refused("larger than expected"));
        sums = all;
        T("update: a setup file of another version is refused", get("99.1.0").Contains("could not be verified") && !Directory.Exists(folder));
        foreach (string bad in new[] { "http://release-assets.githubusercontent.com/", "https://example.com/", "https://githubusercontent.com.example.com/",
            "https://evilgithubusercontent.com/", "https://github.com@example.com/", "https://release-assets.githubusercontent.com:8443/", "file:///C:/" })
        {
            storage = bad;
            visited.Clear();
            T("update: not followed to " + bad, refused("unexpected address") && visited.Count == 1);
        }
        storage = "https://github.com/loop/";
        T("update: endless redirects end", refused("Could not connect"));
        storage = good;
        var stop = new CancellationTokenSource();
        bool stopped = false;
        try { Guncelleme.Indir(now, stop.Token, (x, y) => stop.Cancel()); } catch (OperationCanceledException) { stopped = true; }
        T("update: canceling leaves no file", stopped && !Directory.Exists(folder));

        // In the window. A copy that was not installed only opens the web page.
        string started = null;
        Guncelleme.Baslat = (f, arg) => started = f + "|" + arg;
        Guncelleme.Calisan = Path.Combine(work, "MacWinDiskBridge.exe");
        T("update: a copy that is not installed does not replace itself", !Guncelleme.Kurulu);
        Guncelleme.Calisan = Path.Combine(Guncelleme.Klasor, "MacWinDiskBridge.exe");
        await Call("SurumBildir", now);
        T("update: the button is offered", NewStrip.Contains(now) && (string)((Button)root.FindName("Guncelle")).Content == "Update");
        var said = new List<string>();
        var before = Pencere.SoruKancasi;
        Pencere.SoruKancasi = (t, m) => { said.Add(t + "|" + m); return true; };
        sent = new byte[100];
        await Call("Guncelle");
        T("update: a failure is shown and the program stays open", said.Count == 1 && said[0].Contains("could not be verified") && Field("kurulacak") == null && started == null);
        said.Clear();
        Guncelleme.Getir = () => "[]";
        await Call("SurumAra");
        T("update: asking says when there is none", said.Count == 1 && said[0].Contains("up to date"));
        said.Clear();
        Guncelleme.Getir = () => { throw new System.Net.WebException(); };
        await Call("SurumAra");
        T("update: asking says when there is no connection", said.Count == 1 && said[0].Contains("Could not connect"));
        Pencere.SoruKancasi = before;
        sent = setup;
        Guncelleme.Kur(get(now));
        T("update: the setup is told which process to wait for", started == file + "|/update " + System.Diagnostics.Process.GetCurrentProcess().Id);
        Guncelleme.Temizle();
        Draw(Path.Combine(work, "update.png"));
    }

    static async Task Everything(string images, string apfs, string work)
    {
        await ReadOnlyFeatures(images, apfs, work);
        layer.Drives.Clear();
        questions.Clear();
        await Run(images, work);
    }

    static string Percent(bool english) { Dil.Ingilizce = english; return Dil.Yuzde(45); }

    static void Limits(string work)
    {
        string key = @"Software\MwdbTest-" + Guid.NewGuid().ToString("N");
        var hive = PrivateHive.Open(Path.Combine(work, "registry.hiv"));
        Func<WebClientSinir> make = () => new WebClientSinir
        {
            Kok = hive, Hizmet = key + @"\Service", Program = key + @"\Program", Isaret = @"Local\" + key.Replace('\\', '-')
        };
        const string size = "FileSizeLimitInBytes", items = "FileAttributesLimitInBytes";
        try
        {
            using (var k = hive.CreateSubKey(key + @"\Service"))
            {
                k.SetValue(size, 50000000, RegistryValueKind.DWord);
                Func<bool> original = () => (int)k.GetValue(size) == 50000000 && k.GetValue(items) == null;
                Func<bool> raised = () => (int)k.GetValue(size) == -1 && (int)k.GetValue(items) == 100000000;
                var one = make();
                var two = make();
                T("limits are raised", one.Genislet() && raised());
                T("a second copy finds them raised", !two.Genislet());
                T("they stay while another copy has a drive", !one.GeriAl("") && raised());
                T("the last copy restores them", two.GeriAl("") && original());
                T("restoring twice is harmless", two.GeriAl("") && original());

                one = make();
                one.Genislet();
                typeof(WebClientSinir).GetField("kullanim", Any).SetValue(one, null);      // the program crashed
                GC.Collect();
                GC.WaitForPendingFinalizers();
                T("the uninstaller or next start restores them after a crash", make().GeriAl("") && original());

                k.SetValue(size, -1, RegistryValueKind.DWord);
                k.SetValue(items, 100000000, RegistryValueKind.DWord);
                T("values saved by 0.6.1 are accepted", make().GeriAl("50000000,0") && original());

                one = make();
                one.Genislet();
                k.SetValue(size, 123456, RegistryValueKind.DWord);
                T("a value changed by someone else is kept", one.GeriAl("") && (int)k.GetValue(size) == 123456);
            }
        }
        finally { hive.Dispose(); }
    }

    [STAThread]
    static int Main(string[] a)
    {
        Watch();
        string work = Path.GetFullPath(a[1]);
        extras = Path.GetFullPath(a[3]);
        Directory.CreateDirectory(work);
        Ayarlar.Klasor = Path.Combine(work, "settings");
        KurtarmaKaydi.Klasor = Path.Combine(work, "records");
        KurtarmaKaydi.EskiKlasor = Path.Combine(work, "records-old");
        Dil.Ingilizce = true;
        Pencere.Katman = layer;
        Pencere.DiskKancasi = () => new List<DiskBilgisi>();
        Pencere.SoruKancasi = (b, m) => { questions.Add(b + " | " + m); return answer; };
        Pencere.GezginAc = c => { };
        Pencere.DosyaAc = p => { };
        Guncelleme.Getir = () => { throw new InvalidOperationException(); };
        try
        {
            Limits(work);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            w = new Pencere(null);
            root = (FrameworkElement)w.Content;
            var frame = new DispatcherFrame();
            var run = Everything(Path.GetFullPath(a[0]), Path.GetFullPath(a[2]), work);
            run.ContinueWith(x => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            run.GetAwaiter().GetResult();
            T("the window was never shown", new System.Windows.Interop.WindowInteropHelper(w).Handle == IntPtr.Zero);
        }
        catch (Exception e) { failed++; Console.WriteLine("FAIL  " + e); }
        foreach (string q in questions) Console.WriteLine("      question: " + q);
        Console.WriteLine(failed + " failures");
        return failed == 0 ? 0 : 1;
    }
}
