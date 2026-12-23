// Window logic of the features that only read: locked volumes, snapshots, search filter, usage map, sync,
// rescue copy, previews. Part of WindowTests.exe; the window is never shown.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MacWinDiskBridge;

static partial class WindowTests
{
    static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject
    {
        foreach (var x in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>())
        {
            if (x is T) yield return (T)x;
            foreach (var y in All<T>(x)) yield return y;
        }
    }

    static List<string> Side { get { return ((ListBox)root.FindName("Diskler")).Items.Cast<KenarOgesi>().Select(x => x.Okunus).ToList(); } }
    static List<Satir> Rows { get { return ((ListView)root.FindName("Liste")).Items.Cast<Satir>().ToList(); } }
    static string Title { get { return ((TextBlock)root.FindName("Baslik")).Text; } }
    static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

    static void Select(string name)
    {
        var l = (ListView)root.FindName("Liste");
        l.SelectedItems.Clear();
        l.SelectedItems.Add(l.Items.Cast<Satir>().First(x => x.Ad == name));
    }

    static string Hash(string file) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(file))); }

    /// <summary>Shows the real card, draws it, then answers it.</summary>
    static async Task DrawCard(Task shown, string file, bool answer, int width = 1180, int height = 740)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        for (int i = 0; i < 200 && Field("kartSonucu") == null; i++) await Task.Delay(20);
        ((UIElement)root.FindName("Perde")).BeginAnimation(UIElement.OpacityProperty, null);
        Draw(file, width, height);
        var card = (FrameworkElement)root.FindName("KartTamam");
        var at = card.TransformToAncestor(root).Transform(new Point(0, 0));
        if (at.Y < 0 || at.Y + card.ActualHeight > height || at.X + card.ActualWidth > width) T("the buttons are inside the window: " + Path.GetFileName(file), false);
        await Call("KartBitir", answer);
        await shown;
    }

    static async Task ReadOnlyFeatures(string images, string apfs, string work)
    {
        var said = new List<string>();
        var oldAsk = Pencere.SoruKancasi;
        Pencere.SoruKancasi = (b, m) => { said.Add(b + " | " + m); return true; };
        try
        {
            await Locked(apfs, work, said);
            await Snapshots(apfs, work);
            await Search(images, work);
            await Usage(images, work);
            await SyncAndRescue(images, work, said);
            await Tools(images, work, said);
            await Compressed(images, said);
            await Reported(images, work, said);
        }
        finally
        {
            Pencere.SoruKancasi = oldAsk;
            Pencere.IcerikKancasi = null;
            Pencere.KlasorKancasi = null;
            Pencere.KayitKancasi = null;
        }
        // Real cards, drawn in both languages without showing the window
        Pencere.SoruKancasi = null;
        await w.ImajAc(Path.Combine(apfs, "anlik.img"));
        foreach (bool en in new[] { true, false })
        {
            Dil.Ingilizce = en;
            await Call("MetinleriYaz");
            string l = en ? "-en.png" : "-tr.png";
            await DrawCard(Call("GoruntuSec"), Path.Combine(work, "card-snapshots" + l), false);
            await DrawCard(Call("AraclariAc"), Path.Combine(work, "card-tools" + l), false);
            await DrawCard(Call("SuzgecleAra"), Path.Combine(work, "card-filter" + l), false);
            await DrawCard(Call("KullanimGoster"), Path.Combine(work, "card-usage" + l), false);
        }
        Dil.Ingilizce = true;
        await Call("MetinleriYaz");
        // The smallest window, in the longer language
        Dil.Ingilizce = false;
        await Call("MetinleriYaz");
        foreach (int width in new[] { 940, 1000, 1059, 1060, 1180 })
            foreach (string label in new[] { "Seçilenleri kopyala", "Copy selected" })
            {
                Draw(Path.Combine(work, "small.png"), width, 560);
                ((Button)root.FindName("Indir")).Content = label;           // the longest labels of these two buttons
                ((Button)root.FindName("Surucu")).Content = "M: sürücüsünü ayır";
                Draw(Path.Combine(work, "small.png"), width, 560);
                var tools = (FrameworkElement)root.FindName("Araclar");
                var delete = (FrameworkElement)root.FindName("Sil");
                double left = tools.TransformToAncestor(root).Transform(new Point(0, 0)).X;
                double end = delete.TransformToAncestor(root).Transform(new Point(delete.ActualWidth, 0)).X;
                var clip = LayoutInformation.GetLayoutClip(tools);
                if (tools.ActualWidth < 30 || left < end - 1 || clip != null) T("toolbar fits at width " + width + ": " + label + " " + end + " " + left, false);
            }
        await Call("MetinleriYaz");
        Draw(Path.Combine(work, "small.png"), 940, 560);
        await DrawCard(Call("AraclariAc"), Path.Combine(work, "small-tools.png"), false, 940, 560);
        await DrawCard(Call("SuzgecleAra"), Path.Combine(work, "small-filter.png"), false, 940, 560);
        await DrawCard(Call("KullanimGoster"), Path.Combine(work, "small-usage.png"), false, 940, 560);
        Draw(Path.Combine(work, "normal.png"));
        Dil.Ingilizce = true;
        await Call("MetinleriYaz");
        await w.ImajAc(Path.Combine(apfs, "filevault.img"));
        var locks = ((System.Collections.IList)Field("kilitliler"));
        await DrawCard(Call("KilidiAc", locks[0]), Path.Combine(work, "card-password.png"), false);
        T("cancelling the password keeps the volume locked", locks.Count > 0);
        Pencere.SoruKancasi = oldAsk;
    }

    static async Task Locked(string apfs, string work, List<string> said)
    {
        string f = Path.Combine(apfs, "filevault.img");
        await w.ImajAc(f);
        T("locked volumes are shown with their names", Side.Any(x => x.StartsWith("Gizli, Locked")));
        var locks = (System.Collections.IList)Field("kilitliler");
        int count = locks.Count, asked = 0;
        var target = locks.Cast<KilitliBirim>().First(x => x.Ad == "Gizli");
        PasswordBox box = null;
        Pencere.IcerikKancasi = (t, c) =>
        {
            box = (PasswordBox)c;
            box.Password = ++asked == 1 ? "yanlış" : "Şifre parolası 1";
            return Task.FromResult(true);
        };
        await Call("KilidiAc", target);
        T("a wrong password asks again, the right one opens the volume", asked == 2 && locks.Count == count - 1 && Title == "Gizli" && Rows.Count > 0);
        T("an unlocked volume says that FileVault is little tested", Strip.Contains("FileVault support has been tested only with images made by this project"));
        T("the password box is emptied", box.Password == "");
        T("the password box has a name for screen readers", AutomationProperties.GetName(box) != "");
        T("the password is in no setting", !Directory.GetFiles(Ayarlar.Klasor, "*", SearchOption.AllDirectories).Any(x => File.ReadAllText(x).Contains("parolas")));
        T("an unlocked volume stays read-only", !((CheckBox)root.FindName("Yazma")).IsEnabled);
        var open = ((System.Collections.IEnumerable)Field("birimler")).Cast<Birim>().First(x => x.Ad == "Gizli");
        await w.ImajAc(Path.Combine(apfs, "duz.img"));
        bool closed = false;
        try { open.Listele(Birim.Kok); } catch (DiskHatasi) { closed = true; } catch (ObjectDisposedException) { closed = true; }
        T("opening another disk forgets the key", closed);
    }

    static async Task Snapshots(string apfs, string work)
    {
        await w.ImajAc(Path.Combine(apfs, "anlik.img"));
        int before = Side.Count;
        List<string> names = null;
        Pencere.IcerikKancasi = (t, c) =>
        {
            var l = (ListBox)c;
            names = l.Items.Cast<KartSecenegi>().Select(x => x.Okunus).ToList();
            l.SelectedIndex = l.Items.Count - 1;
            return Task.FromResult(true);
        };
        var live = Rows.Select(x => x.Okunus).ToList();
        await Call("GoruntuSec");
        T("snapshots are listed and one opens as a volume", names.Count == 2 && Side.Count == before + 1 && Side.Any(x => x.EndsWith(", Snapshot")));
        T("a snapshot says that it is little tested", Strip.Contains("Snapshot support has been tested only"));
        T("the snapshot is not the live volume", Title.StartsWith("Zaman (") && !((CheckBox)root.FindName("Yazma")).IsEnabled);
        await Call("GeriGit");
        T("going back shows the live volume again", Title == "Zaman" && Rows.Select(x => x.Okunus).SequenceEqual(live));
        await Call("GoruntuSec");
        T("the same snapshot is not opened twice", Side.Count == before + 1);
        T("the note appears once", Strip.Split(new[] { "Snapshot support" }, StringSplitOptions.None).Length == 2);
    }

    static async Task Search(string images, string work)
    {
        await w.ImajAc(Path.Combine(images, "gunluk.img"));
        string title = null;
        Pencere.IcerikKancasi = (t, c) =>
        {
            title = t;
            var r = All<RadioButton>(c).ToList();
            T("filter: one choice per row at first", r.GroupBy(x => x.GroupName).All(g => g.Count(x => x.IsChecked == true) == 1));
            T("filter: choices have names", r.All(x => AutomationProperties.GetName(x) != ""));
            foreach (var x in r.GroupBy(x => x.GroupName).First(g => g.Key == "Boyut")) x.IsChecked = (string)x.Content == "≤ 1 MB";
            foreach (var x in r.GroupBy(x => x.GroupName).First(g => g.Key == "Tür")) x.IsChecked = (string)x.Content == "Text";
            return Task.FromResult(true);
        };
        await Call("SuzgecleAra");
        T("filter: only matching files are found", title == "Search the whole disk" && Rows.Count > 100 && Rows.All(x => x.Tur == "Text" && x.O.Boyut <= 1 << 20));
        T("filter: the title says what was searched", Title.Contains("Text") && Title.Contains("1.0 MB"));
        Pencere.IcerikKancasi = (t, c) => Task.FromResult(true);
        string same = Title;
        await Call("SuzgecleAra");
        T("filter: an empty filter does nothing", Title == same);
    }

    static async Task Usage(string images, string work)
    {
        await w.ImajAc(Path.Combine(images, "gunluk.img"));
        Pencere.IcerikKancasi = (t, c) =>
        {
            var map = All<Canvas>(c).Single();
            var tiles = map.Children.Cast<Button>().ToList();
            double area = tiles.Sum(x => x.Width * x.Height);
            T("usage: tiles fill the map and have names", tiles.Count > 1 && Math.Abs(area - map.Width * map.Height) < 2 && tiles.All(x => AutomationProperties.GetName(x).Contains("%")));
            Click(tiles.First(x => AutomationProperties.GetName(x).StartsWith("Belgeler, ")));
            T("usage: a click goes into the folder", All<TextBlock>(c).Any(x => x.Text.StartsWith("/Belgeler  ·")));
            return Task.FromResult(true);
        };
        await Call("KullanimGoster");
        T("usage: the folder can be opened", Title == "Belgeler");
        Pencere.IcerikKancasi = (t, c) => { Click(All<Button>(c).First(x => (string)x.Tag == "\uE8CB")); return Task.FromResult(true); };
        await Call("KullanimGoster");
        var sizes = Rows.Select(x => x.O.Boyut).ToList();
        T("usage: largest files first", sizes.Count > 5 && sizes.SequenceEqual(sizes.OrderByDescending(x => x)) && sizes[0] >= 900001);
    }

    static async Task SyncAndRescue(string images, string work, List<string> said)
    {
        string img = Path.Combine(images, "gunluk.img"), before = Hash(img);
        await w.ImajAc(img);
        string to = Path.Combine(work, "synced"), rescue = Path.Combine(work, "rescue.img.out");
        Directory.CreateDirectory(to);
        Pencere.KlasorKancasi = b => to;
        Select("Belgeler");
        said.Clear();
        await Call("Esitle");
        T("sync: preview, then the result", said.Count == 2 && said[0].StartsWith("Sync preview") && said[1].StartsWith("Sync finished") && Directory.GetFiles(to).Length > 1);
        said.Clear();
        Select("Belgeler");
        await Call("Esitle");
        T("sync: the second time there is nothing to do", said.Count == 1 && said[0].StartsWith("Nothing new"));

        List<string> choices = null;
        Pencere.IcerikKancasi = (t, c) => { choices = ((ListBox)c).Items.Cast<KartSecenegi>().Select(x => x.Okunus).ToList(); return Task.FromResult(true); };
        string suggested = null;
        Pencere.KayitKancasi = n => { suggested = n; return rescue; };
        said.Clear();
        await Call("KurtarmaKopyasiAl");
        T("rescue: whole image first, then its partitions", choices.Count >= 2 && choices[0].Contains("Whole image") && suggested.EndsWith(".img"));
        T("rescue: the copy is identical", said.Count == 1 && said[0].Contains("SHA-256") && Hash(rescue) == before);
        said.Clear();
        await Call("KurtarmaKopyasiAl");
        T("rescue: an existing file is refused", said.Count == 1 && said[0].Contains("already exists"));
        File.Delete(rescue);
        T("the image was only read", Hash(img) == before);
    }

    static async Task Tools(string images, string work, List<string> said)
    {
        string img = Path.Combine(images, "gunluk.img"), before = Hash(img), to = Path.Combine(work, "tools");
        Directory.CreateDirectory(to);
        await w.ImajAc(img);
        List<string> list = null;
        string run = null;
        Pencere.IcerikKancasi = (t, c) =>
        {
            var l = (ListBox)c;
            list = l.Items.Cast<KartSecenegi>().Select(x => x.Okunus).ToList();
            l.SelectedIndex = list.FindIndex(x => x.StartsWith(run));
            return Task.FromResult(true);
        };
        Pencere.KlasorKancasi = b => to;
        run = "Find duplicate";
        said.Clear();
        await Call("AraclariAc");
        T("tools: listed with a description", list.Count == 8 && list.All(x => x.Contains(", ")));
        T("tools: duplicates give a result", said.Count == 1 && (said[0].StartsWith("Duplicate files") ? Title == "Duplicate files" && Rows.Count > 1 : said[0].StartsWith("No duplicate")));
        run = "Collect photos";
        said.Clear();
        await Call("AraclariAc");
        T("tools: photos give a result", said.Count == 1 && (said[0].StartsWith("Photos and videos collected") || said[0].Contains("No photos")));
        await w.ImajAc(img);
        Select("Belgeler");
        Pencere.KlasorKancasi = b => Path.Combine(work, "synced");
        run = "Verify a copy";
        said.Clear();
        await Call("AraclariAc");
        T("tools: the synced folder is verified", said.Count == 1 && said[0].StartsWith("The file contents are identical"));
        Pencere.KayitKancasi = n => Path.Combine(to, n);
        run = "Save a file list";
        said.Clear();
        await Call("AraclariAc");
        T("tools: a list of the selected folder", said.Count == 1 && said[0].StartsWith("List saved") && File.ReadAllLines(Path.Combine(to, "Belgeler.csv")).Length == 4);
        T("tools: the image was only read", Hash(img) == before);
    }

    /// <summary>What the program cannot do or could not check must be said, not left out.</summary>
    static async Task Reported(string images, string work, List<string> said)
    {
        await w.ImajAc(Path.Combine(extras, "dmg_unknown.dmg"));
        T("a DMG suggests checking it first", Strip.Contains("DMG support has been tested only") && Strip.Contains("Tools > Check disk"));
        said.Clear();
        await Call("Denetle");
        T("a DMG without a usable checksum is not called undamaged", said.Count == 1 && said[0].Contains("could not be checked") && !said[0].Contains("match"));
        await w.ImajAc(Path.Combine(extras, "dmg_badcrc.dmg"));
        said.Clear();
        await Call("Denetle");
        T("a DMG with a wrong checksum is called damaged", said.Count == 1 && said[0].Contains("does not match"));

        await w.ImajAc(Path.Combine(extras, "macdata.img"));
        string to = Path.Combine(work, "macdata");
        Directory.CreateDirectory(to);
        Pencere.KlasorKancasi = b => to;
        said.Clear();
        await Call("Esitle");
        T("sync: preview and result list the Mac-only data", said.Count == 2 && said.All(x => x.Contains("/only-resource: ") && x.Contains("/Sub/tagged.txt: ")));
        said.Clear();
        await Call("KopyayiDogrula");
        T("verify: what is missing is listed", said.Count == 1 && said[0].Contains("/only-resource: ") && said[0].Contains("/font: ") && said[0].Contains("/link.jpg: symbolic link")
            && !said[0].StartsWith("The file contents are identical"));

        // The drive letter of the mounted Mac disk as a target. The fake drive gets the letter of the work folder.
        await w.ImajAc(Path.Combine(images, "kucuk.img"));
        await Call("Bagla");
        layer.Drives.Last().Harf = Path.GetFullPath(work)[0];
        to = Path.Combine(work, "on-mac-drive");
        Directory.CreateDirectory(to);
        Pencere.KayitKancasi = n => Path.Combine(to, n);
        foreach (string action in new[] { "Indir", "Esitle", "FotolariTopla", "ListeyiKaydet" })
        {
            said.Clear();
            await Call(action);
            T("the mounted Mac drive is refused as a target: " + action, said.Count == 1 && said[0].Contains("on the drive of the Mac disk") && Directory.GetFileSystemEntries(to).Length == 0);
        }
        // Also from another disk while the first stays mounted
        await w.ImajAc(Path.Combine(extras, "macdata.img"));
        said.Clear();
        await Call("Esitle");
        T("the drive of another open disk is refused too", said.Count == 1 && said[0].Contains("on the drive of the Mac disk"));
        await w.ImajAc(Path.Combine(images, "kucuk.img"));
        await Call("Ayir", false);
        said.Clear();
        await Call("Esitle");
        T("after unmounting the folder is accepted", said.Count == 2 && Directory.GetFileSystemEntries(to).Length > 0);
    }

    static async Task Compressed(string images, List<string> said)
    {
        string f = Path.Combine(images, "dmg_zlib.dmg");
        if (!File.Exists(f)) { T("compressed image is there", false); return; }
        said.Clear();
        await w.ImajAc(f);
        T("a compressed image opens, writing is off", Rows.Count > 0 && !((CheckBox)root.FindName("Yazma")).IsEnabled);
        await Call("YazmayiDegistir");
        T("writing cannot be turned on for it", Field("yazici") == null);
        await Call("Denetle");
        T("its check includes the checksums", said.Count == 1 && said[0].StartsWith("The disk structure is") && said[0].Contains("All checksums of the DMG match"));
        await Call("Bagla");
        var d = layer.Drives.Last();
        await w.ImajAc(Path.Combine(images, "kucuk.img"));
        await w.ImajAc(f.ToUpperInvariant());
        T("a mounted compressed image is not opened twice", Field("sunucu") == d);
        await Call("Ayir", false);
    }
}
