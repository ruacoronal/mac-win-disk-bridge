// Copying from the Mac disk to the computer: sync, rescue copy, usage map, search filter, previews.
//   CopyTests.exe <hfs image folder> <work folder> <folder from extras_make.py> <apfs image folder>
// Works on images and on disks in memory; no real disk, drive letter or window is used.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using MacWinDiskBridge;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

/// <summary>A failing disk: some sectors never read, some only after a few tries, and the cable can be pulled.</summary>
class BadDisk : Kaynak
{
    public readonly byte[] Data;
    public readonly HashSet<long> Dead = new HashSet<long>();
    public readonly Dictionary<long, int> Weak = new Dictionary<long, int>();
    public int Reads, UnplugAt = int.MaxValue;
    public Action OnRead = () => { };
    /// <summary>Sectors at which the disk always drops off the bus.</summary>
    public readonly HashSet<long> Cut = new HashSet<long>();

    public BadDisk(byte[] d, string name = "bad disk") { Data = d; Boyut = d.Length; Ad = name; }

    protected override int HamOku(long konum, byte[] t, int n)
    {
        if (++Reads >= UnplugAt) throw new DiskAyrildiHatasi();
        OnRead();
        for (long s = konum / 512; s * 512 < konum + n; s++)
        {
            int left;
            if (Cut.Contains(s)) throw new DiskAyrildiHatasi();
            if (Dead.Contains(s)) throw new DiskHatasi("bad sector");
            if (Weak.TryGetValue(s, out left) && left > 0) { Weak[s] = left - 1; throw new DiskHatasi("weak sector"); }
        }
        Buffer.BlockCopy(Data, (int)konum, t, 0, n);
        return n;
    }

    protected override void HamYazmayaAc(long bas, long boyut) { throw new InvalidOperationException("opened for writing"); }
    protected override void HamYazmayiKapat() { }
    protected override void HamYaz(long konum, byte[] b, int uzunluk) { throw new InvalidOperationException("written"); }
    protected override void HamBosalt() { }
    public override void Dispose() { }
}

static partial class CopyTests
{
    static int failed;
    static string images, work, extras, apfs;
    static readonly CancellationToken No = CancellationToken.None;

    static void T(string name, bool ok) { if (!ok) failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); }
    static string Error(Action a) { try { a(); return null; } catch (DiskHatasi e) { return e.Message; } }
    static string Hash(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

    static HfsPlus Volume(Kaynak k)
    {
        var b = Bolum.Bul(k).First(x => x.Okunabilir);
        return new HfsPlus(k, b.Bas, b.Boyut);
    }

    static string NewFolder(string name)
    {
        string s = Path.Combine(work, name);
        Directory.CreateDirectory(s);
        return s;
    }

    /// <summary>Every file under a folder with its content and date.</summary>
    static SortedDictionary<string, string> Files(string root)
    {
        var s = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            s[f.Substring(root.Length + 1)] = Hash(File.ReadAllBytes(f)) + " " + File.GetLastWriteTimeUtc(f).Ticks;
        return s;
    }

    static void Add(HfsYazici y, uint c, string ad, string text, DateTime when, bool replace = false)
    {
        var d = Encoding.UTF8.GetBytes(text);
        y.DosyaYaz(c, ad, new MemoryStream(d), d.Length, when, when, replace, No, n => { });
    }

    static void Change(Kaynak k, Action<HfsYazici> a)
    {
        var y = HfsYazici.Ac(Volume(k), No, x => { });
        a(y);
        y.Bitir();
        y.Kapat();
    }

    static Esitleyici Sync(Birim v, string to, CancellationToken? c = null, Action<string> progress = null)
    {
        return new Esitleyici(v, to, true, c ?? No, progress);
    }

    static void SyncTests()
    {
        var disk = new FakeDisk(Pages.Load(Path.Combine(images, "gunluk.img")));
        string to = NewFolder("sync");
        File.WriteAllText(Path.Combine(to, "mine.txt"), "only on the computer");
        var day = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        Change(disk, y =>
        {
            Add(y, 2, "a.txt", "first", day);
            Add(y, 2, "b?c*.txt", "odd name", day);
            Add(y, 2, "CON", "device name", day);
            Add(y, 2, Esitleyici.EskiKlasoru, "same name as the folder for old versions", day);
            y.KlasorAc(2, "Sub");
            Add(y, y.Ara(2, "Sub").Cnid, "deep.txt", "deep", day);
        });
        var v = Volume(new FakeDisk(disk.Media));
        var s = Sync(v, to);
        var p = s.Planla(Birim.Kok);
        T("sync: the preview changes nothing", Files(to).Count == 1 && Directory.GetDirectories(to).Length == 0);
        T("sync: everything is new at first", p.Yeni.Count > 5 && p.Degisen.Count == 0 && p.Ayni == 0 && p.Sorunlar.Count == 0);
        s.Uygula(p);
        var one = Files(to);
        T("sync: all planned files arrived", s.Sonuc.Hatalar.Count == 0 && s.Sonuc.Dosya == p.Yeni.Count && one.Count == p.Yeni.Count + 1
            && s.Sonuc.Dogrulanan == p.Yeni.Count);
        T("sync: names are safe", File.ReadAllText(Path.Combine(to, "b_c_.txt")) == "odd name" && File.Exists(Path.Combine(to, "_CON"))
            && File.Exists(Path.Combine(to, Esitleyici.EskiKlasoru + " (2)")));
        T("sync: file dates are kept", File.GetLastWriteTimeUtc(Path.Combine(to, "a.txt")) == day);
        s = Sync(v, to);
        p = s.Planla(Birim.Kok);
        T("sync: a second run has nothing to do", p.Yeni.Count == 0 && p.Degisen.Count == 0 && p.Klasorler.Count == 0 && p.Ayni == one.Count - 1);

        Change(disk, y =>
        {
            Add(y, 2, "a.txt", "second, longer", day.AddDays(1), true);
            Add(y, y.Ara(2, "Sub").Cnid, "deep.txt", "DEEP", day.AddDays(1), true);
            Add(y, 2, "new.txt", "new", day);
            y.Sil(y.Ara(2, "CON"), No, () => { });
        });
        v = Volume(new FakeDisk(disk.Media));
        File.WriteAllText(Path.Combine(to, "b_c_.txt"), "edited on the computer");
        s = Sync(v, to);
        p = s.Planla(Birim.Kok);
        T("sync: finds new and changed files", p.Yeni.Count == 1 && p.Degisen.Count == 3 && p.Degisen.Count(x => x.HedefYeni) == 1);
        s.Uygula(p);
        var two = Files(to);
        string old = s.Eskiler;
        T("sync: changed files are replaced", File.ReadAllText(Path.Combine(to, "a.txt")) == "second, longer"
            && File.ReadAllText(Path.Combine(to, "Sub", "deep.txt")) == "DEEP" && File.ReadAllText(Path.Combine(to, "b_c_.txt")) == "odd name");
        T("sync: old versions are kept", File.ReadAllText(Path.Combine(to, old, "a.txt")) == "first"
            && File.ReadAllText(Path.Combine(to, old, "Sub", "deep.txt")) == "deep"
            && File.ReadAllText(Path.Combine(to, old, "b_c_.txt")) == "edited on the computer");
        T("sync: nothing is deleted on the computer", File.Exists(Path.Combine(to, "_CON")) && File.Exists(Path.Combine(to, "mine.txt"))
            && one.All(x => two.ContainsKey(x.Key) || two.ContainsKey(Path.Combine(old, x.Key))));

        // Interrupted runs: cancelled after every few progress calls until one finishes.
        string cut = NewFolder("sync-cut");
        int runs = 0;
        for (int limit = 3; ; limit += 9, runs++)
        {
            var c = new CancellationTokenSource();
            int n = 0;
            s = Sync(v, cut, c.Token, x => { if (++n > limit) c.Cancel(); });
            try { s.Uygula(s.Planla(Birim.Kok)); break; }
            catch (OperationCanceledException) { }
            if (Directory.GetFiles(cut, "~dk-*", SearchOption.AllDirectories).Length > 0) { T("sync: no temporary files after cancelling", false); break; }
        }
        var whole = NewFolder("sync-whole");
        s = Sync(v, whole);
        s.Uygula(s.Planla(Birim.Kok));
        T("sync: continues after " + runs + " interruptions", runs > 3 && Files(cut).SequenceEqual(Files(whole)));

        // A link in the target must not lead the copy out of the chosen folder.
        string link = NewFolder("sync-link"), outside = NewFolder("outside");
        var j = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(link, "Sub") + "\" \"" + outside + "\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
        j.WaitForExit();
        s = Sync(v, link);
        p = s.Planla(Birim.Kok);
        s.Uygula(p);
        T("sync: a link in the target is not followed", p.Sorunlar.Count(x => x.Key == "/Sub") == 1 && Directory.GetFileSystemEntries(outside).Length == 0);
        Directory.Delete(Path.Combine(link, "Sub"));
        string odd = NewFolder("sync-kinds");
        File.WriteAllText(Path.Combine(odd, "Sub"), "file");
        Directory.CreateDirectory(Path.Combine(odd, "a.txt"));
        s = Sync(v, odd);
        p = s.Planla(Birim.Kok);
        s.Uygula(p);
        T("sync: a file never replaces a folder or the other way round", p.Sorunlar.Count == 2 && File.ReadAllText(Path.Combine(odd, "Sub")) == "file"
            && Directory.Exists(Path.Combine(odd, "a.txt")));
        T("sync: a missing target is refused", Error(() => Sync(v, Path.Combine(work, "nowhere"))) != null);
    }

    static byte[] Noise(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    static void RescueTests()
    {
        string dir = NewFolder("rescue");
        var d = Noise(40 << 20, 5);
        string f = Path.Combine(dir, "good.img");
        var disk = new BadDisk(d);
        using (var c = new KurtarmaKopyasi(disk, -1, 0, d.Length, f, No))
        {
            c.Calistir();
            T("rescue: a good disk is copied exactly", c.Kalan == 0 && c.Sha256 == Hash(d) && !File.Exists(c.Harita));
        }
        T("rescue: image and checksum file", Hash(File.ReadAllBytes(f)) == Hash(d) && File.ReadAllText(f + ".sha256") == Hash(d) + "  good.img\n");
        T("rescue: an existing file is not overwritten", Error(() => new KurtarmaKopyasi(disk, -1, 0, d.Length, f, No)) != null);
        using (var c = new KurtarmaKopyasi(disk, -1, 1 << 20, 3 << 20, Path.Combine(dir, "part.img"), No)) c.Calistir();
        T("rescue: one partition", File.ReadAllBytes(Path.Combine(dir, "part.img")).SequenceEqual(d.Skip(1 << 20).Take(3 << 20)));

        // Bad sectors at difficult places: alone, side by side, at both ends, across block borders.
        var bad = new BadDisk(d);
        long last = d.Length / 512 - 1;
        foreach (long s in new long[] { 0, 1, 2047, 2048, 5000, 5002, 9000, 9001, 9002, 30000, 40959, 40960, last }) bad.Dead.Add(s);
        for (long s = 50000; s < 58000; s++) bad.Dead.Add(s);
        foreach (long s in new long[] { 12000, 14000, 70000 }) bad.Weak[s] = 2;
        var expected = (byte[])d.Clone();
        foreach (long s in bad.Dead) Array.Clear(expected, (int)s * 512, 512);
        f = Path.Combine(dir, "bad.img");
        using (var c = new KurtarmaKopyasi(bad, -1, 0, d.Length, f, No))
        {
            c.Calistir();
            T("rescue: only the bad sectors are missing", c.Okunamayan == bad.Dead.Count * 512L && c.Kalan == c.Okunamayan && File.Exists(c.Harita));
        }
        T("rescue: everything else is right", File.ReadAllBytes(f).SequenceEqual(expected));
        bad.Dead.Remove(5000);
        for (long s = 50000; s < 54000; s++) bad.Dead.Remove(s);
        using (var c = new KurtarmaKopyasi(bad, -1, 0, d.Length, f, No))
        {
            c.Calistir();
            T("rescue: bad sectors can be tried again", c.Surdurulen && c.Okunamayan == bad.Dead.Count * 512L);
        }
        foreach (long s in bad.Dead) Array.Clear(expected, (int)s * 512, 512);
        for (long s = 0; s <= last; s++) if (!bad.Dead.Contains(s)) Buffer.BlockCopy(d, (int)s * 512, expected, (int)s * 512, 512);
        T("rescue: second try fills the image", File.ReadAllBytes(f).SequenceEqual(expected));

        // The cable is pulled again and again; what the map calls done must be in the image.
        var pulled = new BadDisk(d);
        foreach (long s in bad.Dead) pulled.Dead.Add(s);
        f = Path.Combine(dir, "pulled.img");
        int runs = 0;
        bool honest = true;
        for (int step = 2; ; step += 3, runs++)
        {
            pulled.UnplugAt = int.MaxValue;
            using (var c = new KurtarmaKopyasi(pulled, -1, 0, d.Length, f, No))
                try { pulled.Reads = 0; pulled.UnplugAt = step; c.Calistir(); break; }
                catch (DiskAyrildiHatasi) { }
            var got = File.ReadAllBytes(f);
            var open = File.ReadAllLines(f + ".map").Skip(2).Select(x => x.Split(' ').Select(long.Parse).ToArray()).ToList();
            var check = (byte[])d.Clone();
            foreach (var x in open) { Array.Clear(check, (int)x[0], (int)x[1]); Array.Clear(got, (int)x[0], (int)x[1]); }
            honest &= check.SequenceEqual(got);
        }
        T("rescue: continues after " + runs + " disconnections", runs > 10 && File.ReadAllBytes(f).SequenceEqual(expected));
        T("rescue: the map never claims data that is not in the image", honest);
        T("rescue: a copy of another disk is not continued",
            Error(() => new KurtarmaKopyasi(new BadDisk(d, "other"), -1, 0, d.Length, f, No)) != null);
        T("rescue: a copy of another partition is not continued", Error(() => new KurtarmaKopyasi(pulled, -1, 512, d.Length - 512, f, No)) != null);
        File.WriteAllText(f + ".map", File.ReadAllText(f + ".map") + "5 -7 9\n");
        T("rescue: a damaged map is refused", Error(() => new KurtarmaKopyasi(pulled, -1, 0, d.Length, f, No)) != null);

        HedefYeri.AygitNoKancasi = x => 4;
        T("rescue: the target must not be on the same disk", Error(() => new KurtarmaKopyasi(disk, 4, 0, d.Length, Path.Combine(dir, "x.img"), No)) != null);
        HedefYeri.AygitNoKancasi = x => -1;
        T("rescue: an unknown target disk is refused", Error(() => new KurtarmaKopyasi(disk, 4, 0, d.Length, Path.Combine(dir, "x.img"), No)) != null);
        HedefYeri.AygitNoKancasi = null;
        // The number of the disk that holds the work folder, found the same way as in the program (only a query).
        int real = Enumerable.Range(0, 64).FirstOrDefault(n => Error(() => HedefYeri.Denetle(dir, n)) != null);
        T("rescue: the disk of a folder is recognised", real < 64 && Error(() => HedefYeri.Denetle(dir, 1000)) == null);
        T("rescue: nothing is left behind after a refusal", !File.Exists(Path.Combine(dir, "x.img")) && !File.Exists(Path.Combine(dir, "x.img.map")));
    }

    /// <summary>A volume that a damaged or hostile disk could show.</summary>
    static void HostileTests()
    {
        foreach (var n in new[] { "..", ".", "...", "", " ", "a/b", "a\\b", "..\\..\\x", "C:", "C:\\x", "CON", "con.txt", "NUL", "COM1", "a:stream", "a\0b", "x. ", "\u202Etxt.exe" })
        {
            string g = Kopyalayici.GuvenliAd(n), root = Path.GetFullPath(work) + "\\";
            string full = Path.GetFullPath(Path.Combine(root, g));
            if (g == "" || Path.GetDirectoryName(full) + "\\" != root || full.StartsWith("\\\\.\\") || g.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                T("a name from the disk stays in the target folder: " + n.Replace("\0", "\\0") + " -> " + g, false);
        }
        T("names from the disk stay in the target folder", true);
        var plan = new EsitlemePlani();
        for (int i = 0; i < 3; i++) plan.Yeni.Add(new EsitlemePlani.Dosya { O = new Oge { Ad = "x", Boyut = long.MaxValue / 2 } });
        T("sync: absurd sizes do not overflow", plan.Bayt == long.MaxValue);
        T("usage: absurd sizes do not overflow", Kullanim.Topla(long.MaxValue - 1, 5) == long.MaxValue && Kullanim.Topla(7, -3) == 7);
    }

    static void Walk(Birim b, uint c, List<Oge> l)
    {
        foreach (var o in b.Listele(c)) { l.Add(o); if (o.Klasor) Walk(b, o.Cnid, l); }
    }

    static void UsageTests()
    {
        using (var k = Imaj.Ac(Path.Combine(images, "gunluk.img")))
        {
            var b = Volume(k);
            var root = new Konum { B = b, Cnid = Birim.Kok, Ad = b.Ad };
            var all = new List<Oge>();
            Walk(b, Birim.Kok, all);
            var files = all.Where(x => !x.Klasor && !x.Sembolik).GroupBy(x => x.Bag ? "l" + x.Cnid : "f" + all.IndexOf(x)).Select(g => g.First()).ToList();
            var u = Kullanim.Topla(root, No, (n, y) => { });
            T("usage: the sum is the size of all files", u.Kok.Boyut == files.Sum(x => x.Boyut) && u.Kok.Dosya == files.Count && u.Okunamayan == 0 && files.Count > 100);
            T("usage: the largest files are found", u.Buyukler.Select(x => x.O.Boyut).Take(20).SequenceEqual(files.Select(x => x.Boyut).OrderByDescending(x => x).Take(20)));
            var stop = new CancellationTokenSource();
            stop.Cancel();
            bool stopped = false;
            try { Kullanim.Topla(root, stop.Token, (n, y) => { }); } catch (OperationCanceledException) { stopped = true; }
            T("usage: can be cancelled", stopped);
            int bad;
            Func<AramaSuzgeci, List<Oge>> find = f => DiskArama.Ara(root, f, No, (n, y) => { }, out bad).Select(x => x.O).ToList();
            long limit = 1000;
            T("filter: size", find(new AramaSuzgeci { EnAz = limit }).Count == all.Count(x => !x.Klasor && !x.Sembolik && x.Boyut >= limit));
            T("filter: folders", find(new AramaSuzgeci { Tur = "Klasör" }).Count == all.Count(x => x.Klasor));
            var day = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            T("filter: dates split the disk in two", find(new AramaSuzgeci { Sonra = day }).Count + find(new AramaSuzgeci { Once = day }).Count == all.Count(x => x.Degisme != null)
                && find(new AramaSuzgeci { Sonra = day }).Count > 0);
        }
        var r = new Random(1);
        bool fits = true;
        for (int t = 0; t < 2000; t++)
        {
            var l = Enumerable.Range(0, r.Next(1, 41)).Select(x => (long)Math.Pow(10, r.NextDouble() * 18) + 1).OrderByDescending(x => x).ToList();
            var p = Kullanim.Yerlestir(l, 796, 330);
            fits &= p.Count == l.Count && Math.Abs(p.Sum(x => x.Width * x.Height) - 796 * 330) < 1 && p.All(x => x.Right < 796.01 && x.Bottom < 330.01);
        }
        T("usage: 2000 random maps fill the area exactly", fits);
    }

    static void AddBytes(HfsYazici y, uint c, string ad, byte[] d, DateTime when)
    {
        y.DosyaYaz(c, ad, new MemoryStream(d), d.Length, when, when, false, No, n => { });
    }

    static byte[] Num(int v, int size, bool big)
    {
        var b = BitConverter.GetBytes(v).Take(size).ToArray();
        return big ? b.Reverse().ToArray() : b;
    }

    /// <summary>A TIFF header with the capture date in the EXIF directory, or only in the main one.</summary>
    static byte[] Exif(string date, bool big, bool main)
    {
        var s = new List<byte>(Encoding.ASCII.GetBytes(big ? "MM" : "II"));
        Action<int, int> n = (v, size) => s.AddRange(Num(v, size, big));
        n(42, 2); n(8, 4);
        n(1, 2); n(main ? 0x0132 : 0x8769, 2); n(main ? 2 : 4, 2); n(main ? 20 : 1, 4); n(26, 4); n(0, 4);
        if (!main) { n(1, 2); n(0x9003, 2); n(2, 2); n(20, 4); n(44, 4); n(0, 4); }
        s.AddRange(Encoding.ASCII.GetBytes(date + "\0"));
        return s.ToArray();
    }

    static byte[] Photo(byte[] exif, int seed)
    {
        return new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 1, 0 }.Concat(Encoding.ASCII.GetBytes("Exif\0\0")).Concat(exif).Concat(Noise(3000, seed)).ToArray();
    }

    static void ToolTests()
    {
        var day = new DateTime(2021, 7, 15, 12, 0, 0, DateTimeKind.Utc);
        var taken = Exif("2019:03:04 05:06:07", true, false);
        var want = new DateTime(2019, 3, 4, 5, 6, 7);
        T("photos: capture date, both byte orders", FotoToplama.CekimTarihi(Photo(taken, 1)) == want
            && FotoToplama.CekimTarihi(Photo(Exif("2019:03:04 05:06:07", false, false), 1)) == want);
        T("photos: date of a raw photo and of the main directory", FotoToplama.CekimTarihi(Exif("2019:03:04 05:06:07", false, true)) == want);
        T("photos: no or impossible date", FotoToplama.CekimTarihi(Noise(5000, 3)) == null && FotoToplama.CekimTarihi(new byte[0]) == null
            && FotoToplama.CekimTarihi(Photo(Exif("0000:00:00 00:00:00", true, false), 1)) == null);
        int crashes = 0;
        var watch = Stopwatch.StartNew();
        for (int t = 0; t < 20000; t++)
        {
            var r = new Random(t);
            var b = t % 2 == 0 ? Photo(taken, 1).Take(200).ToArray() : Exif("2019:03:04 05:06:07", t % 4 == 1, t % 8 == 1);
            for (int i = r.Next(1, 6); i > 0; i--) b[r.Next(Math.Min(90, b.Length))] = (byte)(r.Next(3) == 0 ? 255 : r.Next(256));
            if (r.Next(4) == 0) Array.Resize(ref b, r.Next(b.Length));
            try { FotoToplama.CekimTarihi(b); } catch (Exception e) { if (crashes++ < 3) Console.WriteLine("      " + e); }
        }
        T("photos: 20000 damaged headers, " + crashes + " crashes", crashes == 0 && watch.Elapsed.TotalSeconds < 20);

        byte[] big = Noise(200000, 7), almost = (byte[])big.Clone(), small = Photo(taken, 1), other = Photo(taken, 2);
        almost[150000] ^= 1;                                            // same size and same beginning
        var disk = new FakeDisk(Pages.Load(Path.Combine(images, "kucuk.img")));
        Change(disk, y =>
        {
            y.KlasorAc(2, "T");
            uint c = y.Ara(2, "T").Cnid;
            AddBytes(y, c, "one.bin", big, day);
            AddBytes(y, c, "almost.bin", almost, day);
            AddBytes(y, c, "IMG_1.JPG", small, day);
            AddBytes(y, c, "empty 1", new byte[0], day);
            AddBytes(y, c, "empty 2", new byte[0], day);
            AddBytes(y, c, "=cmd,\"x\".txt", new byte[] { 1 }, day);
            y.KlasorAc(c, "Sub");
            uint d = y.Ara(c, "Sub").Cnid;
            AddBytes(y, d, "two.bin", big, day);
            AddBytes(y, d, "IMG_1.JPG", other, day);                    // same name, another photo
            AddBytes(y, d, "copy.jpg", small, day);
            AddBytes(y, d, "clip.mov", Noise(5000, 9), day);
            y.KlasorAc(c, "Photos Library.photoslibrary");
            uint p = y.Ara(c, "Photos Library.photoslibrary").Cnid;
            y.KlasorAc(p, "originals");
            y.KlasorAc(p, "resources");
            AddBytes(y, y.Ara(p, "originals").Cnid, "A.heic", Photo(taken, 4), day);
            AddBytes(y, y.Ara(p, "resources").Cnid, "thumb.jpg", Photo(taken, 5), day);
        });
        var v = Volume(new FakeDisk(disk.Media));
        var root = new Konum { B = v, Cnid = Birim.Kok, Ad = v.Ad };
        var at = root.Alt(v.Ara(Birim.Kok, "T"));

        var dup = new Yinelenen();
        dup.Bul(at, No);
        Func<List<Bulunan>, string> names = g => string.Join(",", g.Select(x => x.O.Ad).OrderBy(x => x, StringComparer.Ordinal));
        T("duplicates: only identical contents, largest first", dup.Gruplar.Count == 2 && names(dup.Gruplar[0]) == "one.bin,two.bin"
            && names(dup.Gruplar[1]) == "IMG_1.JPG,copy.jpg" && dup.Okunamayan == 0);
        T("duplicates: space that could be freed", dup.Fazla == big.Length + small.Length);
        T("duplicates: progress ends at the total", dup.Okunan >= dup.Okunacak && dup.Okunan <= dup.Okunacak + 5 * 65536 * 2);

        string to = NewFolder("photos");
        Func<FotoToplama> collect = () => { var f = new FotoToplama(v, to, true, No, null); f.Tara(at); f.Kopyala(); return f; };
        var one = collect();
        string m = Path.Combine(to, "2019", "2019-03") + "\\";
        T("photos: counted, without the thumbnails of a photo library", one.Fotograf == 4 && one.VideoSayisi == 1);
        T("photos: sorted by capture date, another photo with the same name is kept", File.Exists(m + "A.heic")
            && new[] { m + "IMG_1.JPG", m + "IMG_1 (2).JPG" }.Select(x => Hash(File.ReadAllBytes(x))).OrderBy(x => x)
                .SequenceEqual(new[] { Hash(small), Hash(other) }.OrderBy(x => x)));
        T("photos: a video goes by its file date", File.Exists(Path.Combine(to, "2021", "2021-07", "clip.mov")) && one.TarihiDosyadan == 1);
        var before = Files(to);
        var two = collect();
        T("photos: a second run copies nothing", before.Count == 5 && two.Sonuc.Dosya == 0 && two.Sonuc.Ayni == 5 && Files(to).SequenceEqual(before));

        string copy = NewFolder("verified");
        new Kopyalayici(v, No, null).Kopyala(new[] { at.B.Ara(Birim.Kok, "T") }, copy);
        Func<KopyaDenetimi> verify = () => { var d = new KopyaDenetimi(No, null); d.Denetle(at, KopyaDenetimi.KopyaYeri(at, copy)); return d; };
        var good = verify();
        T("verify: a good copy is complete", good.Tam && good.Ayni == 12);
        T("verify: the copy itself can be chosen too", KopyaDenetimi.KopyaYeri(at, Path.Combine(copy, "T")) == Path.Combine(copy, "T"));
        var when = File.GetLastWriteTimeUtc(Path.Combine(copy, "T", "one.bin"));
        File.WriteAllBytes(Path.Combine(copy, "T", "one.bin"), almost);
        File.SetLastWriteTimeUtc(Path.Combine(copy, "T", "one.bin"), when);     // neither size nor date gives it away
        File.Delete(Path.Combine(copy, "T", "Sub", "clip.mov"));
        File.AppendAllText(Path.Combine(copy, "T", "almost.bin"), "x");
        var bad = verify();
        T("verify: changed, longer and missing files are found", !bad.Tam && bad.Ayni == 9 && bad.Eksik.Single().Key == "/Sub/clip.mov"
            && bad.Farkli.Select(x => x.Key).OrderBy(x => x).SequenceEqual(new[] { "/almost.bin", "/one.bin" }));

        string csv = Path.Combine(work, "list.csv");
        int unread;
        File.WriteAllText(csv + ".part", "mine");
        long rows = DosyaListesi.Yaz(at, csv, No, (n, y) => { }, out unread);
        var lines = File.ReadAllLines(csv);
        T("list: one line for each item", rows == 16 && lines.Length == rows + 1 && unread == 0);
        T("list: quotes are doubled and no cell can be a formula", lines.Any(x => x.Contains("=cmd,\"\"x\"\".txt\"")) && lines.Skip(1).All(x => x.StartsWith("\"/T/")));
        var stop = new CancellationTokenSource();
        stop.Cancel();
        var old = File.ReadAllBytes(csv);
        try { DosyaListesi.Yaz(at, csv, stop.Token, (n, y) => { }, out unread); } catch (OperationCanceledException) { }
        T("list: a cancelled list leaves the old file, and other files are not touched", File.ReadAllBytes(csv).SequenceEqual(old)
            && File.ReadAllText(csv + ".part") == "mine" && Directory.GetFiles(work, "list.csv*").Length == 2);
    }

    static string Keys(IEnumerable<KeyValuePair<string, string>> l) { return string.Join(" ", l.Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal)); }

    /// <summary>What cannot be stored in an ordinary Windows file must be listed by every way of copying.</summary>
    static void LossTests()
    {
        var v = Volume(new FakeDisk(Pages.Load(Path.Combine(extras, "macdata.img"))));
        var root = new Konum { B = v, Cnid = Birim.Kok, Ad = v.Ad };
        const string lost = "/Sub/tagged.txt /font /only-resource /photo.jpg";
        string to = NewFolder("loss-sync");
        var s = Sync(v, to);
        s.Uygula(s.Planla(Birim.Kok));
        T("sync: Mac-only data that stays behind is listed", Keys(s.Sonuc.EkKayip) == lost);
        s = Sync(v, to);
        s.Uygula(s.Planla(Birim.Kok));
        T("sync: it is listed again when nothing has changed", s.Sonuc.Dosya == 0 && Keys(s.Sonuc.EkKayip) == lost);

        var f = new FotoToplama(v, NewFolder("loss-photos"), true, No, null);
        f.Tara(root);
        f.Kopyala();
        T("photos: Mac-only data that stays behind is listed", f.Sonuc.Dosya == 1 && Keys(f.Sonuc.EkKayip) == "/photo.jpg");
        T("photos: a link is listed as skipped", Keys(f.Sonuc.Atlanan) == "/link.jpg");

        Func<string, KopyaDenetimi> verify = x => { var d = new KopyaDenetimi(No, null); d.Denetle(root, x); return d; };
        T("verify: a file whose content is only in the resource fork is not called complete", !verify(to).Tam && Keys(verify(to).Farkli) == "/only-resource");

        // A folder deeper than the limit: its files are not copied, and nobody may say otherwise.
        var disk = new FakeDisk(Pages.Load(Path.Combine(images, "kucuk.img")));
        var day = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        Change(disk, y =>
        {
            uint c = 2;
            for (int i = 0; i < 205; i++) { y.KlasorAc(c, "d"); c = y.Ara(c, "d").Cnid; }
            Add(y, c, "deep.txt", "deep", day);
        });
        v = Volume(new FakeDisk(disk.Media));
        root = new Konum { B = v, Cnid = Birim.Kok, Ad = v.Ad };
        to = NewFolder("loss-deep");
        s = Sync(v, to);
        var p = s.Planla(Birim.Kok);
        s.Uygula(p);
        T("sync: a folder that is too deep is a problem, not a detail", p.Sorunlar.Count == 1 && p.Sorunlar[0].Key.EndsWith("/d/d"));
        T("verify: a folder that is too deep is not called complete", !verify(to).Tam);
        var k = new Kopyalayici(v, No, null);
        k.Kopyala(v.Listele(Birim.Kok), NewFolder("loss-deep2"));
        T("copy: a folder that is too deep counts as not copied", k.Sonuc.Hatalar.Count == 1);
    }

    static void TargetTests()
    {
        var v = Volume(new FakeDisk(Pages.Load(Path.Combine(images, "kucuk.img"))));
        string to = NewFolder("target");
        try
        {
            foreach (var x in new[] { null, "", @"\\?\UNC\localhost@51234\0123456789abcdef0123456789abcdef\Mac\Sub", @"\\?\UNC\127.0.0.1@51234\DavWWWRoot" })
            {
                HedefYeri.YolKancasi = y => x;
                string n = x == null ? "a path that cannot be resolved" : x == "" ? "an empty path" : x;
                T("target refused by sync, photos and list: " + n, Error(() => Sync(v, to)) != null && Error(() => new FotoToplama(v, to, true, No, null)) != null
                    && Error(() => { int bad; DosyaListesi.Yaz(new Konum { B = v, Cnid = Birim.Kok, Ad = "x" }, Path.Combine(to, "x.csv"), No, (a, b) => { }, out bad); }) != null);
            }
        }
        finally { HedefYeri.YolKancasi = null; }
        T("target: an ordinary folder is accepted", Error(() => Sync(v, to)) == null && Directory.GetFileSystemEntries(to).Length == 0);
    }

    /// <summary>The disk drops off the bus at a place, not after a number of reads.</summary>
    static void RescueCutTests()
    {
        var d = Noise(12 << 20, 8);
        var disk = new BadDisk(d);
        foreach (long s in new long[] { 0, 9000, 9001, 9200, 20479, 20480 }) disk.Cut.Add(s);
        disk.Dead.Add(15000);
        string f = Path.Combine(NewFolder("rescue-cut"), "cut.img");
        Func<int, int> runs = limit =>
        {
            for (int n = 1; n <= limit; n++)
                using (var c = new KurtarmaKopyasi(disk, -1, 0, d.Length, f, No))
                    try { c.Calistir(); return n; }
                    catch (DiskAyrildiHatasi) { }
            return -1;
        };
        int first = runs(60);
        var expected = (byte[])d.Clone();
        foreach (long s in disk.Cut.Concat(disk.Dead)) Array.Clear(expected, (int)s * 512, 512);
        T("rescue: places that disconnect the disk do not stop the copy (" + first + " runs)", first > 0 && File.ReadAllBytes(f).SequenceEqual(expected) && File.Exists(f + ".sha256"));
        disk.Dead.Clear();
        disk.Cut.Remove(20480);
        int again = runs(60);
        Buffer.BlockCopy(d, 15000 * 512, expected, 15000 * 512, 512);
        Buffer.BlockCopy(d, 20480 * 512, expected, 20480 * 512, 512);
        T("rescue: trying again reaches the places behind them (" + again + " runs)", again > 0 && File.ReadAllBytes(f).SequenceEqual(expected));
    }

    static void RescueChangedTests()
    {
        string dir = NewFolder("rescue-changed");
        foreach (string image in new[] { Path.Combine(images, "gunluk.img"), Path.Combine(images, "gpt.img"), Path.Combine(apfs, "duz.img") })
        {
            var good = File.ReadAllBytes(image);
            string name = Path.GetFileNameWithoutExtension(image), f = Path.Combine(dir, name + ".copy");
            long bas = Bolum.Bul(new BadDisk(good)).First(x => x.Okunabilir).Bas;
            bool hfs = !image.StartsWith(apfs);
            Action<byte[], string> start = (data, to) =>
            {
                var b = new BadDisk(data, "disk") { UnplugAt = 6 };
                using (var c = new KurtarmaKopyasi(b, -1, 0, data.Length, to, No)) try { c.Calistir(); } catch (DiskAyrildiHatasi) { }
            };
            start(good, f);
            var changed = (byte[])good.Clone();
            // HFS+: change date in the volume header. APFS: the ring of checkpoints, not the copy in block 0.
            long at = hfs ? bas + 1024 + 20 : bas + (long)Coz.K64(good, (int)bas + 112) * 4096 + 5 * 4096 + 100;
            changed[at] ^= 0x10;
            T("rescue: " + name + " was changed in between: not continued", Error(() => new KurtarmaKopyasi(new BadDisk(changed, "disk"), -1, 0, good.Length, f, No).Dispose()) != null);
            changed = (byte[])good.Clone();
            for (int i = 2 << 20; i < 3 << 20; i++) changed[i] ^= 0x55;
            T("rescue: " + name + " has other contents: not continued", Error(() => new KurtarmaKopyasi(new BadDisk(changed, "disk"), -1, 0, good.Length, f, No).Dispose()) != null);
            var same = new BadDisk(good, "disk");
            for (long s = bas / 512; s < bas / 512 + 8; s++) same.Dead.Add(s);       // cannot be compared any more, but was copied
            string error = Error(() => { using (var c = new KurtarmaKopyasi(same, -1, 0, good.Length, f, No)) c.Calistir(); });
            T("rescue: " + name + " is unchanged: continued", error == null && File.ReadAllBytes(f).SequenceEqual(good));
        }
    }

    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        images = Path.GetFullPath(a[0]);
        work = Path.GetFullPath(a[1]);
        extras = Path.GetFullPath(a[2]);
        apfs = Path.GetFullPath(a[3]);
        Directory.CreateDirectory(work);
        Ayarlar.Klasor = Path.Combine(work, "settings");
        KurtarmaKaydi.Klasor = Path.Combine(work, "records");
        KurtarmaKaydi.EskiKlasor = Path.Combine(work, "records-old");
        Dil.Ingilizce = true;
        foreach (var t in new Action[] { SyncTests, RescueTests, HostileTests, UsageTests, ToolTests, LossTests, TargetTests, RescueCutTests, RescueChangedTests })
            try { t(); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL  " + e); }
        Console.WriteLine(failed + " failures");
        return failed == 0 ? 0 : 1;
    }
}
