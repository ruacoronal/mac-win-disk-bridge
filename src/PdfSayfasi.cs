// PDF'in ilk sayfasını Windows'un kendi bileşeniyle (Windows.Data.Pdf) resme çevirir.
// Bileşene derleme sırasında başvurulmaz; çalışırken aranır, bulunamazsa önizleme gösterilmez.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace MacWinDiskBridge
{
    static class PdfSayfasi
    {
        const int Sure = 15000;

        static Assembly kopru;

        static Assembly Kopru
        {
            get
            {
                return kopru ?? (kopru = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"));
            }
        }

        static object Bekle(object islem, Type sonuc, CancellationToken iptal)
        {
            string aranan = sonuc == null ? "IAsyncAction" : "IAsyncOperation`1";
            var m = Kopru.GetType("System.WindowsRuntimeSystemExtensions").GetMethods().First(x => x.Name == "AsTask"
                && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType.Name == aranan);
            if (sonuc != null) m = m.MakeGenericMethod(sonuc);
            var t = (Task)m.Invoke(null, new[] { islem });
            if (!t.Wait(Sure, iptal)) throw new TimeoutException();
            return sonuc == null ? null : t.GetType().GetProperty("Result").GetValue(t);
        }

        /// <summary>İlk sayfanın PNG hâli. Dosya açılamazsa veya bileşen yoksa hata verir.</summary>
        public static byte[] Ciz(byte[] pdf, uint genislik, CancellationToken iptal)
        {
            var belge = Type.GetType("Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime", true);
            var ayarTuru = Type.GetType("Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType=WindowsRuntime", true);
            var akisTuru = Type.GetType("Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime", true);
            var uzanti = Kopru.GetType("System.IO.WindowsRuntimeStreamExtensions");
            var girdi = uzanti.GetMethod("AsRandomAccessStream", new[] { typeof(Stream) }).Invoke(null, new object[] { new MemoryStream(pdf) });
            var ac = belge.GetMethods().First(x => x.Name == "LoadFromStreamAsync" && x.GetParameters().Length == 1);
            object d = Bekle(ac.Invoke(null, new[] { girdi }), belge, iptal);
            if ((uint)belge.GetProperty("PageCount").GetValue(d) == 0) throw new InvalidDataException();
            var sayfa = belge.GetMethod("GetPage").Invoke(d, new object[] { 0u });
            using ((IDisposable)sayfa)
            using (var akis = (IDisposable)Activator.CreateInstance(akisTuru))
            {
                var ayar = Activator.CreateInstance(ayarTuru);
                // Yalnızca en verilir; boyu sayfanın oranından gelir. Aşırı uzun sayfada boy da sınırlanır.
                object boy = sayfa.GetType().GetProperty("Size").GetValue(sayfa);
                double en = (double)boy.GetType().GetProperty("Width").GetValue(boy), yuk = (double)boy.GetType().GetProperty("Height").GetValue(boy);
                if (!(en > 0 && yuk > 0)) throw new InvalidDataException();
                double oran = Math.Min(genislik / en, genislik * 4 / yuk);
                ayarTuru.GetProperty("DestinationWidth").SetValue(ayar, (uint)Math.Max(1, en * oran));
                ayarTuru.GetProperty("DestinationHeight").SetValue(ayar, (uint)Math.Max(1, yuk * oran));
                var ciz = sayfa.GetType().GetMethods().First(x => x.Name == "RenderToStreamAsync" && x.GetParameters().Length == 2);
                Bekle(ciz.Invoke(sayfa, new[] { akis, ayar }), null, iptal);
                akisTuru.GetMethod("Seek").Invoke(akis, new object[] { 0UL });
                var oku = uzanti.GetMethods().First(x => x.Name == "AsStreamForRead" && x.GetParameters().Length == 1);
                var s = new MemoryStream();
                using (var r = (Stream)oku.Invoke(null, new object[] { akis })) r.CopyTo(s);
                return s.ToArray();
            }
        }
    }
}
