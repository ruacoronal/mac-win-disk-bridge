// Gezgin'den gelen dosyanın gövdesi. Gezgin bir dosyayı taşırken, yüklemenin reddedildiğini öğrenmeden asıl dosyayı
// silmiş olabilir. Bu yüzden gövde Mac diskine yazılırken bu bilgisayara da yazılır; yükleme başarısızsa kopya saklanır.
using System;
using System.IO;
using System.Threading;

namespace MacWinDiskBridge
{
    class GelenGovde : Stream
    {
        const int Bellekte = 1 << 20;

        public static string Klasor { get { return Path.Combine(Ayarlar.Klasor, "not-copied"); } }

        /// <summary>Testler, virüs tarayıcının dosyayı tuttuğu durumu bununla kurar.</summary>
        public static Action<string, string> Tasi = File.Move;

        readonly Stream kaynak;
        readonly long boyut;        // bilinmiyorsa -1
        long okunan;
        Stream kopya;               // bilgisayarda yer yoksa null: yükleme yine yapılır, yalnızca yedeği olmaz
        string yol;                 // null ise kopya bellektedir

        public GelenGovde(Stream kaynak, long boyut)
        {
            this.kaynak = kaynak;
            this.boyut = boyut;
            if (boyut >= 0 && boyut <= Bellekte) { kopya = new MemoryStream(); return; }
            try
            {
                Directory.CreateDirectory(Klasor);
                if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Klasor))).AvailableFreeSpace < boyut + (64L << 20)) return;
                yol = Path.Combine(Klasor, Guid.NewGuid().ToString("N") + ".part");
                kopya = new FileStream(yol, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }       // ayar klasörü ağda: boş yer bilinmiyor
        }

        public override int Read(byte[] b, int bas, int n)
        {
            n = kaynak.Read(b, bas, n);
            okunan += n;
            if (kopya == null || n == 0) return n;
            try { kopya.Write(b, bas, n); }
            catch (IOException) { KopyayiAt(); }
            return n;
        }

        void Tuket()
        {
            var t = new byte[1 << 16];
            while (Read(t, 0, t.Length) > 0) { }
        }

        /// <summary>Boyu bilinmeyen gövdeyi sonuna kadar alır; baştan okunacak kopyayı döndürür.</summary>
        public Stream Hepsi()
        {
            Tuket();
            if (kopya == null) throw new DiskHatasi("Bilgisayarda yeterli yer yok.");
            kopya.Position = 0;
            return kopya;
        }

        /// <summary>Kalan gövdeyi de alıp dosyayı saklar ve yolunu döndürür. Tamamı elde değilse null.
        /// Adı verilemiyorsa dosya geçici adıyla (.part) kalır: tek kopya olabilir, hiçbir durumda silinmez.</summary>
        public string Sakla(string ad)
        {
            string elde = null;
            try
            {
                Tuket();
                if (kopya == null || boyut >= 0 && okunan != boyut) return null;
                Directory.CreateDirectory(Klasor);
                if (yol == null)
                {
                    yol = Path.Combine(Klasor, Guid.NewGuid().ToString("N") + ".part");
                    var f = new FileStream(yol, FileMode.CreateNew, FileAccess.ReadWrite);
                    ((MemoryStream)kopya).WriteTo(f);
                    kopya = f;
                }
                ((FileStream)kopya).Flush(true);
                kopya.Dispose();
                kopya = null;
                elde = yol;
                yol = null;                             // buradan sonra KopyayiAt silmez
                ad = Kopyalayici.GuvenliAd(ad);
                for (int i = 1, deneme = 0; ; )
                {
                    string hedef = Path.Combine(Klasor, i == 1 ? ad
                        : Path.GetFileNameWithoutExtension(ad) + " (" + i + ")" + Path.GetExtension(ad));
                    string uzun = Kopyalayici.UzunYol(hedef);       // klasörle birlikte 259 karakteri aşabilir
                    if (File.Exists(uzun) || Directory.Exists(uzun)) { i++; continue; }
                    try
                    {
                        Tasi(Kopyalayici.UzunYol(elde), uzun);
                        return hedef;
                    }
                    catch (IOException) { if (++deneme == 20) return elde; }
                    catch (UnauthorizedAccessException) { if (++deneme == 20) return elde; }
                    Thread.Sleep(100);          // virüs tarayıcı yeni dosyayı kısa süre tutabilir
                }
            }
            catch (Exception) { return elde; }      // null: bağlantı koptu veya bilgisayarda yer yok
        }

        void KopyayiAt()
        {
            if (kopya != null) try { kopya.Dispose(); } catch (IOException) { }
            kopya = null;
            if (yol != null) try { File.Delete(yol); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            yol = null;
        }

        protected override void Dispose(bool hepsi)
        {
            if (hepsi) KopyayiAt();
            base.Dispose(hepsi);
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position
        {
            get { throw new NotSupportedException(); }
            set { throw new NotSupportedException(); }
        }
        public override void Flush() { }
        public override long Seek(long konum, SeekOrigin nereden) { throw new NotSupportedException(); }
        public override void SetLength(long n) { throw new NotSupportedException(); }
        public override void Write(byte[] b, int bas, int n) { throw new NotSupportedException(); }
    }
}
