// Decoders and ciphers on their own: published test vectors, samples from other encoders, and damaged data.
//   FormatTests.exe <folder from format_make.py> <damaged copies per sample>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using MacWinDiskBridge;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static class FormatTests
{
    static int failed;

    static void T(string name, bool ok)
    {
        if (!ok) failed++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
    }

    static object Call(string type, string method, params object[] a)
    {
        var m = typeof(Birim).Assembly.GetType("MacWinDiskBridge." + type).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .First(x => x.Name == method && x.GetParameters().Length == a.Length);
        try { return m.Invoke(null, a); }
        catch (TargetInvocationException e) { throw e.InnerException; }
    }

    static byte[] H(string s)
    {
        s = s.Replace(" ", "");
        return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray();
    }

    static byte[] Rep(byte b, int n) { return Enumerable.Repeat(b, n).ToArray(); }

    static byte[] Decode(string file, byte[] d, int size)
    {
        switch (Path.GetExtension(file))
        {
            case ".zlib": return (byte[])Call("Acici", "Zlib", d, size);
            case ".adc": return (byte[])Call("Acici", "Adc", d, size);
            case ".bz2": return (byte[])Call("Bzip2", "Ac", d, size);
            case ".xz": return (byte[])Call("Xz", "Ac", d, size);
            default: return (byte[])Call("Lzfse", "Ac", d, 0, size);
        }
    }

    static byte[] Xts(byte[] key, ulong sector, byte[] data)
    {
        var x = Activator.CreateInstance(typeof(Birim).Assembly.GetType("MacWinDiskBridge.XtsAnahtar"), new object[] { key });
        var b = (byte[])data.Clone();
        x.GetType().GetMethod("Ac").Invoke(x, new object[] { b, sector });
        return b;
    }

    static void Vectors()
    {
        var no = CancellationToken.None;
        // RFC 7914 section 11 and the widely published 4096-round vector
        T("PBKDF2-HMAC-SHA256, 1 round", ((byte[])Call("Sifre", "Pbkdf2", Encoding.ASCII.GetBytes("passwd"), Encoding.ASCII.GetBytes("salt"), 1L, no))
            .SequenceEqual(H("55ac046e56e3089fec1691c22544b605f94185216dde0465e68b9d57c20dacbc")));
        T("PBKDF2-HMAC-SHA256, 4096 rounds", ((byte[])Call("Sifre", "Pbkdf2", Encoding.ASCII.GetBytes("password"), Encoding.ASCII.GetBytes("salt"), 4096L, no))
            .SequenceEqual(H("c5e478d59288c841aa530db6845c4c8d962893a001ce4e11a4963873aa98134a")));
        // RFC 3394 sections 4.1 and 4.6
        var kek = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var data = H("00112233445566778899aabbccddeeff000102030405060708090a0b0c0d0e0f");
        var w = H("28c9f404c4b810f4cbccb35cfb87f8263f5786e2d80ed326cbc7f0e71a99f43bfb988b9b7a02dd21");
        T("AES key unwrap, 128-bit", ((byte[])Call("Sifre", "AnahtarAc", kek.Take(16).ToArray(), H("1fa68b0a8112b447aef34bd8fb5a7b829d3e862371d2cfe5")))
            .SequenceEqual(data.Take(16)));
        T("AES key unwrap, 256-bit", ((byte[])Call("Sifre", "AnahtarAc", kek, w)).SequenceEqual(data));
        w[20] ^= 1;
        T("AES key unwrap refuses a changed key", Call("Sifre", "AnahtarAc", kek, w) == null);
        // IEEE 1619 vectors 1 and 2 are 32 bytes long; the program always decrypts whole 512-byte sectors,
        // and in XTS the first blocks do not depend on the later ones.
        Func<byte[], byte[], ulong, byte[]> first = (key, c, n) => Xts(key, n, c.Concat(new byte[480]).ToArray()).Take(32).ToArray();
        T("AES-XTS, vector 1", first(new byte[32], H("917cf69ebd68b2ec9b9fe9a3eadda692cd43d2f59598ed858c02c2652fbf922e"), 0).SequenceEqual(new byte[32]));
        T("AES-XTS, vector 2", first(Rep(0x11, 16).Concat(Rep(0x22, 16)).ToArray(),
            H("c454185e6a16936e39334038acef838bfb186fff7480adc4289382ecd6d394f0"), 0x3333333333).SequenceEqual(Rep(0x44, 32)));
        T("CRC-32", (uint)Call("Crc", "C32", 0u, Encoding.ASCII.GetBytes("123456789"), 0, 9) == 0xCBF43926);
        T("CRC-64", (ulong)Call("Crc", "C64", Encoding.ASCII.GetBytes("123456789"), 0, 9) == 0x995DC9BBDF1939FA);
    }

    static uint Fletcher(byte[] b, out uint high)
    {
        ulong m = 0xFFFFFFFF, x = 0, y = 0;
        for (int i = 8; i < b.Length; i += 4) { x = (x + BitConverter.ToUInt32(b, i)) % m; y = (y + x) % m; }
        ulong c1 = m - (x + y) % m, c2 = m - (x + c1) % m;
        high = (uint)c2;
        return (uint)c1;
    }

    static byte[] Tlv(int tag, params byte[][] parts)
    {
        var body = parts.SelectMany(x => x).ToArray();
        return new[] { (byte)tag, (byte)0x81, (byte)body.Length }.Concat(body).ToArray();
    }

    /// <summary>Calls the parser with damaged copies; only DiskHatasi is allowed, quickly and without much memory.</summary>
    static void Damage(string name, byte[] good, int rounds, Action<byte[]> parse)
    {
        int crash = 0, refused = 0;
        double slowest = 0;
        for (int t = 0; t < rounds; t++)
        {
            var r = new Random(t * 31 + name.Length);
            var b = (byte[])good.Clone();
            for (int i = r.Next(1, 5); i > 0; i--) b[r.Next(3) == 0 ? r.Next(Math.Min(80, b.Length)) : r.Next(4) == 0 ? b.Length - 1 - r.Next(Math.Min(40, b.Length)) : r.Next(b.Length)]
                = (byte)(r.Next(4) == 0 ? 255 : r.Next(256));
            if (r.Next(8) == 0) Array.Resize(ref b, r.Next(b.Length + 1));
            var w = Stopwatch.StartNew();
            try { parse(b); }
            catch (DiskHatasi) { refused++; }
            catch (Exception e) { if (crash++ < 3) Console.WriteLine("      " + name + " " + t + ": " + (e.InnerException ?? e)); }
            slowest = Math.Max(slowest, w.Elapsed.TotalSeconds);
        }
        T(string.Format("{0}: {1} damaged copies, {2} refused, {3} crashes, slowest {4:0.00} s", name, rounds, refused, crash, slowest), crash == 0 && slowest < 2);
    }

    static object New(string type, params object[] a)
    {
        try { return Activator.CreateInstance(typeof(Birim).Assembly.GetType("MacWinDiskBridge." + type), a); }
        catch (TargetInvocationException e) { throw e.InnerException; }
    }

    /// <summary>The records inside an encrypted key bag cannot be damaged from outside, so their parsers are called directly.</summary>
    static void Keys(int rounds)
    {
        var blob = Tlv(0x30, Tlv(0x80, new byte[1]), Tlv(0x81, new byte[32]), Tlv(0x82, new byte[8]), Tlv(0xA3, Tlv(0x80, new byte[1]),
            Tlv(0x81, new byte[16]), Tlv(0x82, new byte[8]), Tlv(0x83, new byte[40]), Tlv(0x84, new byte[] { 1, 0, 0 }), Tlv(0x85, new byte[16])));
        New("SariliAnahtar", blob);
        Damage("key record", blob, rounds * 100, b => New("SariliAnahtar", b));
        var bag = new byte[4096];
        BitConverter.GetBytes(0x6B657973).CopyTo(bag, 24);
        bag[32] = 2;
        bag[34] = 3;
        for (int i = 0, o = 48; i < 3; i++, o += 24 + blob.Length + 15 & ~15)
        {
            bag[o + 16] = 2;
            bag[o + 18] = (byte)blob.Length;
            blob.CopyTo(bag, o + 24);
        }
        Action<byte[]> parse = b =>
        {
            if (b.Length < 512) b = new byte[512];
            Array.Resize(ref b, b.Length & ~511);
            uint high;
            BitConverter.GetBytes(Fletcher(b, out high)).CopyTo(b, 0);
            BitConverter.GetBytes(high).CopyTo(b, 4);
            New("AnahtarDemeti", b, 0UL, new byte[16], 0x6B657973u);
        };
        parse((byte[])bag.Clone());
        Damage("key bag with a valid checksum", bag, rounds * 100, parse);
    }

    static void Info(string folder, int rounds)
    {
        Dil.Ingilizce = true;
        foreach (var f in Directory.GetFiles(folder).Where(x => !x.EndsWith(".txt")))
        {
            Func<byte[], string> read = b =>
            {
                if (f.EndsWith(".plist")) return b.Length < 8 ? "" : (string)Call("IkiliPlist", "Metin", b);
                Func<long, int, byte[]> part = (o, n) =>
                {
                    if (o < 0 || n < 0) throw new ArgumentOutOfRangeException();
                    return b.Skip((int)Math.Min(o, b.Length)).Take(n).ToArray();
                };
                return (string)Call("MedyaBilgisi", "Al", part, (long)b.Length);
            };
            string want = File.ReadAllText(f + ".txt"), got;
            var file = File.ReadAllBytes(f);
            AppDomain.MonitoringIsEnabled = true;
            long used = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
            try { got = read(file); }
            catch (DiskHatasi) { got = "-"; }                       // refused, not crashed
            catch (Exception e) { got = "crash: " + (e.InnerException ?? e).Message; }
            used = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - used;
            if (used > 50 << 20) T("info: " + Path.GetFileName(f) + " used " + (used >> 20) + " MB", false);
            got = got ?? "-";
            T("info: " + Path.GetFileName(f), want == "*" ? got.Length < 200000 : got == want);
            if (want != "*" && got != want) Console.WriteLine("      " + got);
            var d = File.ReadAllBytes(f);
            Damage("info: " + Path.GetFileName(f), d, d.Length > 100000 ? rounds : rounds * 30, b => read(b));
        }
    }

    static int Main(string[] a)
    {
        Ayarlar.Klasor = Path.Combine(Path.GetFullPath(a[0]), "settings");
        Console.OutputEncoding = new UTF8Encoding(false);
        Vectors();
        Keys(int.Parse(a[1]));
        Info(Path.Combine(a[0], "info"), int.Parse(a[1]));
        int before = failed, rounds = int.Parse(a[1]), refused = 0, same = 0, wrong = 0, crash = 0;
        var watch = Stopwatch.StartNew();
        double slowest = 0;
        foreach (var f in Directory.GetFiles(a[0]).Where(x => !x.EndsWith(".raw")).OrderBy(x => x, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(f);
            string raw = f.EndsWith(".lzfse") ? f + ".raw" : Path.Combine(a[0], name.Split('.')[0] + ".raw");
            byte[] d = File.ReadAllBytes(f), r = File.ReadAllBytes(raw);
            bool ok = false;
            try { ok = Decode(f, d, r.Length).SequenceEqual(r); }
            catch (DiskHatasi) { }
            if (!ok) T(name, false);
            foreach (int size in new[] { r.Length - 1, r.Length + 1 })
                if (size > 0)
                    try { Decode(f, d, size); if (!f.EndsWith(".adc") && !f.EndsWith(".xz") && !f.EndsWith(".bz2")) T(name + ": wrong size " + size, false); }
                    catch (DiskHatasi) { }
            bool checksum = !f.EndsWith(".adc") && !f.EndsWith(".lzfse") && !f.EndsWith(".odd2.xz");
            for (int t = 0; t < rounds; t++)
            {
                var x = new Random(t * 7919 + name.Length);
                var b = (byte[])d.Clone();
                for (int i = x.Next(1, 4); i > 0; i--) b[x.Next(4) == 0 ? x.Next(Math.Min(64, b.Length)) : x.Next(b.Length)] = (byte)x.Next(256);
                if (x.Next(8) == 0) Array.Resize(ref b, x.Next(b.Length + 1));
                double once = watch.Elapsed.TotalSeconds;
                try
                {
                    bool eq = Decode(f, b, r.Length).SequenceEqual(r);
                    if (eq) same++; else if (checksum) wrong++;
                }
                catch (DiskHatasi) { refused++; }
                catch (Exception e) { if (crash++ < 5) Console.WriteLine("      " + name + " " + t + ": " + e); }
                slowest = Math.Max(slowest, watch.Elapsed.TotalSeconds - once);
            }
        }
        T("samples decode to the original content", failed == before);
        T(string.Format("damaged samples: {0} refused, {1} harmless, {2} wrong data accepted, {3} crashes, slowest {4:0.00} s",
            refused, same, wrong, crash, slowest), wrong == 0 && crash == 0 && slowest < 5);
        Console.WriteLine(failed + " failures");
        return failed == 0 ? 0 : 1;
    }
}
