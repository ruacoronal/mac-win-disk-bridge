<p align="center"><img src="assets/logo.png" width="112" alt="Mac+Win Disk Bridge logosu"></p>
<h1 align="center">Mac+Win Disk Bridge</h1>
<p align="center">Mac disklerini (HFS+ ve APFS) Windows'ta, Windows disklerinizle aynı pencerede açar. Tek tıkla kurulur veya kurulumsuz çalışır; ek sürücü istemez.<br>
<a href="README.md">English</a> · <a href="CHANGELOG.md">Sürüm notları</a> · <a href="docs/ARCHITECTURE.md">Nasıl çalışır</a> · <a href="SECURITY.md">Güvenlik</a></p>

![Fotoğraf önizlemesiyle bir APFS diski](docs/dark.png)

> [!WARNING]
> **Bu bir beta sürümüdür.** Yalnızca kendi testlerinin ürettiği disk imajlarında sınandı. APFS okuma (FileVault ve anlık
> görüntüler dahil), macOS'in biçimlendirdiği bir diskte; HFS+ yazma ise gerçek bir Mac'te henüz doğrulanmadı.
> Önemli dosyalarının başka yerde yedeği olmayan bir diskte yazmayı açmayın.

## Özellikler

| | HFS+ / HFSX | APFS |
|---|---|---|
| Gezme, önizleme, tüm diskte arama | Var | Var |
| Bilgisayara SHA-256 doğrulamalı kopyalama | Var | Var |
| Dosya Gezgini'ne sürücü harfiyle bağlama | Var | Var, salt okunur |
| Disk yapısını denetleme (onarım yapmaz) | Var | Var |
| FileVault birimini parola veya kurtarma anahtarıyla açma | Yok | Var, salt okunur |
| Anlık görüntülere göz atma | - | Var |
| Klasörü bilgisayara eşitleme, kurtarma kopyası, disk kullanımı | Var | Var |
| Fotoğraf ve video toplama, yinelenenleri bulma, kopya doğrulama, dosya listesi (CSV) | Var | Var |
| Dosya ekleme, adlandırma, değiştirme, taşıma, silme | Var, başlangıçta kapalı | Bilerek yok |

**Windows diskleri** (NTFS, FAT32, exFAT, ReFS, DVD ve bağlı ISO dosyaları) aynı pencerede açılır. **Yazma** açıkken onlara da
dosya ekleyebilir, ad değiştirebilir ve silebilirsiniz. Linux ext4 gibi başka biçimdeki diskler listelenir ama açılamaz.

Ayrıca: tek tıkla güncelleme, aynı anda birden çok disk, ham ve sıkıştırılmış disk imajları (DMG), betikler için komut satırı, güvenle çıkarma, açık, koyu ve yüksek karşıtlıklı renkler, Türkçe ve İngilizce.

## Kurulum

[Releases](https://github.com/ruacoronal/mac-win-disk-bridge/releases) sayfasından birini indirin:

- **`MacWinDiskBridge-Setup.exe`**: çalıştırıp **Kur**'a basın. Programı Başlat menüsüne, isterseniz masaüstüne de ekler.
  Kaldırmak için Windows *Ayarlar > Uygulamalar* bölümünü kullanın.
- **`MacWinDiskBridge.exe`**: kurulumsuz sürüm. İstediğiniz yerden çalıştırın, bilgisayara bir şey kurmaz.
- **`mwdb.exe`**: komut satırı aracı. Kurulum onu da programın klasörüne koyar.

Program kaldırılınca `%LOCALAPPDATA%\MacWinDiskBridge` klasörü kalır. İçinde ayarlarınız, yarım kalmış disk yazmalarının
kurtarma kayıtları ve `not-copied` altında Mac diskine eklenemeyen dosyalar bulunur. Silmeden önce o klasöre bakın.

## Kullanım

1. Programı açıp yönetici iznini onaylayın. Windows, diski doğrudan okumak için bunu ister.
2. Takılı Mac diski kendiliğinden ve salt okunur açılır.
3. Dosyaları seçip **Seçilenleri kopyala**'ya veya **Sürücü olarak bağla**'ya basın.

Windows diski biçimlendirmeyi önerirse **İptal** deyin. Diskin kendi donanım kilidi varsa
(FileVault değil) önce onu açın.
Program dijital olarak imzalı değildir; Windows "bilinmeyen yayıncı" uyarısı gösterebilir.

### Güncelleme

Kurulu program günde bir kez yeni sürüm arar ve bulursa bir şerit gösterir. **Güncelle** kurulum dosyasını indirir, sürümün
sağlamasıyla karşılaştırır, programı kapatır, kurar ve yeniden açar. Bağlı sürücüler önce ayrılır. Kurulumsuz sürüm yalnızca
sürüm sayfasını açar. Günlük aramayı *Diğer işlemler* menüsünden kapatabilirsiniz.

### Windows diskleri

Kenar çubuğunda *Windows diskleri* altından bir disk seçin. Okumayı ve yazmayı Windows'un kendisi yapar. Var olan dosyanın
üzerine yazılmaz; aynı adlı yeni dosya numara alır. Silinenler Geri Dönüşüm Kutusu'na gider, kutusu olmayan sürücülerde
kalıcı silinir; hangisi olduğu soruda yazar. Program yönetici olarak çalıştığı için Windows'un ve programların klasörleri,
kullanıcı profilleri ve sistem dosyaları buradan değiştirilemez. Harfi olmayan bölümler salt okunurdur. Eşitleme ve fotoğraf
toplama yalnızca dosya içeriğini alır, "internetten indirildi" işaretini almaz.

### Araçlar

**Araçlar** düğmesi (Ctrl+T) seçili klasörde, seçim yoksa açık klasörde çalışır. Hiçbir araç diske yazmaz.

- **Fotoğraf ve videoları topla:** hepsini yıl ve ay klasörlerine kopyalar. Çekim tarihi fotoğrafın içinden okunur; videolarda
  ve tarihi olmayan fotoğraflarda dosya tarihi kullanılır. Zaten alınmış fotoğraf yeniden kopyalanmaz. Fotoğraflar arşivinden
  yalnızca özgün dosyalar alınır.
- **Kopyayı doğrula:** her dosyanın içeriğini bilgisayardaki kopyasıyla karşılaştırır. Karşılaştırılmayan sembolik bağları ve
  kopyada bulunmayan Mac bilgilerini listeler.
- **Yinelenen dosyaları bul:** içeriği aynı dosyaları listeler, hiçbirini silmez.
- **Dosya listesini kaydet:** yol, tür, boyut ve tarih içeren bir CSV dosyası oluşturur.

### FileVault, anlık görüntüler, eşitleme ve kurtarma

- **FileVault:** kilitli birim kenar çubuğunda kilit simgesiyle görünür. Tıklayıp parolayı veya kurtarma anahtarını yazın.
  Program iş bitince parolanın ve anahtarların kendi kopyalarını bellekten siler; Windows'un tuttuğu kopyalar bir süre kalabilir.
- **Anlık görüntüler:** *Araçlar > Anlık görüntüler* diskin o andaki hâlini açar.
- **Eşitleme:** bir klasör seçip *Araçlar > Klasörü eşitle* deyin. Önce ne kopyalanacağı gösterilir.
  Dosyalar boyut ve tarihe göre karşılaştırılır. Bilgisayarda hiçbir şey silinmez, değişenlerin eskisi `_DiskBridge-old`
  klasöründe saklanır.
- **Kurtarma kopyası:** bozulan bir diskin önce imajını alın, dosyaları oradan kopyalayın. *Araçlar > Kurtarma kopyası*
  bütün disk kadar boş yer ister. Sürdürmek veya okunamayan yerleri yeniden denemek için aynı dosyayı seçin.

### Komut satırı

```powershell
mwdb volumes disk.dmg
mwdb ls disk.dmg /Belgeler --recursive --json
mwdb copy disk.dmg /Belgeler C:\Kopya
mwdb check disk.dmg
```

Bütün komutlar ve çıkış kodları `mwdb --help` ile görünür. Dosyalar kopyalanıp Mac'e özgü bilgiler alınmadıysa `copy` 4 ile biter. Dosya yerine `disk:N` takılı diski açar ve yönetici penceresi ister.
Parola `--password-stdin` ile standart girdiden, UTF-8 olarak okunur. Türkçe harf varsa Windows PowerShell'de önce
`$OutputEncoding = [Text.Encoding]::UTF8` yazın.

### HFS+ diske yazma

**Yazma** anahtarını açın. Önce disk yapısı denetlenir, sorun varsa yazma açılmaz. Silinenler Çöp Sepeti'ne gitmez ve
geri alınamaz.

Yazma sırasında kablo çıkar veya elektrik kesilirse **diski Mac'e takmadan önce aynı bilgisayarda ve aynı Windows
hesabıyla yeniden açın**; yarım kalan işlem kurtarma kaydından tamamlanır. İlk yazmadan sonra Mac'te Disk
İzlencesi > İlk Yardım'ı çalıştırın.

### Sürücü harfi

Ek sürücü kurulmaz. Harfi Windows'un WebClient hizmeti, programın içindeki ve yalnızca aynı bilgisayardan bağlantı
kabul eden bir sunucuya bağlar. Sürücüyü kullanırken programı açık tutun. Boş harfi program seçer; başka bir harf için
*Diğer işlemler > Başka harfle bağla* komutunu kullanın.

Gezgin'den bir dosya eklenemezse (örneğin Mac diski doluysa) içeriği `%LOCALAPPDATA%\MacWinDiskBridge\not-copied`
klasöründe saklanır. Yeri pencerede yazar; pencere gizliyse görev çubuğundaki simge bildirim gösterir. Gerek kalmayınca
oradan silebilirsiniz.

Bir sürücü bağlıyken başka bir disk açabilirsiniz. İlki, yeniden seçilene kadar salt okunur bağlı kalır. *Diğer işlemler*
menüsünden disklerin kendiliğinden (salt okunur) bağlanmasını veya pencere kapanınca bağlı kalmasını da seçebilirsiniz.
İkisi de başlangıçta kapalıdır.

Windows bu tür sürücülerde 50 MB'tan büyük dosyaları açmaz. Program, sürücü bağlıyken sistem genelindeki bu sınırı
4 GB'a çıkarır, ayırınca eski değeri yerine koyar. Bunun için WebClient hizmeti yeniden başlatılır; başka bir WebDAV
sürücünüz bağlıysa bu adım atlanır. Daha büyük dosyaları programın kendi penceresinden kopyalayın.

## Sınırlar

- Desteklenmez: Core Storage (HFS+ üzerindeki FileVault dahil), Fusion Drive, eski HFS; şifreli, seyrek ve bölünmüş DMG.
- T2 veya Apple yongalı Mac'in iç diski yalnızca o Mac'te açılabilir.
- FileVault, anlık görüntüler ve DMG yalnızca projenin kendi ürettiği imajlarla sınandı, macOS'ten gelenlerle değil.
- Bazı DMG dosyalarının sağlaması denetlenemez. *Diski denetle* ve `mwdb check` bunu yazar.
- Korumalı macOS sistem birimi atlanır. Kişisel dosyalar *Data* birimindedir ve o açılır.
- LZVN ve LZFSE çözücüsü yalnızca projenin kendi kodlayıcısının verisiyle sınandı, macOS'ten gelen dosyalarla değil.
- Sembolik bağlar ve izinler kopyalanmaz. Kaynak dalları ve etiketler alınmaz, her tür kopyadan sonra listelenir. Bir dosyanın bütün içeriği
  kaynak dalında olabilir; kopyası o zaman boştur. Penceredeki normal kopyalama için *Diğer işlemler*'de bunları `._` dosyalarına
  kaydeden bir seçenek vardır.
- Mac'ten düzgün çıkarılmamış disk okunur, ancak ona yazılamaz.
- Sabit bağlar, Time Machine yedekleri, kilitli dosyalar ve sistem öğeleri değiştirilemez.

## Derleme ve test

```powershell
.\build.cmd
```

```powershell
.\tests\run-tests.ps1 -Quick
```

Derleyici Windows'un içinde gelir. Testler Python 3.9 veya üstünü ister ve fiziksel diske hiçbir zaman yazmaz.

## Lisans

[MIT](LICENSE). Bağımsız bir projedir; Apple, Microsoft veya Paragon Software ile bağlantısı yoktur. Mac, macOS ve
Windows sahiplerinin ticari markalarıdır ve burada yalnızca uyumluluğu anlatmak için geçer.
