// Windows volumes in the window. The "volume" is a temporary folder; the real disks are only listed, never changed,
// and nothing is put into the Recycle Bin of the user.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MacWinDiskBridge;

static partial class WindowTests
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr s, uint create, uint flags, IntPtr t);

    static void WriteStream(string path, string text)
    {
        using (var h = CreateFileW(path, 0x40000000, 0, IntPtr.Zero, 2, 0, IntPtr.Zero))
        using (var f = new FileStream(h, FileAccess.Write)) { var b = Encoding.ASCII.GetBytes(text); f.Write(b, 0, b.Length); }
    }

    static string ReadStream(string path)
    {
        using (var h = CreateFileW(path, 0x80000000, 1, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (h.IsInvalid) return null;
            using (var r = new StreamReader(new FileStream(h, FileAccess.Read))) return r.ReadToEnd();
        }
    }

    static bool Refused(Action a, string why)
    {
        try { a(); return false; }
        catch (DiskHatasi e) { return e.Message.Contains(why); }
    }

    static byte[] All(Birim b, Oge o, long from, long count) { return b.Icerik(o, from, count).SelectMany(x => x).ToArray(); }

    static async Task WindowsDisks(string work)
    {
        string volume = Path.Combine(work, "volume"), pc = Path.Combine(work, "pc"), deep = volume;
        foreach (string d in new[] { volume, pc, Path.Combine(volume, "Belgeler ğüş"), Path.Combine(volume, "Windows", "System32"), Path.Combine(volume, "Old"), Path.Combine(pc, "set", "inner") })
            Directory.CreateDirectory(d);
        var random = new Random(5);
        var data = new byte[(3 << 20) + 17];
        random.NextBytes(data);
        File.WriteAllBytes(Path.Combine(volume, "data.bin"), data);
        File.WriteAllText(Path.Combine(volume, "empty.txt"), "");
        File.WriteAllText(Path.Combine(volume, "Windows", "System32", "a.dll"), "x");
        for (int i = 0; i < 9; i++) deep = Path.Combine(deep, "a folder with a rather long name " + i);
        Directory.CreateDirectory(@"\\?\" + deep);
        File.WriteAllText(@"\\?\" + Path.Combine(deep, "deep.txt"), "deep");
        File.WriteAllText(Path.Combine(volume, "system.dat"), "x");
        File.SetAttributes(Path.Combine(volume, "system.dat"), FileAttributes.System | FileAttributes.Hidden);
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(volume, "junction") + "\" \"" + pc + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            p.WaitForExit();
        File.WriteAllText(Path.Combine(pc, "set", "download.exe"), "program");
        WriteStream(Path.Combine(pc, "set", "download.exe") + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        File.SetLastWriteTimeUtc(Path.Combine(pc, "set", "download.exe"), new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(pc, "set", "inner", "ü.txt"), "ü");
        Func<string, string, string[]> tree = (root0, sub) => Directory.GetFileSystemEntries(Path.Combine(root0, sub), "*", SearchOption.AllDirectories).Select(x => x.Substring(root0.Length)).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        // The real list is read before the fake one replaces it
        var real = WinDisk.Listele();
        char system = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))[0];
        var systemVolume = real.FirstOrDefault(x => x.Harf == system);
        T("Windows disks: the system volume is listed with its disk", systemVolume != null && systemVolume.Tur == "NTFS" && systemVolume.Disk >= 0 && systemVolume.Disk < WinDisk.Sanal);
        var c = new WinBirim(systemVolume);
        Func<string, string> blocked = path =>
        {
            uint at = Birim.Kok;
            Oge o = null;
            foreach (string part in path.Substring(3).Split('\\')) { o = c.Ara(at, part); if (o == null) return null; at = o.Cnid; }
            return c.Engel(o);
        };
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        T("Windows disks: system folders are protected", new[] { windows, windows + @"\System32", windows + @"\explorer.exe", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Path.GetDirectoryName(profile), profile }.All(x => blocked(x) != null));
        T("Windows disks: ordinary folders of the user are not", blocked(Path.Combine(profile, "Documents")) == null);
        T("Windows disks: volumes without a letter are read-only", real.Where(x => x.Harf == '\0').All(x => !new WinBirim(x).Yazilir));

        var info = new WinBolum { Yol = @"\\?\" + volume + "\\", Harf = 'W', Ad = "Veri", Tur = "NTFS", Disk = 5 };
        WinDisk.ListeKancasi = () => new List<WinBolum> { info, new WinBolum { Yol = @"\\?\x\", Tur = "", Kilitli = true, Disk = 6 }, new WinBolum { Yol = info.Yol, Harf = 'V', Ad = "DVD", Tur = "UDF", Disk = WinDisk.Sanal + 21, SaltOkunur = true } };
        WinBirim.KorunanKancasi = () => new[] { Path.Combine(volume, "Windows") };
        var oldDisks = Pencere.DiskKancasi;
        Pencere.DiskKancasi = () => new List<DiskBilgisi> { new DiskBilgisi { No = 5, Model = "Data disk", Boyut = 1L << 40 }, new DiskBilgisi { No = 6, Model = "Locked disk", Boyut = 1L << 40 }, new DiskBilgisi { No = 7, Model = "Linux disk", Boyut = 1L << 40 } };
        var said = new List<string>();
        var oldAsk = Pencere.SoruKancasi;
        bool agree = true;
        Pencere.SoruKancasi = (t, m) => { said.Add(t + " | " + m); return agree; };
        try
        {
            // Reading
            var b = new WinBirim(info);
            var l = b.Listele(Birim.Kok);
            T("Windows volume: everything is listed", l.Select(x => x.Ad).OrderBy(x => x).SequenceEqual(Directory.GetFileSystemEntries(volume).Select(Path.GetFileName).OrderBy(x => x)) && l.Any(x => x.Ad == "Belgeler ğüş" && x.Klasor));
            var o = l.First(x => x.Ad == "data.bin");
            T("Windows volume: contents and date are right", All(b, o, 0, o.Boyut).SequenceEqual(data) && All(b, o, 1000000, 1100000).SequenceEqual(data.Skip(1000000).Take(1100000)) && o.Degisme == File.GetLastWriteTimeUtc(Path.Combine(volume, "data.bin")));
            T("Windows volume: an empty file is empty", All(b, l.First(x => x.Ad == "empty.txt"), 0, 0).Length == 0);
            T("Windows volume: a junction is a link and is not followed", l.First(x => x.Ad == "junction").Sembolik);
            uint at = Birim.Kok;
            for (int i = 0; i < 9; i++) at = b.Ara(at, "a folder with a rather long name " + i).Cnid;
            var dt = b.Listele(at).Single();
            T("Windows volume: paths longer than 260 characters", Encoding.ASCII.GetString(All(b, dt, 0, 4)) == "deep" && deep.Length > 260);
            T("Windows volume: a wildcard is not a name", b.Ara(Birim.Kok, "*") == null && b.Ara(Birim.Kok, "..\\pc") == null);
            T("Windows volume: free space is known", b.Bos > 0 && b.Boyut > b.Bos);

            // Changing, below the window
            T("Windows volume: bad names are refused", new[] { "a:b", "CON", "x.", "x ", "..", "a\\b", "a/b", "a*", "" }.All(n => Refused(() => b.KlasorAc(Birim.Kok, n), "cannot be used")));
            T("Windows volume: an existing name is refused", Refused(() => b.KlasorAc(Birim.Kok, "Old"), "") && Refused(() => b.YenidenAdlandir(o, "empty.txt"), "") && File.ReadAllBytes(Path.Combine(volume, "data.bin")).Length == data.Length);
            var win = b.Ara(Birim.Kok, "Windows");
            T("Windows volume: protected folders do not change", Refused(() => b.YenidenAdlandir(win, "W2"), "cannot be changed") && Refused(() => b.KlasorAc(win.Cnid, "x"), "cannot be changed")
                && Refused(() => b.KlasorAc(b.Ara(win.Cnid, "System32").Cnid, "x"), "cannot be changed") && Refused(() => b.EklemeYeri(win.Cnid), "cannot be changed")
                && Refused(() => b.Sil(new List<Oge> { o, win }), "cannot be changed") && Refused(() => b.Sil(new List<Oge> { b.Ara(Birim.Kok, "system.dat") }), "cannot be changed"));
            T("Windows volume: a similar name is not protected", b.Engel(new WinOge { Ad = "Windows2", Yol = @"\\?\" + volume + @"\Windows2" }) == null);

            // The copier
            var k = new WinKopyalayici(CancellationToken.None, null) { Dogrula = true };
            string old = Path.Combine(volume, "Old");
            k.Kopyala(new[] { Path.Combine(pc, "set") }, old);
            T("copying: a folder arrives complete", k.Sonuc.Hatalar.Count == 0 && k.Sonuc.Dosya == 2 && k.Sonuc.Klasor == 2 && k.Sonuc.Dogrulanan == 2 && tree(old, "set").SequenceEqual(tree(pc, "set")));
            string exe = Path.Combine(old, "set", "download.exe");
            T("copying: date and the \"from the internet\" mark stay", File.GetLastWriteTimeUtc(exe).Year == 2020 && (ReadStream(exe + ":Zone.Identifier") ?? "").Contains("ZoneId=3"));
            File.WriteAllText(exe, "changed here");
            k = new WinKopyalayici(CancellationToken.None, null);
            k.Kopyala(new[] { Path.Combine(pc, "set", "download.exe") }, Path.Combine(old, "set"));
            T("copying: an existing file is kept, the new one is numbered", File.ReadAllText(exe) == "changed here" && File.ReadAllText(Path.Combine(old, "set", "download (2).exe")) == "program");
            k = new WinKopyalayici(CancellationToken.None, null);
            k.Kopyala(new[] { old }, Path.Combine(old, "set"));
            T("copying: a folder is not copied into itself", k.Sonuc.Hatalar.Count == 1 && k.Sonuc.Hatalar[0].Value.Contains("into itself") && !Directory.Exists(Path.Combine(old, "set", "Old")));
            k = new WinKopyalayici(CancellationToken.None, null);
            k.Kopyala(new[] { Path.Combine(volume, "junction") }, old);
            T("copying: links are not followed", k.Sonuc.Atlanan.Count == 1 && !Directory.Exists(Path.Combine(old, "junction")));
            string large = Path.Combine(pc, "large.bin");
            using (var f = File.Create(large)) f.SetLength(300 << 20);
            var stop = new CancellationTokenSource();
            k = new WinKopyalayici(stop.Token, null);
            bool stopped = false;
            var watch = new Timer(z => { if (k.Sonuc.Bayt > 0) stop.Cancel(); }, null, 0, 1);
            stop.CancelAfter(3000);
            try { k.Kopyala(new[] { large }, old); } catch (OperationCanceledException) { stopped = true; }
            watch.Dispose();
            T("copying: canceling leaves no partial file", stopped && !Directory.GetFiles(old).Any() && k.Sonuc.Bayt == 0);
            File.Delete(large);

            // The window
            await Call("DiskleriYenile");
            var side = Side;
            T("window: all disks are in the sidebar", side.Any(x => x.StartsWith("WINDOWS DISKS")) && side.Any(x => x.StartsWith("Data disk") && x.Contains("W:")) && side.Any(x => x.StartsWith("DVD") && x.Contains("V:")) && side.Any(x => x.StartsWith("OTHER DISKS")) && side.Any(x => x.StartsWith("Linux disk")) && side.Any(x => x.StartsWith("Locked disk") && x.Contains("BitLocker")));
            await Call("DiskAc", 5);
            var write = (ToggleButton)root.FindName("Yazma");
            T("window: one click opens a Windows disk, read-only", Title == "Veri (W:)" && Rows.Count == l.Count && write.IsEnabled && write.IsChecked == false && !((Button)root.FindName("Sil")).IsEnabled);
            Draw(Path.Combine(work, "windows-disk.png"));
            T("window: it opens in File Explorer instead of being mounted", (string)((Button)root.FindName("Surucu")).Content == "Open in File Explorer");
            string[] before = tree(volume, "");
            Pencere.AdKancasi = (t, n) => "Yeni";
            await Call("YeniKlasor");
            T("window: nothing changes while writing is off", tree(volume, "").SequenceEqual(before));
            said.Clear();
            await Call("YazmayiDegistir");
            T("window: writing is on without a question", said.Count == 0 && write.IsChecked == true && ((Button)root.FindName("Ekle")).IsEnabled);
            await Call("YeniKlasor");
            T("window: new folder", Directory.Exists(Path.Combine(volume, "Yeni")) && Rows.Any(x => x.Ad == "Yeni"));
            said.Clear();
            await Call("MacaEkle", (object)new[] { Path.Combine(pc, "set") });
            T("window: adding files", tree(volume, "set").SequenceEqual(tree(pc, "set")) && said.Count == 1 && said[0].Contains("2 files"));
            var list = (ListBox)root.FindName("Liste");
            Action<string> select = n => { list.SelectedItems.Clear(); list.SelectedItems.Add(Rows.First(x => x.O.Ad == n)); };
            select("Yeni");
            Pencere.AdKancasi = (t, n) => "yeni ad";
            await Call("Adlandir");
            T("window: renaming", Directory.Exists(Path.Combine(volume, "yeni ad")) && !Directory.Exists(Path.Combine(volume, "Yeni")));

            List<string> deleted = null;
            bool bin = false;
            GeriDonusum.Kanca = (x, y) => { deleted = x; bin = y; };
            select("yeni ad");
            said.Clear();
            agree = false;
            await Call("Sil");
            T("window: deleting asks first", deleted == null && said.Count == 1 && said[0].Contains("Recycle Bin"));
            agree = true;
            await Call("Sil");
            T("window: deleting goes to the Recycle Bin", bin && deleted.Single() == Path.Combine(volume, "yeni ad"));
            deleted = null;
            said.Clear();
            select("Windows");
            await Call("Sil");
            T("window: protected folders are refused with a reason", deleted == null && said.Count == 1 && said[0].Contains("cannot be changed"));
            GeriDonusum.Kanca = null;
            info.Cikarilabilir = true;
            await Call("DiskAc", 1021);
            T("window: a read-only volume cannot be written", Title == "DVD (V:)" && !write.IsEnabled && write.IsChecked == false);
            await Call("DiskAc", 5);
            T("window: opening a disk again starts read-only", write.IsChecked == false);
            await Call("YazmayiDegistir");
            select("yeni ad");
            said.Clear();
            await Call("Sil");
            T("window: a drive without a Recycle Bin says so and deletes", said.Count == 1 && said[0].Contains("cannot be restored") && !Directory.Exists(Path.Combine(volume, "yeni ad")));

            string to = Path.Combine(work, "from-windows");
            Directory.CreateDirectory(to);
            Pencere.KlasorKancasi = t => to;
            select("set");
            await Call("Indir");
            T("window: copying to another folder", tree(to, "set").SequenceEqual(tree(pc, "set")) && ReadStream(Path.Combine(to, "set", "download.exe") + ":Zone.Identifier") != null);
            await Call("DiskAc", 6);
            T("window: a BitLocker disk is explained", ((TextBlock)root.FindName("BosMetin")).Text.Contains("BitLocker"));
            await Call("DiskAc", 5);
            Directory.Move(volume, volume + "-gone");
            await Call("AygitDenetle");
            T("window: a pulled-out Windows disk is closed", Field("kaynak") == null);
            Directory.Move(volume + "-gone", volume);
        }
        finally
        {
            WinDisk.ListeKancasi = null;
            WinBirim.KorunanKancasi = null;
            GeriDonusum.Kanca = null;
            Pencere.DiskKancasi = oldDisks;
            Pencere.SoruKancasi = oldAsk;
            Pencere.AdKancasi = null;
            Pencere.KlasorKancasi = null;
            Directory.Delete(Path.Combine(volume, "junction"));
        }
    }
}
