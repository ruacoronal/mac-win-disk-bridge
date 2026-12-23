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

    static List<Birim> Ac(Kaynak k, List<string> notlar, List<KilitliBirim> kilitli)
    {
        var apfsAc = typeof(Birim).Assembly.GetType("MacWinDiskBridge.ApfsKap").GetMethod("BirimleriAc");
        var s = new List<Birim>();
        foreach (var b in Bolum.Bul(k).Where(x => x.Okunabilir))
        {
            if (b.Tur != "APFS") { s.Add(new HfsPlus(k, b.Bas, b.Boyut)); continue; }
            try { s.AddRange((List<Birim>)apfsAc.Invoke(null, new object[] { k, b.Bas, b.Boyut, notlar, kilitli })); }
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
        foreach (var f in Directory.GetFiles(dizin, "*.img").Concat(Directory.GetFiles(dizin, "*.dmg")))
            using (var k = Imaj.Ac(f))
            {
                var beklenen = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(Path.ChangeExtension(f, ".json")));
                var kilitli = new List<KilitliBirim>();
                var birimler = Ac(k, new List<string>(), kilitli);
                var adlar = birimler.Select(x => x.Ad).ToList();
                hata += Kilitliler(Path.ChangeExtension(f, ".keys.json"), kilitli, birimler, adlar);
                foreach (var v in birimler.OfType<Apfs>().ToList())
                    foreach (var g in v.Goruntuler())
                    {
                        birimler.Add(v.GoruntuAc(g));
                        adlar.Add(v.Ad + "@" + g.Ad);
                    }
                var dmg = k as DmgKaynagi;
                if (dmg != null && dmg.Dogrula(CancellationToken.None, x => { }) != dmg.BolgeSayisi)
                {
                    hata++;
                    Console.WriteLine("FAIL  not every checksum was checked: " + f);
                }
                if (!new HashSet<string>(adlar).SetEquals(beklenen.Keys) || adlar.Count != beklenen.Count)
                {
                    hata++;
                    Console.WriteLine("FAIL  volumes: " + Path.GetFileName(f) + ": " + string.Join(" | ", adlar));
                    continue;
                }
                for (int no = 0; no < birimler.Count; no++)
                {
                    var b = birimler[no];
                    var s = new Dictionary<string, string>();
                    var bek = beklenen[adlar[no]];
                    Dok(b, Birim.Kok, "", s);
                    var fark = s.Except(bek).Concat(bek.Except(s)).ToList();
                    string denetim = "healthy";
                    try { b.Denetle(CancellationToken.None, x => { }); }
                    catch (DiskHatasi e) { denetim = e.Message; hata++; }
                    hata += fark.Count;
                    Console.WriteLine("{0}  {1} / {2}: {3} items, {4} differences, check: {5}", fark.Count == 0 ? "ok  " : "FAIL",
                        Path.GetFileName(f), adlar[no], s.Count, fark.Count, denetim);
                    foreach (var x in fark.Take(5)) Console.WriteLine("      " + x);
                }
            }
        return hata;
    }

    class Key { public string[] passwords = null; public string hint = null; }

    /// <summary>Opens the locked volumes: a wrong password must be refused, every right one must work.</summary>
    static int Kilitliler(string json, List<KilitliBirim> kilitli, List<Birim> birimler, List<string> adlar)
    {
        if (!File.Exists(json)) return kilitli.Count;
        int hata = 0;
        var anahtar = new JavaScriptSerializer().Deserialize<Dictionary<string, Key>>(File.ReadAllText(json));
        Action<string, bool> t = (ad, dogru) => { if (!dogru) hata++; Console.WriteLine((dogru ? "ok    " : "FAIL  ") + ad); };
        t("locked volumes are found", new HashSet<string>(kilitli.Select(x => x.Ad)).SetEquals(anahtar.Keys));
        foreach (var x in kilitli)
        {
            var a = anahtar[x.Ad];
            t(x.Ad + ": hint", x.Ipucu == a.hint);
            foreach (string yanlis in new[] { "", "wrong", a.passwords[0] + " ", a.passwords[0].ToLowerInvariant() })
                using (var p = new Parola(yanlis.ToCharArray())) t(x.Ad + ": wrong password is refused", x.Ac(p, CancellationToken.None) == null);
            var l = a.passwords.ToList();
            l.Add(a.passwords[0].Normalize(NormalizationForm.FormD));
            l.Add(a.passwords.Last().Replace("-", "").ToLowerInvariant());      // recovery key typed without dashes
            Birim son = null;
            foreach (string dogru in l)
                using (var p = new Parola(dogru.ToCharArray()))
                {
                    son = x.Ac(p, CancellationToken.None);
                    t(x.Ad + ": right password opens", son != null && son.Listele(Birim.Kok).Count == 2);
                }
            birimler.Add(son);
            adlar.Add(x.Ad);
            using (var p = new Parola(l[0].ToCharArray()))
            {
                var kapali = (Apfs)x.Ac(p, CancellationToken.None);
                kapali.Dispose();
                try { Dok(kapali, Birim.Kok, "", new Dictionary<string, string>()); t(x.Ad + ": closed volume keeps no key", false); }
                catch (DiskHatasi) { t(x.Ad + ": closed volume keeps no key", true); }
            }
        }
        return hata;
    }

    static int Bozuk(string imaj, int adet)
    {
        var ham = File.ReadAllBytes(imaj);
        bool apfs = Encoding.ASCII.GetString(ham, 32, 4) == "NXSB";
        var dolu = Enumerable.Range(0, ham.Length / Blok).Where(i => new ArraySegment<byte>(ham, i * Blok, Blok).Any(x => x != 0)).ToArray();
        // Object headers carry a type number; these blocks are metadata, the rest is mostly file data.
        var meta = dolu.Where(i => { uint t = BitConverter.ToUInt32(ham, i * Blok + 24); return t != 0 && (t & 0x3FFFFFF0) == 0; }).ToArray();
        string f = imaj + ".damaged";
        int cokme = 0, acilmayan = 0;
        double enUzun = 0;
        string json = Path.ChangeExtension(imaj, ".keys.json");
        var anahtar = File.Exists(json) ? new JavaScriptSerializer().Deserialize<Dictionary<string, Key>>(File.ReadAllText(json)) : null;
        bool dmg = imaj.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase);
        for (int t = 0; t < adet; t++)
        {
            var r = new Random(t);
            var d = (byte[])ham.Clone();
            var hedef = apfs && t % 2 == 0 ? meta : dolu;
            for (int i = r.Next(1, 6); i > 0; i--)
            {
                int bas = hedef[r.Next(hedef.Length)] * Blok;
                if (dmg && t % 2 == 0)                              // the table and the trailer are at the end
                {
                    d[d.Length - 1 - r.Next(r.Next(2) == 0 ? 512 : Math.Min(d.Length, 20000))] = (byte)r.Next(256);
                    continue;
                }
                d[bas + (r.Next(2) == 0 ? r.Next(200) : r.Next(Blok))] = (byte)r.Next(256);
                if (apfs && t % 4 == 0) Sagla(d, bas);              // valid checksum over wrong contents
            }
            File.WriteAllBytes(f, d);
            var sure = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (var k = Imaj.Ac(f))
                {
                    var kilitli = new List<KilitliBirim>();
                    var l = Ac(k, new List<string>(), kilitli);
                    if (anahtar != null)
                        foreach (var x in kilitli.Where(x => anahtar.ContainsKey(x.Ad)))
                            using (var p = new Parola(anahtar[x.Ad].passwords[0].ToCharArray()))
                                try
                                {
                                    var b = x.Ac(p, CancellationToken.None);
                                    if (b != null) l.Add(b);
                                }
                                catch (DiskHatasi) { }
                    foreach (var v in l.OfType<Apfs>().ToList())
                        try { foreach (var g in v.Goruntuler().Take(4)) l.Add(v.GoruntuAc(g)); }
                        catch (DiskHatasi) { }
                    if (k is DmgKaynagi)
                        try { ((DmgKaynagi)k).Dogrula(CancellationToken.None, x => { }); }
                        catch (DiskHatasi) { }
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
            enUzun = Math.Max(enUzun, sure.Elapsed.TotalSeconds);
            if (sure.Elapsed.TotalSeconds > 20) Console.WriteLine("      image {0} took {1:0} s", t, sure.Elapsed.TotalSeconds);
        }
        File.Delete(f);
        long bellek = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 >> 20;
        if (enUzun > 60 || bellek > 1500) { cokme++; Console.WriteLine("FAIL  too slow or too much memory"); }
        Console.WriteLine("{0}  {1} damaged images: {2} crashes, {3} refused, slowest {4:0.0} s, {5} MB at most", cokme == 0 ? "ok  " : "FAIL", adet, cokme,
            acilmayan, enUzun, bellek);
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
