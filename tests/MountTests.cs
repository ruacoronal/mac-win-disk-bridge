using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Runtime.Versioning; using System.Security.Cryptography; using System.Text; using System.Threading; using MacWinDiskBridge;
[assembly: TargetFramework(".NETFramework,Version=v4.8")]
static class B {
    static int hata;
    static void T(string ad, bool tamam) { if (!tamam) hata++; Console.WriteLine((tamam ? "ok    " : "FAIL  ") + ad); }
    static string H(string f) { using (var h = SHA256.Create()) using (var s = File.OpenRead(f)) return BitConverter.ToString(h.ComputeHash(s)); }
    static bool Olmaz(Action a) { try { a(); return false; } catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; } }
    static int Main(string[] a) {
        Console.OutputEncoding = new UTF8Encoding(false); string img = a[0], gecici = a[1]; KurtarmaKaydi.Klasor = Path.Combine(gecici, "kayit"); Ayarlar.Klasor = Path.Combine(gecici, "ayar"); Directory.CreateDirectory(gecici);
        var k = new DosyaKaynagi(img); var bl = Bolum.Bul(k).First(x => x.Okunabilir); var b = new HfsPlus(k, bl.Bas, bl.Boyut); HfsYazici y = null; string sunucuHatasi = null;
        var s = new DavSunucu(b, () => y); s.Hata += m => sunucuHatasi = m;
        char h = SurucuHarfi.BosHarfler().Last(); string d = h + ":\\"; var sw = Stopwatch.StartNew();
        var c = SurucuHarfi.Coz(new[] { "New connections will be remembered.", "", "Status  Local  Remote  Network", "-----",
            @"OK           Z:        \\server\share           Microsoft Windows Network", @"             G:        \\localhost@50123\0123456789abcdef0123456789abcdef\My Disk ", "                                                Web Client Network",
            @"                       \\cloud@SSL\DavWWWRoot     Web Client Network", "The command completed successfully." });
        T("net use cozumu", c.Count == 3 && c[0].Harf == 'Z' && !c[0].Dav && c[0].Port == 0 && c[1].Harf == 'G' && c[1].Dav && c[1].Port == 50123 && c[2].Harf == '\0' && c[2].Dav && c[2].Port == 0);
        try {
            T("dolu harf atlanir", SurucuHarfi.Bagla(new[] { 'C', h }, s.Unc) == h); T("bagli harf bos sayilmaz", !SurucuHarfi.BosHarfler().Contains(h));
            var acik = SurucuHarfi.Baglantilar(); T("kendi baglantisi taninir", acik.Any(x => x.Harf == h && x.Port != 0 && x.Dav)); SurucuHarfi.OluleriKaldir(acik); T("calisan surucuye dokunulmaz", Directory.Exists(d));
            SurucuHarfi.Ayir(h, true);
            SurucuHarfi.Bagla(h, s.Unc); Console.WriteLine("baglandi " + h + ": " + sw.ElapsedMilliseconds + " ms"); T("harf gorunuyor", Directory.Exists(d));
            T("kok listesi", Directory.GetFileSystemEntries(d).Length >= 5); T("700 dosyalik klasor", Directory.GetFiles(d + "Çok Dosya").Length == 700);
            string buyuk = d + @"Belgeler\büyük.bin", yerel = Path.Combine(gecici, "buyuk.bin"); File.Copy(buyuk, yerel, true);
            using (var m = new MemoryStream()) { var o = b.Ara(b.Ara(2, "Belgeler").Cnid, "büyük.bin"); foreach (var p in b.Icerik(o)) m.Write(p, 0, p.Length); T("okunan icerik ayni", m.ToArray().SequenceEqual(File.ReadAllBytes(yerel))); }
            T("sikistirilmis dosya", File.ReadAllBytes(d + @"Sıkışık\sıkı1").Length == 27000);
            T("salt okunurken yazma reddi", Olmaz(() => File.WriteAllText(d + "olmaz.txt", "x")) && b.Ara(2, "olmaz.txt") == null);
            y = HfsYazici.Ac(b, CancellationToken.None, x => { });
            File.WriteAllText(d + "Türkçe şiir ğüı.txt", "merhaba"); T("yeni dosya", File.ReadAllText(d + "Türkçe şiir ğüı.txt") == "merhaba");
            File.WriteAllText(d + "Türkçe şiir ğüı.txt", "ikinci, daha uzun icerik"); T("uzerine yazma", File.ReadAllText(d + "Türkçe şiir ğüı.txt") == "ikinci, daha uzun icerik");
            File.AppendAllText(d + "Türkçe şiir ğüı.txt", "+ek"); T("sona ekleme", File.ReadAllText(d + "Türkçe şiir ğüı.txt").EndsWith("icerik+ek"));
            Directory.CreateDirectory(d + "Klasör A\\alt"); T("klasor", Directory.Exists(d + "Klasör A\\alt"));
            File.Copy(yerel, d + "Klasör A\\kopya.bin"); T("900 KB yazma", H(d + "Klasör A\\kopya.bin") == H(yerel));
            var t0 = new DateTime(2021, 3, 4, 5, 6, 8, DateTimeKind.Utc); File.SetLastWriteTimeUtc(d + "Klasör A\\kopya.bin", t0); Thread.Sleep(300); T("tarih", b.Ara(b.Ara(2, "Klasör A").Cnid, "kopya.bin").Degisme == t0);
            File.Move(d + "Klasör A\\kopya.bin", d + "Klasör A\\alt\\tasindi.bin"); T("tasima", File.Exists(d + "Klasör A\\alt\\tasindi.bin") && !File.Exists(d + "Klasör A\\kopya.bin") && H(d + "Klasör A\\alt\\tasindi.bin") == H(yerel));
            Directory.Move(d + "Klasör A", d + "klasör B"); T("klasor adlandirma", File.Exists(d + "klasör B\\alt\\tasindi.bin"));
            File.Delete(d + @"Belgeler\parçalı.bin"); T("silme", !File.Exists(d + @"Belgeler\parçalı.bin"));
            Directory.Delete(d + "Çok Dosya", true); T("dolu klasor silme", !Directory.Exists(d + "Çok Dosya"));
            bool bildirdi = Olmaz(() => File.Delete(d + "sabit1")); Thread.Sleep(500); T("sabit bag reddedildi ve duruyor", bildirdi && File.ReadAllText(d + "sabit1") == "ortak"); Console.WriteLine("      (Windows reddi bildirdi: " + bildirdi + ")");
            for (int i = 0; i < 40; i++) File.WriteAllText(d + "klasör B\\çoklu " + i + ".txt", new string('a', i * 300)); T("40 dosya", Directory.GetFiles(d + "klasör B", "çoklu*").Length == 40);
            var buyukVeri = new byte[14 << 20]; new Random(8).NextBytes(buyukVeri); string yuk = null; s.Yuklenemedi += m => yuk = m;
            bool red = Olmaz(() => File.WriteAllBytes(d + "sigmaz.bin", buyukVeri)); for (int i = 0; i < 100 && !red && yuk == null; i++) Thread.Sleep(100);
            // Windows may report success here. Then the contents must have been kept on the PC, and the user told where.
            string saklanan = Path.Combine(Ayarlar.Klasor, "not-copied", "sigmaz.bin"); Console.WriteLine("      (Windows reddi bildirdi: " + red + ")");
            T("yer yokken icerik kaybolmaz", red || yuk != null && yuk.Contains(saklanan) && File.ReadAllBytes(saklanan).SequenceEqual(buyukVeri));
            using (var ak = new FileStream(d + "klasör B\\açık.txt", FileMode.Create)) { ak.WriteByte(65); T("acik yazma gorulur", s.AcikYazma); T("acik dosya varken ayirma reddi", !SurucuHarfi.Ayir(h, false)); }
            for (int i = 0; i < 50 && s.AcikYazma; i++) Thread.Sleep(100); T("acik yazma kapaninca biter", !s.AcikYazma);
            T("ayirma", SurucuHarfi.Ayir(h, false)); T("harf kalkti", !Directory.Exists(d));
        } catch (Exception e) { hata++; Console.WriteLine("FAIL  " + e); }
        finally { SurucuHarfi.Ayir(h, true); s.Dispose(); if (y != null && !y.Kapali) y.Kapat(); }
        try {   // program çökerse geride kalan harf
            var s2 = new DavSunucu(b, () => null); SurucuHarfi.Bagla(h, s2.Unc); s2.Dispose(); var kalan = SurucuHarfi.Baglantilar(); bool vardi = kalan.Any(x => x.Harf == h);
            SurucuHarfi.OluleriKaldir(kalan); T("olu harf kaldirilir", vardi && !SurucuHarfi.Baglantilar().Any(x => x.Harf == h)); } catch (Exception e) { hata++; Console.WriteLine("FAIL  " + e); SurucuHarfi.Ayir(h, true); }
        T("sunucu hatasi yok: " + sunucuHatasi, sunucuHatasi == null); T("yazici hatasiz", y != null);
        k.Dispose(); k = new DosyaKaynagi(img); b = new HfsPlus(k, bl.Bas, bl.Boyut); var kb = b.Ara(2, "klasör B"); T("yeniden acinca kalici", b.Ara(kb.Cnid, "açık.txt").Boyut == 1 && b.Listele(kb.Cnid).Count == 42); HfsYazici.Denetle(b, CancellationToken.None, x => { }); k.Dispose();
        Console.WriteLine("toplam hata: " + hata + ", sure " + sw.ElapsedMilliseconds + " ms"); return hata;
    }
}
