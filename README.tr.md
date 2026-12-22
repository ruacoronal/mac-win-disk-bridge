<p align="center"><img src="assets/logo.png" width="112" alt="Mac+Win Disk Bridge logosu"></p>
<h1 align="center">Mac+Win Disk Bridge</h1>
<p align="center">Mac disklerini (HFS+ ve APFS) Windows'ta açar. Tek tıkla kurulur veya kurulumsuz çalışır; ek sürücü istemez.<br>
<a href="README.md">English</a> · <a href="CHANGELOG.md">Sürüm notları</a> · <a href="docs/ARCHITECTURE.md">Nasıl çalışır</a> · <a href="SECURITY.md">Güvenlik</a></p>

![Fotoğraf önizlemesiyle bir APFS diski](docs/dark.png)

> [!WARNING]
> **Bu bir beta sürümüdür.** Yalnızca kendi testlerinin ürettiği disk imajlarında sınandı. APFS okuma, macOS'in
> biçimlendirdiği bir diskte; HFS+ yazma ise gerçek bir Mac'te henüz doğrulanmadı.
> Önemli dosyalarının başka yerde yedeği olmayan bir diskte yazmayı açmayın.

## Özellikler

| | HFS+ / HFSX | APFS |
|---|---|---|
| Gezme, önizleme, tüm diskte arama | Var | Var |
| Bilgisayara SHA-256 doğrulamalı kopyalama | Var | Var |
| Dosya Gezgini'ne sürücü harfiyle bağlama | Var | Var, salt okunur |
| Disk yapısını denetleme (onarım yapmaz) | Var | Var |
| Dosya ekleme, adlandırma, değiştirme, taşıma, silme | Var, başlangıçta kapalı | Bilerek yok |

Ayrıca: ham disk imajları, güvenle çıkarma, açık ve koyu tema, Türkçe ve İngilizce.

## Kurulum

[Releases](https://github.com/ruacoronal/mac-win-disk-bridge/releases) sayfasından birini indirin:

- **`MacWinDiskBridge-Setup.exe`**: çalıştırıp **Kur**'a basın. Programı Başlat menüsüne, isterseniz masaüstüne de ekler.
  Kaldırmak için Windows *Ayarlar > Uygulamalar* bölümünü kullanın.
- **`MacWinDiskBridge.exe`**: kurulumsuz sürüm. İstediğiniz yerden çalıştırın, bilgisayara bir şey kurmaz.

Program kaldırılınca ayarlarınız ve yarım kalmış disk yazmalarının kurtarma kayıtları `%LOCALAPPDATA%\MacWinDiskBridge`
klasöründe kalır.

## Kullanım

1. Programı açıp yönetici iznini onaylayın. Windows, diski doğrudan okumak için bunu ister.
2. Takılı Mac diski kendiliğinden ve salt okunur açılır.
3. Dosyaları seçip **Seçilenleri kopyala**'ya veya **Sürücü olarak bağla**'ya basın.

Windows diski biçimlendirmeyi önerirse **İptal** deyin. Disk parolalıysa önce kendi kilidini açın.
Program dijital olarak imzalı değildir; Windows "bilinmeyen yayıncı" uyarısı gösterebilir.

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

Windows bu tür sürücülerde 50 MB'tan büyük dosyaları açmaz. Program, sürücü bağlıyken sistem genelindeki bu sınırı
4 GB'a çıkarır, ayırınca eski değeri yerine koyar. Bunun için WebClient hizmeti yeniden başlatılır; başka bir WebDAV
sürücünüz bağlıysa bu adım atlanır. Daha büyük dosyaları programın kendi penceresinden kopyalayın.

## Sınırlar

- Desteklenmez: FileVault ve diğer şifreli birimler, Core Storage, Fusion Drive, eski HFS, sıkıştırılmış DMG.
- Korumalı macOS sistem birimi atlanır. Kişisel dosyalar *Data* birimindedir ve o açılır.
- LZVN veya LZFSE ile sıkıştırılmış dosyalar (çoğunlukla macOS sistem dosyaları) henüz okunamaz.
- Sembolik bağlar, etiketler, izinler ve kaynak çatalları kopyalanmaz.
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
