using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using MacWinDiskBridge;
[assembly: TargetFramework(".NETFramework,Version=v4.8")]
class Kopan : DosyaKaynagi {
    public int Kalan = int.MaxValue; public int Sayac; public bool Yarim;
    public Kopan(string y) : base(y) { }
    protected override void HamYaz(long k, byte[] b, int n) {
        Sayac++;
        if (Kalan <= 0) throw new DiskAyrildiHatasi();
        if (--Kalan == 0) { if (Yarim) base.HamYaz(k, b, n / 1024 * 512); throw new DiskAyrildiHatasi(); }
        base.HamYaz(k, b, n);
    }
}
static class P {
    static string H(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLower(); }
    static HfsYazici Ac(Kaynak k) { var b = Bolum.Bul(k).First(x => x.Okunabilir); KurtarmaKaydi.Tamamla(k, b.Bas, b.Boyut); return HfsYazici.Ac(new HfsPlus(k, b.Bas, b.Boyut), CancellationToken.None, x => { }); }
    static void Dok(HfsPlus b, uint c, string y, SortedDictionary<string, string> s) {
        foreach (var o in b.Listele(c)) {
            string p = y + "/" + o.Ad;
            if (o.Klasor) { s[p + "/"] = ""; Dok(b, o.Cnid, p, s); continue; }
            var m = new MemoryStream(); foreach (var x in b.Icerik(o)) m.Write(x, 0, x.Length);
            s[p] = m.Length + " " + H(m.ToArray());
        }
    }
    static SortedDictionary<string, string> Oku(string f) {
        using (var k = new DosyaKaynagi(f)) { var bl = Bolum.Bul(k).First(x => x.Okunabilir); var s = new SortedDictionary<string, string>(StringComparer.Ordinal); Dok(new HfsPlus(k, bl.Bas, bl.Boyut), 2, "", s); return s; }
    }
    static readonly string[] Kokler = { "Şarkı", "belge", "Résumé", "ÇIĞ", "İstanbul", "ılık", "Привет", "日本語", "한국어", "😀 gülen", "Æsir", "Ωmega", "rapor.final", "zz", "AA", "a b c" };
    static string Ad(Random r) { return Kokler[r.Next(Kokler.Length)] + (r.Next(3) == 0 ? new string((char)('a' + r.Next(26)), r.Next(1, 160)) : "") + " " + r.Next(100000) + (r.Next(2) == 0 ? ".txt" : ".DAT"); }

    // Rastgele işlemler; beklenen durum ayrı bir sözlükte tutulur.
    static int Rastgele(string kaynakImg, string f, int tohum, int adim) {
        File.Copy(kaynakImg, f, true);
        var bek = Oku(f); var r = new Random(tohum); int eklenen = 0, silinen = 0, adlanan = 0, ret = 0, degisen = 0, tasinan = 0;
        for (int oturum = 0; oturum < 3; oturum++)
            using (var k = new DosyaKaynagi(f)) {
                var y = Ac(k); var b = y.Birim;
                for (int i = 0; i < adim; i++) {
                    var klasorler = bek.Keys.Where(x => x.EndsWith("/")).Select(x => x.TrimEnd('/')).ToList(); klasorler.Add("");
                    string kl = klasorler[r.Next(klasorler.Count)]; uint c = 2;
                    foreach (var p in kl.Split('/').Skip(1)) c = b.Listele(c).First(x => x.Ad == p && x.Klasor).Cnid;
                    int z = r.Next(100);
                    try {
                        if (z < 50) {
                            int boy = r.Next(4) == 0 ? r.Next(0, 600000) : r.Next(0, 9000); var d = new byte[boy]; r.NextBytes(d); string ad = Ad(r);
                            y.DosyaEkle(c, ad, new MemoryStream(d), boy, DateTime.UtcNow, DateTime.UtcNow, CancellationToken.None, n => { });
                            bek[kl + "/" + ad.Normalize()] = boy + " " + H(d); eklenen++;
                        } else if (z < 62) { string ad = Ad(r); y.KlasorAc(c, ad); bek[kl + "/" + ad.Normalize() + "/"] = ""; eklenen++; }
                        else {
                            var l = b.Listele(c); if (l.Count == 0) continue; var o = l[r.Next(l.Count)]; string p = kl + "/" + o.Ad;
                            if (z < 70 && !o.Klasor) {      // icerigini degistir
                                var d = new byte[r.Next(0, 90000)]; r.NextBytes(d);
                                y.DosyaYaz(c, o.Ad, new MemoryStream(d), d.Length, DateTime.UtcNow, DateTime.UtcNow, true, CancellationToken.None, n => { });
                                bek[p] = d.Length + " " + H(d); degisen++;
                            } else if (z < 74) {            // baska klasore tasi
                                string hk = klasorler[r.Next(klasorler.Count)]; uint hc = 2; foreach (var q0 in hk.Split('/').Skip(1)) hc = b.Listele(hc).First(x => x.Ad == q0 && x.Klasor).Cnid;
                                string ad = Ad(r); y.Tasi(o, hc, ad); string q = hk + "/" + ad.Normalize();
                                if (o.Klasor) foreach (var x in bek.Keys.Where(x => x.StartsWith(p + "/", StringComparison.Ordinal)).ToList()) { var v = bek[x]; bek.Remove(x); bek[q + x.Substring(p.Length)] = v; }
                                else { var v = bek[p]; bek.Remove(p); bek[q] = v; } tasinan++;
                            } else if (z < 78) {
                                string ad = r.Next(3) == 0 ? o.Ad.ToUpperInvariant() : Ad(r); y.YenidenAdlandir(o, ad); string q = kl + "/" + ad.Normalize();
                                if (o.Klasor) foreach (var x in bek.Keys.Where(x => x.StartsWith(p + "/", StringComparison.Ordinal)).ToList()) { var v = bek[x]; bek.Remove(x); bek[q + x.Substring(p.Length)] = v; }
                                else { var v = bek[p]; bek.Remove(p); bek[q] = v; } adlanan++;
                            } else {
                                if (o.Klasor && kl == "" && r.Next(6) != 0) continue;
                                y.SilmeyiDenetle(o, CancellationToken.None); y.Sil(o, CancellationToken.None, () => { });
                                if (o.Klasor) foreach (var x in bek.Keys.Where(x => x.StartsWith(p + "/", StringComparison.Ordinal)).ToList()) bek.Remove(x); else bek.Remove(p); silinen++;
                            }
                        }
                    } catch (YazmaDurduHatasi) { throw; } catch (DiskHatasi e) { ret++; if (Environment.GetEnvironmentVariable("AYRINTI") != null) Console.WriteLine(e.Message); }
                    if (r.Next(12) == 0) y.Bitir();
                }
                y.Bitir(); y.Kapat();
            }
        var son = Oku(f); bool ayni = son.SequenceEqual(bek);
        Console.WriteLine("{0} tohum {1}: +{2} -{3} ad {4} red {5} degisen {7} tasinan {8} -> {6}", Path.GetFileName(kaynakImg), tohum, eklenen, silinen, adlanan, ret, ayni ? "icerik AYNI" : "ICERIK FARKLI", degisen, tasinan);
        if (!ayni) foreach (var x in son.Except(bek).Concat(bek.Except(son)).Take(6)) Console.WriteLine("   " + x);
        return ayni ? 0 : 1;
    }
    static void Is(HfsYazici y, int n) {
        var r = new Random(n); var b = y.Birim; uint c = y.KlasorAc(2, "Yeni klasör");
        for (int i = 0; i < 25; i++) { var d = new byte[r.Next(60000)]; r.NextBytes(d); y.DosyaEkle(c, "dosya " + i, new MemoryStream(d), d.Length, DateTime.UtcNow, DateTime.UtcNow, CancellationToken.None, x => { }); }
        var o = b.Listele(2).First(x => x.Ad == "Çok Dosya"); foreach (var x in b.Listele(o.Cnid).Take(60)) y.Sil(x, CancellationToken.None, () => { });
        y.YenidenAdlandir(b.Listele(2).First(x => x.Ad == "Belgeler"), "Arşiv");
        var bk = b.Ara(2, "Arşiv").Cnid; var yd = new byte[50000]; y.DosyaYaz(bk, "büyük.bin", new MemoryStream(yd), yd.Length, DateTime.UtcNow, DateTime.UtcNow, true, CancellationToken.None, x => { });
        y.Tasi(b.Ara(bk, "delik.bin"), c, "taşınan.bin");
        y.Bitir();
    }
    // Her yazma adımında "kablo çek"; sonra yeniden aç ve sonucu incele.
    static int Kesinti(string img, string dizin) {
        string f = Path.Combine(dizin, "kes.img"); File.Copy(img, f, true); var once = Oku(f); int toplam;
        using (var k = new Kopan(f)) { var y = Ac(k); Is(y, 1); toplam = k.Sayac; } var sonra = Oku(f);
        int geri = 0, ileri = 0, hata = 0, ikinci = 0;
        for (int i = 1; i <= toplam; i++) for (int ya = 0; ya < 2; ya++) {
            File.Copy(img, f, true); bool koptu = false;
            using (var k = new Kopan(f)) { var y = Ac(k); k.Kalan = i; k.Yarim = ya == 1; try { Is(y, 1); } catch (DiskHatasi) { koptu = true; } }
            if (!koptu) { hata++; Console.WriteLine("kopmadi " + i); }
            if (i % 2 == 0) using (var k = new Kopan(f)) { k.Kalan = 1 + i / 2 % 12; k.Yarim = ya == 0; try { Ac(k).Kapat(); } catch (DiskHatasi) { ikinci++; } }
            using (var k = new DosyaKaynagi(f)) { try { Ac(k).Kapat(); } catch (Exception e) { hata++; Console.WriteLine("acilmadi " + i + ": " + e.Message); continue; } }
            var s = Oku(f); if (s.SequenceEqual(once)) geri++; else if (s.SequenceEqual(sonra)) ileri++; else { hata++; Console.WriteLine("ARA DURUM " + i); }
            File.Copy(f, Path.Combine(dizin, "kes_" + i + "_" + ya + ".img"), true);
        }
        Console.WriteLine("kesinti {0}: {1} nokta x2, eski durum {2}, tamamlanan {3}, HATA {4}, artik kayit {5}, kurtarmada ikinci kesinti {6}", Path.GetFileName(img), toplam, geri, ileri, hata, Directory.GetFiles(KurtarmaKaydi.Klasor).Length, ikinci);
        return hata;
    }
    static int Main(string[] a) {
        Console.OutputEncoding = new UTF8Encoding(false); string d = a[1], c = a[2]; Directory.CreateDirectory(c);
        KurtarmaKaydi.Klasor = Path.Combine(c, "kayit"); int h = 0;
        if (a[0] == "random") foreach (var f in Directory.GetFiles(d, "*.img")) for (int t = 0; t < int.Parse(a[3]); t++) h += Rastgele(f, Path.Combine(c, Path.GetFileNameWithoutExtension(f) + "_" + t + ".img"), t, 120);
        else h = Kesinti(Path.Combine(d, a[3]), c);
        return h;
    }
}
