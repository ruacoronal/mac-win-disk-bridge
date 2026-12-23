// Data-safety tests on the disk in memory of FakeDisk.cs.
// Usage: SafetyTests.exe power <image folder> <work folder> <step>   power loss with a volatile write cache
//        SafetyTests.exe rules <image folder> <work folder>          stale cache, wrong disk, atomic moves, Explorer
//        SafetyTests.exe packed <folder> <work folder>               *.lzfse packed by macOS against *.raw
//        SafetyTests.exe write <folder> <output folder>              writes to copies of the HFS+ images of macOS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using MacWinDiskBridge;
using Microsoft.Win32.SafeHandles;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static class SafetyTests
{
    static int failed;
    static string work, images;
    static readonly CancellationToken No = CancellationToken.None;

    static void T(string name, bool ok) { if (!ok) failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); }

    static string Error(Action a) { try { a(); return null; } catch (DiskHatasi e) { return e.Message; } }

    static HfsYazici Open(Kaynak k)
    {
        var b = Bolum.Bul(k).First(x => x.Okunabilir);
        KurtarmaKaydi.Tamamla(k, b.Bas, b.Boyut);
        return HfsYazici.Ac(new HfsPlus(k, b.Bas, b.Boyut), No, x => { });
    }

    static HfsPlus Volume(Kaynak k)
    {
        var b = Bolum.Bul(k).First(x => x.Okunabilir);
        return new HfsPlus(k, b.Bas, b.Boyut);
    }

    static byte[] Content(Birim b, Oge o)
    {
        var m = new MemoryStream();
        foreach (var x in b.Icerik(o, 0, o.Boyut)) m.Write(x, 0, x.Length);
        return m.ToArray();
    }

    static void Dump(HfsPlus b, uint c, string path, SortedDictionary<string, string> s)
    {
        foreach (var o in b.Listele(c))
        {
            string p = path + "/" + o.Ad;
            if (o.Ad.StartsWith(".journal", StringComparison.Ordinal)) continue;     // the journal itself always differs
            if (o.Klasor) { s[p + "/"] = ""; Dump(b, o.Cnid, p, s); continue; }
            if (o.Sembolik) { s[p] = "BAG"; continue; }
            using (var h = SHA256.Create()) s[p] = o.Boyut + " " + BitConverter.ToString(h.ComputeHash(Content(b, o)));
        }
    }

    static SortedDictionary<string, string> State(Kaynak k)
    {
        var s = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Dump(Volume(k), 2, "", s);
        return s;
    }

    static void Add(HfsYazici y, uint c, string ad, byte[] d, bool replace = false)
    {
        y.DosyaYaz(c, ad, new MemoryStream(d), d.Length, DateTime.UtcNow, DateTime.UtcNow, replace, No, n => { });
    }

    static void Work(HfsYazici y)
    {
        var r = new Random(1);
        var b = y.Birim;
        uint c = y.KlasorAc(2, "New folder");
        for (int i = 0; i < 12; i++) { var d = new byte[r.Next(30000)]; r.NextBytes(d); Add(y, c, "file " + i, d); }
        foreach (var x in b.Listele(b.Ara(2, "Çok Dosya").Cnid).Take(15)) y.Sil(x, No, () => { });
        uint bel = b.Ara(2, "Belgeler").Cnid;
        Add(y, bel, "büyük.bin", new byte[50000], true);
        y.Tasi(b.Ara(bel, "delik.bin"), c, "moved.bin");
        y.YenidenAdlandir(b.Ara(2, "Belgeler"), "Archive");
        y.Bitir();
    }

    static void ClearRecords()
    {
        if (Directory.Exists(KurtarmaKaydi.Klasor)) Directory.Delete(KurtarmaKaydi.Klasor, true);
    }

    /// <summary>Almost no free space, and what is left lies in one-block holes.</summary>
    static Pages Fill(Pages p)
    {
        var k = new FakeDisk(p);
        var y = Open(k);
        uint c = y.KlasorAc(2, "fill");
        for (int i = 0; ; i++)          // the index of the disk may grow meanwhile, so ask again each time
        {
            long room = y.KullanilabilirBayt - 140 * 4096;
            if (room <= 0) break;
            Add(y, c, "f" + i, new byte[Math.Min(room, 1 << 20)]);
            y.Bitir();
        }
        y.Kapat();
        return k.Media;
    }

    static int Power(string name, Pages start, int sector, int step, bool mutant)
    {
        ClearRecords();
        var before = State(new FakeDisk(start, sector));
        var clean = new FakeDisk(start, sector);
        var y0 = Open(clean);
        int first = clean.Events;
        Work(y0);
        int last = clean.Events;
        var after = State(new FakeDisk(clean.Media, sector));
        int old = 0, done = 0, bad = 0, saved = 0;
        for (int i = first + 1; i <= last; i += step)
            for (int mode = 0; mode < 4; mode++)
            {
                ClearRecords();
                var k = new FakeDisk(start, sector) { FailAt = i, LossMode = mode, Loss = new Random(i * 10 + mode), IgnoreFlush = mutant };
                if (Error(() => Work(Open(k))) == null) { bad++; Console.WriteLine("no failure at " + i); }
                var media = k.Media;
                if (mode == 3)      // the power fails again while the change is being completed
                {
                    var k2 = new FakeDisk(media, sector) { FailAt = 1 + i % 9, LossMode = 2, Loss = new Random(i), IgnoreFlush = mutant };
                    if (Error(() => Open(k2)) != null) media = k2.Media;
                    else media = k2.Media;
                }
                var f = new FakeDisk(media, sector);
                string e = Error(() => Open(f).Kapat());
                SortedDictionary<string, string> s = null;
                if (e == null) e = Error(() => s = State(new FakeDisk(f.Media, sector)));
                if (e == null && s.SequenceEqual(before)) old++;
                else if (e == null && s.SequenceEqual(after)) done++;
                else { bad++; if (bad < 4 && !mutant) Console.WriteLine("   event " + i + " mode " + mode + ": " + (e ?? "a mixed state")); }
                if (!mutant && e == null && (i * 4 + mode) % 13 == 0)
                    f.Media.Save(Path.Combine(work, name + "_" + (saved++) + ".sparse"));
            }
        Console.WriteLine("{0}{1}: {2} events, {3} old, {4} completed, {5} BAD", name, mutant ? " without flushes" : "", last - first, old, done, bad);
        return bad;
    }

    static void PowerAll(string dir, int step)
    {
        foreach (var f in new[] { "dolu_dugum.img", "hfsx.img", "gunluk.img", "buyuk.sparse" })
            T("power loss: " + f, Power(Path.GetFileNameWithoutExtension(f), Pages.Load(Path.Combine(dir, f)), 512, step, false) == 0);
        var p = Pages.Load(Path.Combine(dir, "dolu_dugum.img"));
        T("power loss: 4K sectors", Power("sector4k", p, 4096, step, false) == 0);
        T("power loss: full and fragmented", Power("full", Fill(p), 512, step, false) == 0);
        T("the test notices missing flushes", Power("dolu_dugum", p, 512, Math.Max(step, 5), true) > 0);
    }

    // --- rules ---

    static void SameDevice()
    {
        Func<long, int, DiskBilgisi> seen = (size, sector) => new DiskBilgisi { Boyut = size, Sektor = sector };
        byte[] id = Series(200, 3), other = Series(200, 3);
        other[150]++;                           // same model, another serial number
        T("the same device is recognized", DiskKaynagi.AyniMi(seen(1000, 512), Series(200, 3), 1000, 512, id));
        T("another device behind the number is not", !DiskKaynagi.AyniMi(seen(1000, 512), other, 1000, 512, id)
            && !DiskKaynagi.AyniMi(seen(1001, 512), id, 1000, 512, id) && !DiskKaynagi.AyniMi(seen(1000, 4096), id, 1000, 512, id)
            && !DiskKaynagi.AyniMi(null, id, 1000, 512, id) && !DiskKaynagi.AyniMi(seen(1000, 512), new byte[0], 1000, 512, id));
    }

    static FieldInfo Hook(string type, string name)
    {
        var f = typeof(Birim).Assembly.GetType("MacWinDiskBridge." + type).GetField(name);
        T("the program can be tested through " + type + "." + name, f != null);
        return f;
    }

    /// <summary>The class for real disks, with an image file in the place of the device. Windows is never asked for a disk.</summary>
    static void Device(string dir)
    {
        ClearRecords();
        FieldInfo open = Hook("DiskKaynagi", "AcKancasi"), ask = Hook("DiskKaynagi", "IoctlKancasi"), volumes = Hook("DiskKaynagi", "BirimKancasi");
        if (open == null || ask == null || volumes == null) return;
        string file = Path.Combine(work, "device.img"), other = Path.Combine(work, "device-other.img");
        File.Copy(Path.Combine(dir, "gunluk.img"), file, true);
        File.Copy(Path.Combine(dir, "gunluk.img"), other, true);
        string now = file;
        long size = new FileInfo(file).Length;
        byte serial = 1;
        bool there = true, numberUsed = true;
        var files = new List<FileStream>();
        open.SetValue(null, (Func<int, uint, SafeFileHandle>)((no, access) =>
        {
            if (!there || !numberUsed) return new SafeFileHandle(new IntPtr(-1), false);
            var f = new FileStream(now, FileMode.Open, (access & 0x40000000) != 0 ? FileAccess.ReadWrite : FileAccess.Read, FileShare.ReadWrite);
            files.Add(f);
            return f.SafeFileHandle;
        }));
        ask.SetValue(null, (Func<SafeFileHandle, uint, byte[], int, byte[]>)((h, code, input, n) =>
        {
            if (h.IsClosed) throw new ObjectDisposedException("device");      // as Windows calls do
            if (!there) return null;
            if (code == 0x00070024) return new byte[0];                 // not write protected
            if (code == 0x000700A0)                                     // geometry
            {
                var g = new byte[40];
                BitConverter.GetBytes(512).CopyTo(g, 20);
                BitConverter.GetBytes(size).CopyTo(g, 24);
                return g;
            }
            if (code != 0x002D1400) return null;                        // model, serial number, connection
            var o = new byte[64];
            o[28] = 7;
            o[40] = serial;
            return o;
        }));
        volumes.SetValue(null, (Func<List<string>>)(() => new List<string>()));
        try
        {
            using (var k = new DiskKaynagi(99))
            {
                T("device: the same one is recognized", k.HalaAyni());
                serial = 2;
                T("device: another serial number is noticed", !k.HalaAyni());
                serial = 1;
                size += 512;
                T("device: another size is noticed", !k.HalaAyni());
                size -= 512;
                numberUsed = false;
                T("device: a number that is gone is noticed", !k.HalaAyni());
                numberUsed = true;
                there = false;
                T("device: a pulled-out disk is noticed", !k.HalaAyni());
                there = true;
                T("device: and the right one is still accepted", k.HalaAyni());

                var b = Volume(k);
                now = other;                    // another disk of the same model and size has taken the number
                serial = 2;
                T("device: writing to another disk is refused", Error(() => HfsYazici.Ac(b, No, x => { })) != null && !k.Yazilabilir);
                now = file;
                serial = 1;
                var y = HfsYazici.Ac(b, No, x => { });
                Add(y, 2, "device.bin", Series(300000, 5));
                y.Bitir();
                y.Kapat();
            }
            T("device: a closed one is not the same", Error(() => { var k = new DiskKaynagi(99); k.Dispose(); if (k.HalaAyni()) throw new DiskHatasi("x"); }) == null);
            foreach (var f in files) f.Dispose();
            using (var k = new DosyaKaynagi(file))
                T("device: the file was written", Content(Volume(k), Volume(k).Ara(2, "device.bin")).SequenceEqual(Series(300000, 5)));
            T("device: the other disk is untouched", File.ReadAllBytes(other).SequenceEqual(File.ReadAllBytes(Path.Combine(dir, "gunluk.img"))));
        }
        finally
        {
            open.SetValue(null, null);
            ask.SetValue(null, null);
            volumes.SetValue(null, null);
        }
        ClearRecords();
    }

    /// <summary>4K sectors, but a partition that ends inside one: the backup header cannot be written alone.</summary>
    static void UnevenPartition(string dir)
    {
        ClearRecords();
        var p = Pages.Load(Path.Combine(dir, "gunluk.img"));
        long size = p.Length + 1536, end = p.Length;
        var h = new byte[512];
        p.Read(end - 1024, h, 512);
        p.Write(end + 512, h, 0, 512);
        p.Length += 4096;
        var k = new FakeDisk(p, 4096);
        T("a partition that ends inside a sector is not opened for writing",
            Error(() => HfsYazici.Ac(new HfsPlus(k, 0, size), No, x => { })) != null && k.Events == 0 && !k.Yazilabilir);
        T("it can be read", StateOf(new HfsPlus(k, 0, size)).Count > 100);
        HfsYazici y = null;
        T("with 512-byte sectors it can be written", Error(() => y = HfsYazici.Ac(new HfsPlus(new FakeDisk(p), 0, size), No, x => { })) == null);
        if (y != null) y.Kapat();

        // What 0.6.1 left behind there: a record with a sector that may not be written
        k = new FakeDisk(p, 4096);
        Func<long, Degisim> change = pos =>
        {
            var d = new Degisim { Konum = pos, Eski = k.Peek(pos, 4096), Yeni = k.Peek(pos, 4096) };
            d.Yeni[1024 + 71]++;
            return d;
        };
        KurtarmaKaydi.Yaz(KurtarmaKaydi.Kimlik(k, 0), new List<Degisim> { change(0), change(end) });
        T("a record that cannot be completed does not lock the disk out", Error(() => KurtarmaKaydi.Tamamla(k, 0, size)) == null
            && k.Events == 0 && Error(() => new HfsPlus(k, 0, size)) == null);
        T("the record is set aside, not deleted", Directory.GetFiles(KurtarmaKaydi.Klasor).Count(x => x.EndsWith(".eski")) == 1);
        T("a properly ejected volume has no warning", new HfsPlus(k, 0, size).Uyarilar.Count == 0);
        var half = k.Peek(1024, 512);
        half[6] &= 0xFE;                        // how 0.6.1 marked a volume while it was writing
        k.ChangeBehind(1024, half);
        k = new FakeDisk(k.Media, 4096);
        var warned = new HfsPlus(k, 0, size).Uyarilar;
        T("a half-written volume with a clean journal has a warning", warned.Count == 1 && Dil.C(warned[0]).Contains("First Aid"));
        ClearRecords();
    }

    static void StaleCache(string dir)
    {
        ClearRecords();
        var p = Pages.Load(Path.Combine(dir, "gunluk.img"));
        var other = Pages.Load(Path.Combine(dir, "hfsx.img"));
        var k = new FakeDisk(p);
        var b = Volume(k);
        State(k);
        k.OnOpenForWriting = () => other;       // unplugged; another disk now has the same number
        T("another disk behind the same number is refused", Error(() => HfsYazici.Ac(b, No, x => { })) != null);

        k = new FakeDisk(p);
        b = Volume(k);
        State(k);
        var h = k.Peek(1024, 512);
        h[68 + 3]++;                            // write counter: the disk was used elsewhere in between
        k.ChangeBehind(1024, h);
        T("a disk changed since it was opened is refused", Error(() => HfsYazici.Ac(b, No, x => { })) != null);

        k = new FakeDisk(p);
        var y = Open(k);
        var before = k.Media.Copy();
        y.KlasorAc(2, "x");
        long cat = Coz.U32(k.Peek(1024 + 272 + 16, 4), 0) * 4096L;
        var s = k.Peek(cat, 512);
        s[511] ^= 1;
        k.ChangeBehind(cat, s);
        var changed = k.Media.Copy();
        T("commit stops when a sector is not what was read", Error(y.Bitir) != null);
        T("nothing was written by that commit", changed.P.All(x => k.Media.P[x.Key].SequenceEqual(x.Value)));
        T("no record is left from that commit", !Directory.Exists(KurtarmaKaydi.Klasor) || Directory.GetFiles(KurtarmaKaydi.Klasor).Length == 0);
        ClearRecords();
    }

    /// <summary>Imitates a PC on which Windows keeps most ports to itself, in one block.</summary>
    static void ReservedPorts()
    {
        var hook = Hook("DavSunucu", "DinleKancasi");
        if (hook == null) return;
        var b = Volume(new FakeDisk(Pages.Load(Path.Combine(images, "gunluk.img"))));
        hook.SetValue(null, (Action<HttpListener, int>)((l, port) =>
        {
            if (port < 49152 + 10000) throw new HttpListenerException(32);
            l.Start();
        }));
        try
        {
            int bad = 0;
            for (int i = 0; i < 60; i++)
                if (Error(() => { using (var s = new DavSunucu(b, () => null)) { } }) != null) bad++;
            T("the drive server gets past a block of reserved ports (" + bad + " failures)", bad == 0);
        }
        finally { hook.SetValue(null, null); }
    }

    /// <summary>The same with the ports of this PC.</summary>
    static void ManyDrives(string dir)
    {
        var b = Volume(new FakeDisk(Pages.Load(Path.Combine(dir, "gunluk.img"))));
        int bad = 0;
        for (int i = 0; i < 300; i++)
            if (Error(() => { using (var s = new DavSunucu(b, () => null)) { } }) != null) bad++;
        T("the drive server starts 300 times (" + bad + " failures)", bad == 0);
    }

    /// <summary>A stream that does something once, after its first part was read.</summary>
    class Interrupting : MemoryStream
    {
        public Action Then;
        public Interrupting(byte[] b) : base(b) { }
        public override int Read(byte[] b, int at, int n)
        {
            if (Position > 0 && Then != null) { var t = Then; Then = null; t(); }
            return base.Read(b, at, n);
        }
    }

    /// <summary>After sleep the disk may have been used on a Mac: not even file contents may be written then.</summary>
    static void Elsewhere(string dir)
    {
        ClearRecords();
        var p = Pages.Load(Path.Combine(dir, "gunluk.img"));
        var k = new FakeDisk(p);
        Action change = () =>
        {
            Thread.Sleep(1100);
            var h = k.Peek(1024, 512);
            h[68 + 3]++;
            k.ChangeBehind(1024, h);
        };
        var y = Open(k);
        change();
        int events = k.Events;
        T("used elsewhere: a new file is refused before its contents are written",
            Error(() => Add(y, 2, "n.bin", new byte[70000])) != null && k.Events == events && y.Kapali);

        k = new FakeDisk(p);
        y = Open(k);
        var s = new Interrupting(new byte[3 << 20]);
        s.Then = () => { change(); events = k.Events; };
        T("used elsewhere: writing stops in the middle of a file", Error(() => y.DosyaYaz(2, "n.bin", s, s.Length, DateTime.UtcNow,
            DateTime.UtcNow, false, No, n => { })) != null && s.Then == null && k.Events == events && y.Kapali);

        // Both without the pause that otherwise makes the program look at the header
        Action changeNow = () =>
        {
            var h = k.Peek(1024, 512);
            h[68 + 3]++;
            k.ChangeBehind(1024, h);
        };
        k = new FakeDisk(p);
        y = Open(k);
        y.KlasorAc(2, "x");
        changeNow();
        events = k.Events;
        T("used elsewhere: a commit writes nothing", Error(y.Bitir) != null && k.Events == events);

        // The same after so much reading that nothing of the volume is in memory: "old" and "now" are then both the new content
        var large = Pages.Load(Path.Combine(dir, "gunluk.img"));
        long end = large.Length;
        large.Length += 64 << 20;
        k = new FakeDisk(large);
        y = HfsYazici.Ac(new HfsPlus(k, 0, end), No, x => { });
        y.KlasorAc(2, "x");
        changeNow();
        for (int i = 0; i < 60; i++) k.Oku(end + ((long)i << 20), 512);
        events = k.Events;
        T("used elsewhere: a commit writes nothing, also when the memory was needed for other reads",
            Error(y.Bitir) != null && k.Events == events && y.Kapali);
        k = new FakeDisk(Pages.Load(Path.Combine(dir, "dolu_dugum.img")));
        y = Open(k);
        changeNow();
        events = k.Events;
        T("used elsewhere: the directory is not enlarged", Error(() => { for (int i = 0; i < 3000; i++) y.KlasorAc(2, "folder " + i); }) != null
            && k.Events == events && y.Kapali);
        ClearRecords();
    }

    static void Interrupted(string dir)
    {
        ClearRecords();
        var p = Pages.Load(Path.Combine(dir, "gunluk.img"));
        var k = new FakeDisk(p);
        var y = Open(k);
        y.KlasorAc(2, "x");
        k.FailAt = k.Events + 4;                // after the "being written" header is on the disk
        Error(y.Bitir);
        k = new FakeDisk(k.Media);
        uint a = Coz.U32(k.Peek(1024 + 4, 4), 0);
        T("an interrupted write is marked on the disk itself", (a & 1 << 8) == 0 && (a & 1 << 11) != 0);
        T("another PC is told about it", Volume(k).Uyarilar.Count > 0);
        T("the PC with the record completes it", Error(() => Open(k).Kapat()) == null && Volume(k).Ara(2, "x") != null);
        T("the mark is removed afterwards", (Coz.U32(k.Peek(1024 + 4, 4), 0) & (1 << 8 | 1 << 11)) == 1 << 8);
        // A record and header written by 0.6.1, which cleared bit 8 only
        ClearRecords();
        k = new FakeDisk(p);
        y = Open(k);
        y.KlasorAc(2, "x");
        k.FailAt = k.Events + 4;
        Error(y.Bitir);
        k = new FakeDisk(k.Media);
        var h = k.Peek(1024, 512);
        h[6] = (byte)(h[6] & ~8);
        k.ChangeBehind(1024, h);
        T("a record left by 0.6.1 is still completed", Error(() => Open(k).Kapat()) == null && Volume(k).Ara(2, "x") != null);
        ClearRecords();
    }

    static int Dav(DavSunucu s, string method, string path, byte[] body, params string[] headers)
    {
        var u = s.Unc.Split('\\');               // \\localhost@port\key\name
        string root = "http://localhost:" + u[2].Split('@')[1] + "/" + u[3] + "/" + Uri.EscapeDataString(u[4]) + "/";
        var q = (HttpWebRequest)WebRequest.Create(root + path);
        q.Method = method;
        q.Proxy = null;
        for (int i = 0; i < headers.Length; i += 2)
            if (headers[i] == "Chunked") q.SendChunked = true;      // the length is not announced
            else q.Headers[headers[i]] = headers[i] == "Destination" ? root + headers[i + 1] : headers[i + 1];
        if (body != null) using (var r = q.GetRequestStream()) r.Write(body, 0, body.Length);
        try { using (var c = (HttpWebResponse)q.GetResponse()) return (int)c.StatusCode; }
        catch (WebException e) { using (var c = (HttpWebResponse)e.Response) return c == null ? 0 : (int)c.StatusCode; }
    }

    static void Explorer(string dir)
    {
        ClearRecords();
        var p = Pages.Load(Path.Combine(dir, "gunluk.img"));
        var k = new FakeDisk(p);
        var y = Open(k);
        var d = new byte[70000];
        new Random(5).NextBytes(d);
        using (var s = new DavSunucu(y.Birim, () => y))
        {
            T("upload succeeds", Dav(s, "PUT", "a.bin", d) == 201);
            var now = new FakeDisk(k.Media);    // the power fails right after "done" was reported
            Oge o = null;
            string e = Error(() => { Open(now).Kapat(); var b = Volume(now); o = b.Ara(2, "a.bin"); });
            T("a reported upload survives a power loss", e == null && o != null && Content(Volume(now), o).SequenceEqual(d));
            T("a reported rename survives a power loss", Dav(s, "MOVE", "a.bin", null, "Destination", "b.bin") == 201
                && Volume(new FakeDisk(k.Media)).Ara(2, "b.bin") != null);
            Func<string, Oge> onDisk = n => Volume(new FakeDisk(k.Media)).Ara(2, n);
            T("an empty file is on the disk once it is closed", Dav(s, "PUT", "empty.txt", new byte[0]) == 201
                && Dav(s, "LOCK", "empty.txt", new byte[0]) == 200 && Dav(s, "UNLOCK", "empty.txt", null) == 204 && onDisk("empty.txt") != null);
            Dav(s, "PUT", "timer.txt", new byte[0]);
            for (int i = 0; i < 60 && onDisk("timer.txt") == null; i++) Thread.Sleep(100);
            T("or by itself soon after", onDisk("timer.txt") != null);
            int commits = y.Islem;
            T("a new file with contents costs one commit", Dav(s, "PUT", "one.txt", new byte[0]) == 201 && Dav(s, "LOCK", "one.txt", new byte[0]) == 200
                && Dav(s, "PUT", "one.txt", d) == 204 && Dav(s, "UNLOCK", "one.txt", null) == 204 && y.Islem == commits + 1
                && Content(Volume(new FakeDisk(k.Media)), onDisk("one.txt")).SequenceEqual(d));
            T("a reported folder survives a power loss", Dav(s, "MKCOL", "folder", null) == 201 && onDisk("folder") != null);
            T("a file created by a lock survives a power loss", Dav(s, "LOCK", "locked.txt", new byte[0]) == 201
                && Dav(s, "UNLOCK", "locked.txt", null) == 204 && onDisk("locked.txt") != null);
            k.FlushMs = 5;
            T("parallel uploads", Enumerable.Range(0, 24).AsParallel().WithDegreeOfParallelism(8)
                .Select(i => Dav(s, "PUT", "p" + i, d)).All(x => x == 201));
            var v = Volume(new FakeDisk(k.Media));
            k.FlushMs = 0;
            T("no write or read runs during a flush (" + k.Overlaps + ")", k.Overlaps == 0);
            T("all of them are on the disk", Enumerable.Range(0, 24).All(i => v.Ara(2, "p" + i) != null));

            // Replacing: the target may only disappear together with the move
            T("overwrite by moving", Dav(s, "MOVE", "p0", null, "Destination", "p1", "Overwrite", "T") == 204);
            v = Volume(new FakeDisk(k.Media));
            T("exactly one of the two is left", v.Ara(2, "p0") == null && v.Ara(2, "p1") != null);
            uint c = y.Birim.Ara(2, "sabit1") == null ? 0 : 1u;
            T("moving a protected file over another is refused", c == 1 && Dav(s, "MOVE", "sabit1", null, "Destination", "p2", "Overwrite", "T") >= 400);
            y.Bitir();
            T("the target of a refused move is still there", Volume(new FakeDisk(k.Media)).Ara(2, "p2") != null);

            string told = null;
            s.Yuklenemedi += m => told = m;
            T("an upload without room is refused and reported", Dav(s, "PUT", "huge.bin", new byte[17 << 20]) >= 400
                && told != null && told.StartsWith("huge.bin", StringComparison.Ordinal));
            k.Media.Save(Path.Combine(work, "explorer.sparse"));
            k.FailAt = k.Events + 6;
            T("an upload that cannot be completed is not reported as done", Dav(s, "PUT", "z.bin", d) >= 400);
        }
        ClearRecords();
    }

    static string[] Saved()
    {
        string d = Path.Combine(Ayarlar.Klasor, "not-copied");
        return Directory.Exists(d) ? Directory.GetFiles(d) : new string[0];
    }

    /// <summary>Explorer has already deleted the original when it moves a file: a refused upload may be the only copy.</summary>
    static void Refused(string dir)
    {
        ClearRecords();
        var k = new FakeDisk(Pages.Load(Path.Combine(dir, "gunluk.img")));
        var y = Open(k);
        var d = Series(3000000, 11);
        var small = Series(5000, 7);
        var told = new List<string>();
        using (var s = new DavSunucu(y.Birim, () => y))
        {
            s.Yuklenemedi += m => { lock (told) told.Add(m); };
            Func<string, string, byte[], bool> refused = (name, path, body) =>
            {
                told.Clear();
                var before = Saved();
                int code = Dav(s, "PUT", path, body);
                var added = Saved().Except(before).ToList();
                return code >= 400 && told.Count == 1 && told[0].Contains(name) && added.Count == 1 && told[0].Contains(added[0])
                    && Path.GetExtension(added[0]) == Path.GetExtension(name) && File.ReadAllBytes(added[0]).SequenceEqual(body);
            };
            int there = Saved().Length;
            T("a successful upload leaves nothing on the PC", Dav(s, "PUT", "good.bin", d) == 201 && Saved().Length == there);
            T("no room on the Mac disk: reported and kept", refused("huge.bin", "huge.bin", Series(17 << 20, 3)));
            T("a folder has that name: reported and kept", refused("Belgeler", "Belgeler", small));
            T("the folder does not exist: reported and kept", refused("x.bin", "nowhere/x.bin", small));
            T("the same name twice: both are kept", refused("x.bin", "nowhere/x.bin", d) && Saved().Count(x => Path.GetFileName(x).StartsWith("x")) == 2);
            string longName = new string('u', 180) + ".bin";
            told.Clear();
            var earlier = Saved();
            Dav(s, "PUT", "nowhere/" + longName, small);
            var kept = Saved().Except(earlier).ToList();
            T("a path beyond 259 characters: kept", kept.Count == 1 && kept[0].Length > 259 && kept[0].EndsWith(longName) && told.Count == 1
                && told[0].Contains(kept[0]) && File.ReadAllBytes(@"\\?\" + Path.GetFullPath(kept[0])).SequenceEqual(small));
            var move = Hook("GelenGovde", "Tasi");
            if (move != null)
            {
                var real = (Action<string, string>)move.GetValue(null);
                int left = 3;
                move.SetValue(null, (Action<string, string>)((from, to) => { if (left-- > 0) throw new IOException("in use"); real(from, to); }));
                T("a virus scanner holds the copy for a moment: kept", refused("held.bin", "nowhere/held.bin", d));
                move.SetValue(null, (Action<string, string>)((from, to) => { throw new IOException("in use"); }));
                told.Clear();
                earlier = Saved();
                Dav(s, "PUT", "nowhere/stuck.bin", d);
                kept = Saved().Except(earlier).ToList();
                T("the copy cannot be renamed: kept under its temporary name, and reported", kept.Count == 1 && kept[0].EndsWith(".part")
                    && told.Count == 1 && told[0].Contains("stuck.bin") && told[0].Contains(kept[0]) && File.ReadAllBytes(kept[0]).SequenceEqual(d));
                move.SetValue(null, real);
                foreach (string f in kept) File.Delete(f);
            }
            told.Clear();
            int count = Saved().Length;
            T("a refused empty file is not worth a report", Dav(s, "PUT", "nowhere/e.bin", new byte[0]) >= 400 && told.Count == 0 && Saved().Length == count);
            var u = s.Unc.Split('\\');
            var q = (HttpWebRequest)WebRequest.Create("http://localhost:" + u[2].Split('@')[1] + "/00000000000000000000000000000000/Mac/stranger.bin");
            q.Method = "PUT";
            q.Proxy = null;
            using (var r = q.GetRequestStream()) r.Write(small, 0, small.Length);
            try { q.GetResponse().Close(); } catch (WebException) { }
            T("nothing is kept from a request without the key", told.Count == 0 && Saved().Length == count);

            T("an upload of unknown length succeeds", Dav(s, "PUT", "chunked.bin", d, "Chunked", "") == 201
                && Content(y.Birim, y.Birim.Ara(2, "chunked.bin")).SequenceEqual(d));
            told.Clear();
            T("an upload of unknown length is refused: reported and kept", Dav(s, "PUT", "nowhere/chunk.bin", d, "Chunked", "") >= 400 && told.Count == 1
                && Saved().Count(x => Path.GetFileName(x) == "chunk.bin" && told[0].Contains(x) && File.ReadAllBytes(x).SequenceEqual(d)) == 1);

            y.Kapat();
            T("writing was turned off: reported and kept", refused("late.bin", "late.bin", d));
        }

        k = new FakeDisk(Pages.Load(Path.Combine(dir, "gunluk.img")));
        y = Open(k);
        using (var s = new DavSunucu(y.Birim, () => y))
        {
            s.Yuklenemedi += m => { lock (told) told.Add(m); };
            told.Clear();
            var before = Saved();
            k.FailAt = k.Events + 2;                    // the disk is pulled out in the middle of the file
            T("the disk was pulled out: reported and kept", Dav(s, "PUT", "cut.bin", d) >= 400 && told.Count == 1
                && Saved().Except(before).Count(x => told[0].Contains(x) && File.ReadAllBytes(x).SequenceEqual(d)) == 1);
        }
        T("no partial files are left", !Saved().Any(x => x.EndsWith(".part")));
        ClearRecords();
    }

    // --- reading an unfinished journal, Mac-only information, verified copies ---

    static void Journal(string dir)
    {
        var clean = State(new FakeDisk(Pages.Load(Path.Combine(dir, "journal_clean.img"))));
        foreach (var f in new[] { "journal_le.img", "journal_be.img" })
        {
            var p = Pages.Load(Path.Combine(dir, f));
            var k = new FakeDisk(p);
            SortedDictionary<string, string> s = null;
            string e = Error(() => s = State(k));
            T(f + ": the latest state is read", e == null && s.SequenceEqual(clean));
            T(f + ": the user is told", Volume(k).Uyarilar.Count == 1);
            T(f + ": writing stays refused", Error(() => HfsYazici.Ac(Volume(k), No, x => { })) != null && !k.Yazilabilir);
            T(f + ": still readable after the refusal", State(k).SequenceEqual(clean));
            T(f + ": nothing was written", k.Events == 0);
        }
        var old = new FakeDisk(Pages.Load(Path.Combine(dir, "journal_old.img")));
        int warnings = -1;
        SortedDictionary<string, string> before = null;
        string x3 = Error(() => { warnings = Volume(old).Uyarilar.Count; before = State(old); });
        T("a damaged journal: the volume opens without it, with a warning", x3 == null && warnings == 1 && before.SequenceEqual(clean)
            && Volume(old).Uyarilar[0] != Volume(new FakeDisk(Pages.Load(Path.Combine(dir, "journal_le.img")))).Uyarilar[0]);
        var bad = new FakeDisk(Pages.Load(Path.Combine(dir, "journal_bad.img")));
        SortedDictionary<string, string> t = null;
        string x2 = Error(() => t = State(bad));
        T("a damaged journal is not used at all", x2 != null || !t.SequenceEqual(clean));
        foreach (var f in new[] { "journal_le.img", "journal_be.img" })     // a drive with 512-byte structures in a 4K enclosure
        {
            var k = new FakeDisk(Pages.Load(Path.Combine(dir, f)), 4096);
            SortedDictionary<string, string> s = null;
            string e = Error(() => s = State(k));
            T(f + ": also read with 4K sectors", e == null && s.SequenceEqual(clean) && Volume(k).Uyarilar.Count == 1 && k.Events == 0);
        }
        // Random damage must end in an error or a warning, never in a crash or an endless loop
        var r = new Random(4);
        var le = Pages.Load(Path.Combine(dir, "journal_le.img"));
        var h = new FakeDisk(le).Peek(1024, 512);
        var info = new FakeDisk(le).Peek(Coz.U32(h, 12) * 4096L, 52);
        long pos = (long)Coz.U64(info, 36), len = (long)Coz.U64(info, 44);
        int crash = 0;
        for (int i = 0; i < 400; i++)
        {
            var k = new FakeDisk(le);
            for (int n = 0; n < 3; n++)
                k.ChangeBehind(pos + (i % 2 == 0 ? r.Next(48) : r.Next((int)len)), new[] { (byte)r.Next(256) });
            try { State(k); }
            catch (DiskHatasi) { }
            catch (Exception e) { crash++; Console.WriteLine("      " + e.GetType().Name); }
        }
        T("400 randomly damaged journals", crash == 0);
    }

    static uint JournalSum(byte[] b, int n, int field)
    {
        uint c = 0;
        for (int i = 0; i < n; i++) c = (c << 8) ^ (c + (i >= field && i < field + 4 ? 0u : b[i]));
        return ~c;
    }

    /// <summary>Wrong values behind correct checksums: these reach the checks that plain damage never gets to.</summary>
    static void ForgedJournal(string dir)
    {
        var p = Pages.Load(Path.Combine(dir, "journal_le.img"));
        var d = new FakeDisk(p);
        long pos, len;
        FindJournal(d, out pos, out len);
        var head = d.Peek(pos, 512);
        long start = (long)Coz.K64(head, 8), unit = Coz.K32(head, 40);
        int size = (int)Coz.K32(head, 32);
        Func<long, long> at = x => pos + (x >= len ? x - len + unit : x);
        string applied = Volume(new FakeDisk(p)).Uyarilar[0];
        var r = new Random(11);
        int yes = 0, no = 0, crash = 0, wrote = 0;
        for (int i = 0; i < 600; i++)
        {
            var values = new long[] { 0, 1, 2, 511, 512, 513, 4096, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, -1, long.MaxValue, len, len - 1, len + 512,
                len - unit, r.Next(), (long)r.Next(1 << 12) * 512 };
            long v = values[r.Next(values.Length)];
            var k = new FakeDisk(p);
            if (i % 3 == 0)                                     // journal header
            {
                var h = (byte[])head.Clone();
                int f = new[] { 8, 16, 24, 32, 40 }[r.Next(5)];
                BitConverter.GetBytes(v).Take(f < 32 ? 8 : 4).ToArray().CopyTo(h, f);
                BitConverter.GetBytes(JournalSum(h, 44, 36)).CopyTo(h, 36);
                k.ChangeBehind(pos, h);
            }
            else                                                // list of blocks of the first group
            {
                var t = new byte[size];
                for (int n = 0; n < size; n += 512) k.Peek(at(start + n), 512).CopyTo(t, n);
                int count = t[2] | t[3] << 8, e = 16 + r.Next(1, count) * 16;
                int f = new[] { 2, 4, 12, e, e, e + 8, e + 8, e + 12 }[r.Next(8)];
                BitConverter.GetBytes(v).Take(f == 2 ? 2 : f == e ? 8 : 4).ToArray().CopyTo(t, f);
                BitConverter.GetBytes(JournalSum(t, 32, 8)).CopyTo(t, 8);
                for (int n = 0; n < size; n += 512) k.ChangeBehind(at(start + n), Coz.Kes(t, n, 512));
            }
            try
            {
                var b = Volume(k);
                if (b.Uyarilar.Count > 0 && b.Uyarilar[0] == applied) yes++; else no++;
                Dump(b, 2, "", new SortedDictionary<string, string>(StringComparer.Ordinal));
            }
            catch (DiskHatasi) { no++; }
            catch (Exception e) { crash++; Console.WriteLine("      " + e.GetType().Name); }
            if (k.Events != 0) wrote++;
        }
        T("600 forged journals: no crash, nothing written", crash == 0 && wrote == 0);
        T("forged journals reach the inner checks (" + yes + " used, " + no + " refused)", yes > 20 && no > 200);
    }

    static void FindJournal(FakeDisk d, out long pos, out long len)
    {
        var info = d.Peek(Coz.U32(d.Peek(1024, 512), 12) * 4096L, 52);
        pos = (long)Coz.U64(info, 36);
        len = (long)Coz.U64(info, 44);
    }

    /// <summary>A journal that needs too much memory is left alone, with the warning; the volume still opens.</summary>
    static void BigJournal(string dir)
    {
        var limit = typeof(Birim).Assembly.GetType("MacWinDiskBridge.Gunluk").GetField("EnCokBellek");
        T("the journal reader has a memory limit", limit != null);
        if (limit == null) return;
        var p = Pages.Load(Path.Combine(dir, "journal_le.img"));
        string applied = Volume(new FakeDisk(p)).Uyarilar[0];
        object old = limit.GetValue(null);
        limit.SetValue(null, 20000L);
        try
        {
            var k = new FakeDisk(Pages.Load(Path.Combine(dir, "journal_old.img")));
            long pos, len;
            FindJournal(k, out pos, out len);
            var x = k.Peek(pos + 512 + 9000, 1);
            x[0] ^= 1;                          // repairs the damaged byte: a usable journal on a complete volume
            k.ChangeBehind(pos + 512 + 9000, x);
            limit.SetValue(null, old);
            bool usable = Volume(k).Uyarilar[0] == applied;
            limit.SetValue(null, 20000L);
            HfsPlus b = null;
            string e = Error(() => b = Volume(k));
            T("the journal of this test is usable", usable);
            T("a journal over the limit: the volume opens with the old warning", e == null && b.Uyarilar.Count == 1 && b.Uyarilar[0] != applied);
        }
        finally { limit.SetValue(null, old); }
    }

    /// <summary>A journal with correct checksums whose contents make the volume unreadable: open it as it is on the disk.</summary>
    static void UnusableJournal(string dir)
    {
        var clean = State(new FakeDisk(Pages.Load(Path.Combine(dir, "journal_clean.img"))));
        foreach (string what in new[] { "header", "directory" })
        {
            var k = new FakeDisk(Pages.Load(Path.Combine(dir, "journal_old.img")));
            long pos, len;
            FindJournal(k, out pos, out len);
            var x = k.Peek(pos + 512 + 9000, 1);
            x[0] ^= 1;                          // the journal of this image is damaged on purpose; repair it
            k.ChangeBehind(pos + 512 + 9000, x);
            string used = Volume(new FakeDisk(k.Media)).Uyarilar[0];
            long end = (long)Coz.K64(k.Peek(pos, 512), 16);
            if (what == "header") k.ChangeBehind(pos + end - 512 + 40, new byte[8]);         // block size and count
            else k.ChangeBehind(pos + end - 512 + 272 + 16, new byte[4]);                    // where the catalog begins
            k = new FakeDisk(k.Media);          // nothing cached
            HfsPlus b = null;
            string e = Error(() => b = Volume(k));
            T("an unusable " + what + " in the journal: the volume opens without it", e == null && b.Uyarilar.Count == 1 && b.Uyarilar[0] != used
                && StateOf(b).SequenceEqual(clean) && k.Events == 0);
        }
    }

    /// <summary>One disk, two partitions (MBR).</summary>
    static Pages Join(Pages a, Pages b, int sector, out long second)
    {
        const long first = 2048 * 512;
        second = (first + a.Length + (1 << 20) - 1) / (1 << 20) * (1 << 20);
        var p = new Pages { Length = second + b.Length };
        var m = new byte[512];
        m[446 + 4] = m[462 + 4] = 0xAF;
        BitConverter.GetBytes((uint)(first / sector)).CopyTo(m, 446 + 8);
        BitConverter.GetBytes((uint)(a.Length / sector)).CopyTo(m, 446 + 12);
        BitConverter.GetBytes((uint)(second / sector)).CopyTo(m, 462 + 8);
        BitConverter.GetBytes((uint)(b.Length / sector)).CopyTo(m, 462 + 12);
        m[510] = 0x55;
        m[511] = 0xAA;
        p.Write(0, m, 0, 512);
        foreach (var x in a.P) p.Write(first + x.Key * Pages.Size, x.Value, 0, Pages.Size);
        foreach (var x in b.P) p.Write(second + x.Key * Pages.Size, x.Value, 0, Pages.Size);
        return p;
    }

    static SortedDictionary<string, string> StateOf(HfsPlus b)
    {
        var s = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string e = Error(() => Dump(b, 2, "", s));
        if (e != null) s["error"] = e;
        return s;
    }

    static void TwoPartitions(string dir)
    {
        ClearRecords();
        var clean = State(new FakeDisk(Pages.Load(Path.Combine(dir, "journal_clean.img"))));
        foreach (int sector in new[] { 512, 4096 })
        {
            long second;
            var p = Join(Pages.Load(Path.Combine(dir, "gunluk.img")), Pages.Load(Path.Combine(dir, "journal_le.img")), sector, out second);
            var k = new FakeDisk(p, sector);
            var l = Bolum.Bul(k).Where(x => x.Okunabilir).ToList();
            string s = " (" + sector + ")";
            T("two partitions are found" + s, l.Count == 2 && l[1].Bas == second);
            var a = new HfsPlus(k, l[0].Bas, l[0].Boyut);
            HfsPlus b = null;
            string e = Error(() => b = new HfsPlus(k, l[1].Bas, l[1].Boyut));
            T("the second one is read with its journal" + s, e == null && StateOf(b).SequenceEqual(clean));
            if (b == null) continue;
            var y = HfsYazici.Ac(a, No, x => { });
            T("writing to the first one leaves that as it is" + s, StateOf(b).SequenceEqual(clean));
            Add(y, 2, "new.bin", Series(50000, 3));
            y.Bitir();
            T("also after a write" + s, StateOf(b).SequenceEqual(clean));
            HfsPlus again = null;
            e = Error(() => again = new HfsPlus(k, l[1].Bas, l[1].Boyut));
            T("also when it is opened during writing" + s, e == null && StateOf(again).SequenceEqual(clean));
            y.Kapat();
            T("also after writing was closed" + s, StateOf(b).SequenceEqual(clean));
            T("not one byte outside the first partition was written" + s, k.Media.P.Where(x => x.Key * Pages.Size < 2048 * 512 || x.Key * Pages.Size >= second)
                .All(x => p.P.ContainsKey(x.Key) && p.P[x.Key].SequenceEqual(x.Value)));
            k.Media.Save(Path.Combine(work, "two-partitions-" + sector + ".sparse"));
        }
        ClearRecords();
    }

    static byte[] Series(int n, int k) { return Enumerable.Range(0, n).Select(i => (byte)((long)i * k % 251)).ToArray(); }

    /// <summary>Reads an AppleDouble file by its published layout: entries, then the ATTR table.</summary>
    static Dictionary<string, byte[]> AppleDoubleRead(byte[] b)
    {
        var s = new Dictionary<string, byte[]>();
        if (Coz.U32(b, 0) != 0x00051607 || Coz.U32(b, 4) != 0x00020000) throw new Exception("not AppleDouble");
        for (int i = 0; i < Coz.U16(b, 24); i++)
        {
            int e = 26 + i * 12, at = (int)Coz.U32(b, e + 4), n = (int)Coz.U32(b, e + 8);
            if (at + n > b.Length) throw new Exception("entry outside the file");
            if (Coz.U32(b, e) == 2) s["rsrc"] = Coz.Kes(b, at, n);
            if (Coz.U32(b, e) == 9) s["finder"] = Coz.Kes(b, at, 32);
        }
        if (Coz.U32(b, 84) != 0x41545452) throw new Exception("no attributes");
        for (int i = 0, g = 120; i < Coz.U16(b, 118); i++)
        {
            int n = b[g + 10];
            s[Encoding.UTF8.GetString(b, g + 11, n - 1)] = Coz.Kes(b, (int)Coz.U32(b, g), (int)Coz.U32(b, g + 4));
            g += (11 + n + 3) & ~3;
        }
        return s;
    }

    static void Extras(string dir)
    {
        foreach (var f in new[] { "extras.img", "apfs.img" })
        {
            var k = new FakeDisk(Pages.Load(Path.Combine(dir, f)));
            var b = Bolum.Bul(k).First(x => x.Okunabilir);
            var openApfs = typeof(Birim).Assembly.GetType("MacWinDiskBridge.ApfsKap").GetMethod("BirimleriAc");
            Birim v = b.Tur != "APFS" ? new HfsPlus(k, b.Bas, b.Boyut)
                : ((List<Birim>)openApfs.Invoke(null, new object[] { k, b.Bas, b.Boyut, new List<string>(), new List<KilitliBirim>() }))[0];
            var items = v.Listele(Birim.Kok).Where(o => !o.Klasor && !o.Sembolik).ToList();
            string name = f == "apfs.img" ? "ekli" : "font", target = Path.Combine(work, "copy-" + f);
            var c = new Kopyalayici(v, No, null);
            c.Kopyala(items, target + "-1");
            T(f + ": lost Mac information is listed", c.Sonuc.EkKayip.Count == 1 && c.Sonuc.EkKayip[0].Key == "/" + name
                && c.Sonuc.EkKayip[0].Value.Contains("com.apple.ResourceFork") && c.Sonuc.EkKayip[0].Value.Contains("com.example.note")
                && !c.Sonuc.EkKayip[0].Value.Contains("quarantine"));
            T(f + ": no extra files without the option", !Directory.GetFiles(target + "-1", "._*").Any());
            c = new Kopyalayici(v, No, null) { EkBilgi = true };
            c.Kopyala(items, target + "-2");
            T(f + ": nothing is lost with the option", c.Sonuc.EkKayip.Count == 0 && c.Sonuc.EkDosya == 1);
            var s = AppleDoubleRead(File.ReadAllBytes(Path.Combine(target + "-2", "._" + name)));
            T(f + ": AppleDouble content", s["rsrc"].SequenceEqual(Series(70000, 7)) && s["com.example.big"].SequenceEqual(Series(9000, 3))
                && Encoding.ASCII.GetString(s["com.example.note"]) == "merhaba" && Encoding.ASCII.GetString(s["finder"], 0, 8) == "FFILDMOV"
                && s.Count == 4);
        }
    }

    static void ExistingExtras(string dir)
    {
        var v = Volume(new FakeDisk(Pages.Load(Path.Combine(dir, "extras.img"))));
        var items = v.Listele(Birim.Kok).Where(o => o.Ad == "font").ToList();
        string target = Path.Combine(work, "copy-existing"), side = Path.Combine(target, "._font");
        Directory.CreateDirectory(target);
        File.WriteAllText(side, "mine");
        var c = new Kopyalayici(v, No, null) { EkBilgi = true };
        c.Kopyala(items, target);
        T("another ._ file is there: kept, and the loss is listed", File.ReadAllText(side) == "mine" && c.Sonuc.Dosya == 1
            && c.Sonuc.EkKayip.Count == 1 && c.Sonuc.EkKayip[0].Value.Contains("com.apple.ResourceFork"));
        File.Delete(side);
        c = new Kopyalayici(v, No, null) { EkBilgi = true };
        c.Kopyala(items, target);
        c = new Kopyalayici(v, No, null) { EkBilgi = true };
        c.Kopyala(items, target);
        T("copying again: the same ._ file is not a loss", c.Sonuc.EkKayip.Count == 0 && c.Sonuc.Ayni == 1);
        T("no temporary files are left", Directory.GetFiles(target).Length == 2);
    }

    static void VerifiedCopy(string dir)
    {
        ClearRecords();
        string source = Path.Combine(work, "source.bin");
        File.WriteAllBytes(source, Series(300000, 5));
        foreach (bool broken in new[] { false, true })
        {
            var k = new FakeDisk(Pages.Load(Path.Combine(dir, "gunluk.img")));
            var y = Open(k);
            var c = new MacaKopyalayici(y, No, null, true);
            if (broken) k.CorruptWrites = 1;
            c.Kopyala(new[] { source }, 2);
            y.Kapat();
            var o = Volume(new FakeDisk(k.Media)).Ara(2, "source.bin");
            T(broken ? "a wrong bit is found and the file is not added" : "a good copy to the Mac disk is verified",
                broken ? c.Sonuc.Hatalar.Count == 1 && c.Sonuc.Dogrulanan == 0 && o == null : c.Sonuc.Dogrulanan == 1 && o != null);
            k.Media.Save(Path.Combine(work, "verified" + broken + ".sparse"));
        }
        ClearRecords();
    }

    /// <summary>Sleep commits what is finished and closes writing: the summary must count exactly that.</summary>
    static void ClosedDuringCopy(string dir)
    {
        ClearRecords();
        var files = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            files.Add(Path.Combine(work, "part" + i + ".bin"));
            File.WriteAllBytes(files[i], Series(200000, i + 2));
        }
        foreach (bool commit in new[] { true, false })
        {
            var k = new FakeDisk(Pages.Load(Path.Combine(dir, "gunluk.img")));
            var y = Open(k);
            var c = new MacaKopyalayici(y, No, x => { if (x.EndsWith("part2.bin") && !y.Kapali) { if (commit) y.Bitir(); y.Kapat(); } });
            string e = Error(() => c.Kopyala(files, 2));
            var v = Volume(new FakeDisk(k.Media));
            int found = Enumerable.Range(0, 4).Count(i => v.Ara(2, "part" + i + ".bin") != null);
            T("closed during a copy" + (commit ? "" : " without a commit") + ": the summary counts what is on the disk",
                e != null && found == (commit ? 2 : 0) && c.Sonuc.Dosya == found);
        }
        ClearRecords();
    }

    static void PulledDuringCopy(string dir)
    {
        ClearRecords();
        var files = Enumerable.Range(0, 4).Select(i => Path.Combine(work, "part" + i + ".bin")).ToList();
        var k = new FakeDisk(Pages.Load(Path.Combine(dir, "gunluk.img")));
        var y = Open(k);
        MacaKopyalayici c = null;
        long counted = 0;                       // the first two files are counted, but not on the disk yet
        c = new MacaKopyalayici(y, No, x =>
        {
            if (x.EndsWith("part2.bin") && k.FailAt == int.MaxValue) { counted = c.Sonuc.Dosya; k.FailAt = k.Events + 1; }
        });
        string e = Error(() => c.Kopyala(files, 2));
        var v = Volume(new FakeDisk(k.Media));
        int found = files.Count(f => v.Ara(2, Path.GetFileName(f)) != null);
        T("the cable is pulled during a copy: the summary counts what is on the disk (" + c.Sonuc.Dosya + "/" + found + ")",
            e != null && k.Dead && counted == 2 && c.Sonuc.Dosya == found && c.Sonuc.Bayt == found * 200000L);
        ClearRecords();
    }

    static void Packed(string dir)
    {
        var open = typeof(Birim).Assembly.GetType("MacWinDiskBridge.Lzfse").GetMethod("Ac");
        var files = Directory.GetFiles(dir, "*.lzfse");
        foreach (string f in files)
        {
            var raw = File.ReadAllBytes(Path.ChangeExtension(f, ".raw"));
            byte[] got = null;
            try { got = (byte[])open.Invoke(null, new object[] { File.ReadAllBytes(f), 0, raw.Length }); }
            catch (System.Reflection.TargetInvocationException e) { Console.WriteLine("      " + e.InnerException.Message); }
            T("packed by macOS: " + Path.GetFileName(f), got != null && got.SequenceEqual(raw));
        }
        T("there are packed files", files.Length > 0);
    }

    static string Json(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

    /// <summary>Changes copies of the images and saves the contents that macOS must find in them.</summary>
    static void WriteForMac(string dir)
    {
        int n = 0;
        foreach (string f in Directory.GetFiles(dir, "hfs*.img"))
        {
            string to = Path.Combine(work, Path.GetFileName(f)), name;
            File.Copy(f, to, true);
            var s = new SortedDictionary<string, string>(StringComparer.Ordinal);
            using (var k = new DosyaKaynagi(to))
            {
                var y = Open(k);
                var b = y.Birim;
                var r = new Random(3);
                uint c = y.KlasorAc(2, "Windows klasörü");
                for (int i = 0; i < 300; i++)
                {
                    var d = new byte[r.Next(9000)];
                    r.NextBytes(d);
                    Add(y, c, "dosya " + i + new string('ş', i % 50), d);
                }
                Add(y, c, "big", Series(6000000, 7));
                foreach (var x in b.Listele(b.Ara(2, "many").Cnid).Where((x, i) => i % 2 == 0).ToList()) y.Sil(x, No, () => { });
                uint bel = b.Ara(2, "Belgeler").Cnid;
                Add(y, bel, "empty", Series(12345, 3), true);
                y.Tasi(b.Ara(bel, "big.bin"), c, "moved.bin");
                y.YenidenAdlandir(b.Ara(2, "extras"), "renamed");
                y.Bitir();
                y.Kapat();
            }
            using (var k = new DosyaKaynagi(to))
            {
                var b = Volume(k);
                b.Denetle(No, x => { });
                name = b.Ad;
                Dump(b, 2, "", s);
            }
            File.WriteAllText(Path.ChangeExtension(to, ".json"), "{" + Json(name) + ": {" + string.Join(", ", s.Select(x =>
                Json(x.Key) + ": " + Json(x.Value.Replace("-", "").ToLowerInvariant().Replace("bag", "BAG")))) + "}}", new UTF8Encoding(false));
            T("written for macOS: " + Path.GetFileName(f), s.ContainsKey("/renamed") && s.ContainsKey("/Windows klasörü/moved.bin")
                && !s.ContainsKey("/Belgeler/big.bin") && s["/Belgeler/empty"].StartsWith("12345 "));
            n++;
        }
        T("there are HFS+ images", n > 0);
    }

    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Dil.Ingilizce = true;
        images = a[1];
        work = a[2];
        Directory.CreateDirectory(work);
        KurtarmaKaydi.Klasor = Path.Combine(work, "records");
        KurtarmaKaydi.EskiKlasor = Path.Combine(work, "records-old");
        Ayarlar.Klasor = Path.Combine(work, "settings");
        var tests = a[0] == "power" ? new Action[] { () => PowerAll(a[1], int.Parse(a[3])) }
            : a[0] == "packed" ? new Action[] { () => Packed(a[1]) }
            : a[0] == "write" ? new Action[] { () => WriteForMac(a[1]) }
            : new Action[] { SameDevice, () => Device(a[1]), () => UnevenPartition(a[1]), () => StaleCache(a[1]), () => Elsewhere(a[1]), () => Interrupted(a[1]), ReservedPorts, () => ManyDrives(a[1]), () => Explorer(a[1]),
                () => Refused(a[1]), () => Journal(a[1]), () => ForgedJournal(a[1]), () => BigJournal(a[1]), () => UnusableJournal(a[1]), () => TwoPartitions(a[1]),
                () => Extras(a[1]), () => ExistingExtras(a[1]), () => VerifiedCopy(a[1]), () => ClosedDuringCopy(a[1]), () => PulledDuringCopy(a[1]) };
        foreach (var t in tests)
            try { t(); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL  " + e); }
        Console.WriteLine(failed + " failures");
        return failed == 0 ? 0 : 1;
    }
}
