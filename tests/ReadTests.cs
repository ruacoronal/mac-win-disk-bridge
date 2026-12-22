// Compares what the program reads with the contents the image generators put in.
//   ReadTests.exe read <folder with .img + .json>
//   ReadTests.exe damaged <image> <count>      randomly damaged copies must never crash the reader
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using MacWinDiskBridge;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static class ReadTests
{
    const int Blok = 4096;

    static string Ozet(byte[] b)
    {
        using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
    }

    static List<Birim> Ac(Kaynak k, List<string> notlar)
    {
        var apfsAc = typeof(Birim).Assembly.GetType("MacWinDiskBridge.ApfsKap").GetMethod("BirimleriAc");
        var s = new List<Birim>();
        foreach (var b in Bolum.Bul(k).Where(x => x.Okunabilir))
        {
            if (b.Tur != "APFS") { s.Add(new HfsPlus(k, b.Bas, b.Boyut)); continue; }
            try { s.AddRange((List<Birim>)apfsAc.Invoke(null, new object[] { k, b.Bas, b.Boyut, notlar })); }
            catch (TargetInvocationException e) { throw e.InnerException; }
        }
        return s;
    }

    static byte[] Oku(Birim b, Oge o, long bas, long boy)
    {
        var m = new MemoryStream();
        foreach (var x in b.Icerik(o, bas, boy)) m.Write(x, 0, x.Length);
        return m.ToArray();
    }

    static void Dok(Birim b, uint klasor, string yol, IDictionary<string, string> s, int kat = 0)
    {
        if (kat > 60) return;                                       // a damaged image may contain a loop
        foreach (var o in b.Listele(klasor))
        {
            string p = yol + "/" + o.Ad;
            if (o.Ad.StartsWith(".journal", StringComparison.Ordinal)) continue;
            if (o.Klasor)
            {
                s[p + "/"] = "";
                try { Dok(b, o.Cnid, p, s, kat + 1); }
                catch (DiskHatasi) { s[p + "/"] = "HATA"; }
                continue;
            }
            if (o.Sembolik) { s[p] = "BAG"; continue; }
            if (o.Boyut > 64 << 20) { s[p] = "HATA"; continue; }    // absurd size in a damaged record
            try
            {
                var t = Oku(b, o, 0, o.Boyut);
                s[p] = t.Length != o.Boyut ? "wrong length" : t.Length + " " + Ozet(t);
                if (o.Boyut > 100 && !Oku(b, o, o.Boyut / 3, 50).SequenceEqual(t.Skip((int)(o.Boyut / 3)).Take(50)))
                    s[p] = "partial read differs";
            }
            catch (DiskHatasi) { s[p] = "HATA"; }
        }
    }

    static int Karsilastir(string dizin)
    {
        int hata = 0;
        foreach (var f in Directory.GetFiles(dizin, "*.img"))
            using (var k = new DosyaKaynagi(f))
            {
                var beklenen = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(Path.ChangeExtension(f, ".json")));
                var birimler = Ac(k, new List<string>());
                if (!birimler.Select(x => x.Ad).SequenceEqual(beklenen.Keys))
                {
                    hata++;
                    Console.WriteLine("FAIL  volumes: " + string.Join(" | ", birimler.Select(x => x.Ad)));
                    continue;
                }
                foreach (var b in birimler)
                {
                    var s = new Dictionary<string, string>();
                    var bek = beklenen[b.Ad];
                    Dok(b, Birim.Kok, "", s);
                    var fark = s.Except(bek).Concat(bek.Except(s)).ToList();
                    string denetim = "healthy";
                    try { b.Denetle(CancellationToken.None, x => { }); }
                    catch (DiskHatasi e) { denetim = e.Message; hata++; }
                    hata += fark.Count;
                    Console.WriteLine("{0}  {1} / {2}: {3} items, {4} differences, check: {5}", fark.Count == 0 ? "ok  " : "FAIL",
                        Path.GetFileName(f), b.Ad, s.Count, fark.Count, denetim);
                    foreach (var x in fark.Take(5)) Console.WriteLine("      " + x);
                }
            }
        return hata;
    }

    static int Bozuk(string imaj, int adet)
    {
        var ham = File.ReadAllBytes(imaj);
        bool apfs = Encoding.ASCII.GetString(ham, 32, 4) == "NXSB";
        var dolu = Enumerable.Range(0, ham.Length / Blok).Where(i => ham.Skip(i * Blok).Take(Blok).Any(x => x != 0)).ToArray();
        // Object headers carry a type number; these blocks are metadata, the rest is mostly file data.
        var meta = dolu.Where(i => { uint t = BitConverter.ToUInt32(ham, i * Blok + 24); return t != 0 && (t & 0x3FFFFFF0) == 0; }).ToArray();
        string f = imaj + ".damaged";
        int cokme = 0, acilmayan = 0;
        for (int t = 0; t < adet; t++)
        {
            var r = new Random(t);
            var d = (byte[])ham.Clone();
            var hedef = apfs && t % 2 == 0 ? meta : dolu;
            for (int i = r.Next(1, 6); i > 0; i--)
            {
                int bas = hedef[r.Next(hedef.Length)] * Blok;
                d[bas + (r.Next(2) == 0 ? r.Next(200) : r.Next(Blok))] = (byte)r.Next(256);
                if (apfs && t % 4 == 0) Sagla(d, bas);              // valid checksum over wrong contents
            }
            File.WriteAllBytes(f, d);
            try
            {
                using (var k = new DosyaKaynagi(f))
                {
                    var l = Ac(k, new List<string>());
                    if (l.Count == 0) acilmayan++;
                    foreach (var b in l)
                        try
                        {
                            Dok(b, Birim.Kok, "", new Dictionary<string, string>());
                            b.Denetle(CancellationToken.None, x => { });
                        }
                        catch (DiskHatasi) { }
                }
            }
            catch (DiskHatasi) { acilmayan++; }
            catch (Exception e) { if (cokme++ < 5) Console.WriteLine("FAIL  image " + t + ": " + e); }
        }
        File.Delete(f);
        Console.WriteLine("{0}  {1} damaged images: {2} crashes, {3} refused", cokme == 0 ? "ok  " : "FAIL", adet, cokme, acilmayan);
        return cokme;
    }

    /// <summary>APFS object checksum (Fletcher-64).</summary>
    static void Sagla(byte[] b, int bas)
    {
        ulong m = 0xFFFFFFFF, x = 0, y = 0;
        for (int i = 8; i < Blok; i += 4) { x = (x + BitConverter.ToUInt32(b, bas + i)) % m; y = (y + x) % m; }
        ulong c1 = m - (x + y) % m, c2 = m - (x + c1) % m;
        BitConverter.GetBytes(c2 << 32 | c1).CopyTo(b, bas);
    }

    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        return a[0] == "damaged" ? Bozuk(a[1], int.Parse(a[2])) : Karsilastir(a[1]);
    }
}
