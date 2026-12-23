# Gerçek diskle deneme listesi

0.9.0 bugüne kadar yalnızca disk imajlarıyla sınandı. Bu liste programı gerçek bir disk ve Mac ile en az riskle denemek
içindir. Sırayla gidin. Bir adım beklendiği gibi olmazsa durun, sonraki aşamaya geçmeyin.

**Gerekenler:** içindekilerin yedeği olan bir Mac diski, içinde önemli hiçbir şey olmayan ikinci bir USB disk ve bir Mac.

Windows bir diski biçimlendirmeyi önerirse her zaman **İptal** deyin.

**Başlamadan önce:** programda *Diğer işlemler > Hakkında ve kısayollar*'ı açıp sürümün **0.9.0** olduğunu kontrol edin.
Bilgisayarda kurulu eski bir sürüm varsa Başlat menüsü onu açabilir.

**Diski her çıkarışta:** *Diğer işlemler > Güvenle çıkar* deyin. Bu komut soluksa veya hata verirse diski çekmeyin: programı
kapatın, bilgisayarı kapatın, diski sonra çıkarın.

## 1. Salt okuma

Yazma anahtarına dokunmayın. Kapalıyken program diske yazmaz. Tek istisna, daha önce bu bilgisayarda yarım kalmış bir
yazmadır: disk açılınca o tamamlanır. Bu yüzden bu programla daha önce hiç yazmadığınız bir disk seçin.

- [ ] Diski Mac'ten **çıkararak** ayırın, Windows'a takın, programı açın. Disk kendiliğinden açılıyor.
- [ ] Klasör ve dosya adları doğru; Türkçe harfli adlar da.
- [ ] Birkaç fotoğraf, belge ve bir büyük dosya seçip **Seçilenleri kopyala** deyin. Özette hata yok, dosyalar açılıyor.
- [ ] **Sürücü olarak bağla** deyin. Gezgin'de sürücü açılıyor, bir dosya oradan da kopyalanıyor. Sürücüyü ayırın.
- [ ] *Diğer işlemler > Güvenle çıkar* deyip diski Mac'e takın. Mac diski uyarı vermeden açıyor.

### Yeni özellikler (isteğe bağlı, hepsi yalnızca okur)

- [ ] **Windows diski:** soldan bir USB bellek seçin. Yazmayı açıp bir dosya ekleyin, adını değiştirin, silin; Gezgin'de de aynı
      görünüyor. Sabit diskte silinen dosya Geri Dönüşüm Kutusu'nda.
- [ ] **Eşitleme:** küçük bir klasör seçip *Araçlar > Klasörü eşitle* deyin. İkinci kez eşitlediğinizde
      "Eşitlenecek yeni bir şey yok" yazıyor.
- [ ] **Disk kullanımı:** toplamlar Mac'tekine yakın. APFS'de ortak bloklar ayrıca sayılmadığı için fark olabilir.
- [ ] **Fotoğraf ve videoları topla:** fotoğraf bulunan küçük bir klasörde deneyin. Ay klasörleri çekim tarihleriyle uyuşuyor;
      iPhone'un HEIC fotoğraflarına ayrıca bakın. İkinci çalıştırmada yeni dosya kopyalanmıyor.
- [ ] **Kopyayı doğrula:** 1. aşamada kopyaladığınız klasörü seçin. "Dosya içerikleri aynı" yazıyor.
      Etiketli veya kaynak dalı olan dosyalar varsa altında listeleniyor.
- [ ] **FileVault'lu harici APFS disk varsa:** kilitli birime tıklayıp parolayı yazın. Dosyalar açılıyor. Kurtarma anahtarıyla
      da deneyin. Parolayı hata bildirimine yazmayın.
- [ ] **Anlık görüntü varsa** (Time Machine diski gibi): *Araçlar > Anlık görüntüler*'den birini açıp bir dosya kopyalayın.
- [ ] **Mac'te Disk İzlencesi ile yapılmış bir DMG:** *Disk imajı aç* ile açın, sonra diski denetleyin. "DMG'nin bütün
      sağlamaları tuttu" yazmıyorsa çıkan iletiyi not edin.
- [ ] **Kurtarma kopyası:** küçük bir USB diskle deneyin. Başka bir diske kaydedin, yarıda durdurup aynı dosyayı seçerek sürdürün.
      Çıkan imaj programda açılıyor.

## 2. Boş diske yazma

İkinci diski Mac'te Disk İzlencesi ile silin. Bu, diskteki her şeyi siler; doğru diski seçtiğinizden emin olun.

1. Önce *Görüntü > Tüm Aygıtları Göster*'i seçin. Yoksa bölümleme şeması seçeneği görünmez.
2. Soldan birimi değil, en üstteki **diskin kendisini** seçip *Sil* deyin.
3. Ad olarak kolay tanıyacağınız bir şey yazın, örneğin DENEME. Biçim **Mac OS Genişletilmiş (Günlüklü)**, şema
   **GUID Bölüntü Tablosu**. APFS seçmeyin, ona yazılamaz.

Mac'te diske birkaç dosya kopyalayın ve diski çıkarın.

**Windows'a takmadan önce diğer bütün Mac disklerini bilgisayardan çıkarın.** Program, bulduğu ilk HFS+ diski kendiliğinden
açar; başka bir Mac diski takılıysa yanlış diske yazabilirsiniz.

- [ ] Boş diski takın, programı açın. Kenar çubuğunda **diskin adı ve boyutu** boş diskinki, birimin adı DENEME. Değilse durun.
- [ ] Ancak bundan sonra **Yazma** anahtarını açın. Denetim bitiyor, yazma açılıyor.
- [ ] *Dosya ekle* ile birkaç dosya, *Klasör ekle* ile çok dosyalı bir klasör ekleyin. Özette hata yok.
- [ ] Bir klasör açın, bir dosyanın adını değiştirin, bir dosyayı silin.
- [ ] Sürücü olarak bağlayıp Gezgin'den bir dosya **kopyalayın**. Taşımayın, özgün dosya bilgisayarda kalsın.
- [ ] Sürücüyü ayırın, **Güvenle çıkar** deyin.

## 3. Mac'te İlk Yardım

- [ ] Diski Mac'e takın. Dosyalara dokunmadan önce Disk İzlencesi'nde birimi seçip **İlk Yardım**'ı çalıştırın.
- [ ] Sonuç hatasız. "Onarıldı" yazıyorsa da bir sorun var demektir: ayrıntıları kopyalayıp saklayın.
- [ ] Eklenen dosyalar Mac'te açılıyor, adları doğru, silinen dosya yok.
- [ ] Mac'te birkaç dosya daha ekleyip diski çıkarın. Windows'ta yeniden açılıyor ve yazma yine açılabiliyor.

## 4. İsteğe bağlı: kesinti

Yalnızca aynı boş diskle.

- [ ] Büyük bir klasör eklenirken bilgisayarı uykuya alın, uyandırın. Program yazmanın kapandığını söylüyor.
- [ ] Yazma uykudan sonra kapalı kalır: **Yazma** anahtarını yeniden açın. Büyük bir klasör eklerken kabloyu çekin.
- [ ] Diski başka hiçbir yere takmadan **aynı bilgisayarda, aynı Windows hesabıyla** programda açın. Yarım kalan yazma
      varsa tamamlandığı yazıyor. Diski güvenle çıkarın.
- [ ] Mac'te İlk Yardım hatasız.

## Sonra

İlk Yardım bir kez bile hata bulursa programla önemli bir diske yazmayın. Hata bildirirken İlk Yardım'ın ayrıntılarını,
hangi adımda olduğunu ve diskin boyutunu yazın; dosya adlarını paylaşmanız gerekmez.

Hepsi geçse bile bu tek bir disk ve tek bir Mac'tir. Yedeği olmayan bir diske yazmayın.
