# Architecture

```mermaid
flowchart TD
    UI[Pencere, Arayuz.xaml<br>window] --> V[Birim<br>volume interface]
    DAV[Surucu<br>drive letter server] --> V
    COPY[Kopyalayici<br>copy to PC] --> V
    UI --> DAV
    UI --> COPY
    V --> HFS[HfsPlus<br>HFS+ reader]
    V --> APFS[Apfs<br>APFS reader]
    W[Yazici, AgacYazma<br>HFS+ writer] --> HFS
    UI --> W
    DAV --> W
    HFS --> S[Kaynak<br>disk or image, partitions]
    APFS --> S
    V --> WIN[WindowsDiski<br>NTFS, FAT, exFAT through Windows]
```

| File | Purpose |
|---|---|
| `Kaynak.cs` | Disks and images, sector-aligned access, MBR/GPT/APM partitions, volume locking |
| `Birim.cs` | Common interface of a volume; transparent file compression |
| `HfsPlus.cs`, `Apfs.cs` | The two readers |
| `Yazici.cs`, `AgacYazma.cs` | HFS+ writer, structure check, recovery records, B-tree changes |
| `Gunluk.cs` | HFS+ journal, replayed in memory for reading |
| `Lzfse.cs` | LZVN and LZFSE decompression |
| `Dmg.cs`, `Acicilar.cs` | Compressed disk images as a read-only source; zlib, ADC, bzip2, LZMA/xz decompression and checksums |
| `Sifre.cs` | FileVault: password, key records, key unwrapping, AES-XTS |
| `AppleDouble.cs` | `._` files with resource forks and attributes |
| `Katman.cs` | Interface between the window and a drive letter backend, and the WebDAV backend. A second one is only [designed](WINFSP.md) |
| `Surucu.cs` | WebDAV server on localhost, drive letters, starting programs with normal rights, eject |
| `Yukleme.cs` | Keeps the contents of a file that File Explorer could not add |
| `Sinir.cs` | WebClient limits: raise, restore |
| `Guncelleme.cs`, `Tepsi.cs` | Finding, downloading and verifying updates; notification area icon |
| `WindowsDiski.cs`, `PencereWin.cs` | Windows volumes through the Windows file system, protected folders, copying, Recycle Bin; their actions in the window |
| `Kopyalayici.cs` | Copying to the PC, safe file names, verification |
| `Hedef.cs` | Where a target folder really is. Refuses the drive letters of mounted Mac disks and folders that Windows cannot resolve; for a rescue copy also the source disk |
| `Esitleme.cs`, `KurtarmaKopyasi.cs` | Sync to the PC, rescue copy with an error map |
| `Inceleme.cs`, `Kullanim.cs` | Whole-disk search and filter, previews, opening documents; disk usage map |
| `Araclar.cs`, `PencereArac.cs` | Tools: duplicates, photos and videos, verifying a copy, file list; their screen |
| `MedyaBilgisi.cs`, `PdfSayfasi.cs` | Audio, video and property list information; first page of a PDF |
| `KomutSatiri.cs` | The command line tool `mwdb.exe`, built from the same files |
| `Pencere.cs`, `PencereEk.cs`, `Gorunum.cs`, `Arayuz.xaml` | Window, themes, layout |
| `Dil.cs`, `Ayarlar.cs` | English texts, settings |
| `setup/` | Installer and uninstaller. The setup file carries the program inside and installs to Program Files, where ordinary programs cannot replace it |

## How a write stays safe

1. File contents go to free blocks first. Nothing on the disk refers to them yet. After a pause of half a second or more,
   the volume header is compared with the disk before anything is written: the PC may have slept meanwhile. When the
   directory must grow, its new blocks are also cleared here, before the commit; the header is compared every time first.
2. Changes to the disk's own structures collect in memory.
3. The volume header and the old version of every changed sector are compared with the disk. A difference means that
   someone else changed the disk, and nothing is written.
4. The old and new versions are saved in a recovery record on the PC and flushed.
5. The volume header is marked as being written. The sectors are written to the Mac disk, flushed and read back.
6. The final header is written and the record is deleted. Only now does File Explorer hear that its file is saved.
   An empty file is confirmed earlier, because Windows sends every new file empty first; it is written with its contents,
   when it is closed, or within a few seconds.

If the connection is lost before step 4, the disk is unchanged. After step 4, opening the disk again completes the
change. A record is applied only to the volume it belongs to and only if its checksum is right. The power-loss test
interrupts every write step, half of them in the middle of a write, and requires the old or the new state, never a mix.
A second one (`SafetyTests power`) imitates the write cache of a disk: what was not flushed is lost or arrives in random order.

## FileVault

Apple's published reference describes where the key bags are, their entries and how each block is encrypted. It does not
describe everything. These parts follow common knowledge about other readers and could be wrong for some disks: the
inner layout of the key records, the use of the container or volume UUID as the key of a key bag, PBKDF2-HMAC-SHA256, and the
shorter keys of volumes converted from Core Storage. A wrong guess about the keys ends in "wrong password", because
the key unwrapping (RFC 3394) has its own check. Metadata blocks have a checksum too. The contents of files do not: if a
guess about how they are encrypted were wrong, for example which number belongs to a block, files could be copied
with wrong contents and without an error.

PBKDF2, key unwrapping and AES-XTS are tested with published vectors. The encrypted images come from our own generator.

## Updates

The program cannot replace itself while it runs. It downloads the setup file, closes normally, and starts
`setup /update <process id>` as its last step. The setup waits for that process, replaces the files one by one, each through a
temporary file, and opens the program. If something fails, its window appears and explains it. `Installer.IsDowngrade` stops
older versions. Draft releases are not in the public list, so users see a version only after it was published.

## DMG checksums

Every part of a DMG has a CRC-32. Parts marked "ignore" have no defined content, so it is not certain that the checksum
counts them as zeros. The program tries exactly that. A match proves the contents; a mismatch in such a part proves nothing and
is reported as "could not be checked". Without "ignore" parts a mismatch means a damaged file.

## Rescue copy

The map lists what is still missing, with a level: 0 not tried, 1 and 2 failed in large and medium steps, 3 failed as a
single sector, 4 one more try. When the disk disconnects, the block being read moves one level up, so every new attempt gets
further. Before a copy is continued, partition tables, volume headers, the APFS checkpoint area and 64 places that were
already copied are compared with the disk.

## How it is tested

`FormatTests` covers the decoders and key records, `CopyTests` sync, tools and rescue copies, and `cli_test.py` runs `mwdb.exe`.
`extras_make.py` makes images with things that must be reported: Mac-only data, a disk that was not ejected, DMG files with
wrong or unusable checksums. `console_test.py` types a password on a console without a window.

The generators in `tests/` build disk images byte by byte and record the expected contents. They share no code with the
program. `denetle.py` is a separate structure checker that acts as referee after every write test. Both were written
from the same understanding of the formats as the program, so a misunderstanding could be present on both sides. Only
real Mac disks can rule that out. `.github/workflows/macos.yml` is a step towards that: macOS makes the images, and its own
`fsck_hfs` checks what was written to them.

## Glossary

| Turkish | English | | Turkish | English |
|---|---|---|---|---|
| Ağaç, düğüm | tree, node | | Kaynak | source (disk or image) |
| Ara | find | | Kayıt | record |
| Bağla, ayır | mount, unmount | | Kilit | lock |
| Birim | volume | | Klasör | folder |
| Bölüm | partition | | Konum | location |
| Boyut | size | | Kopyala | copy |
| Çatal | fork | | Kök | root |
| Denetle | check | | Öğe | item (file or folder) |
| Dosya | file | | Parça | extent |
| Gez, git | browse, go | | Pencere | window |
| Hata | error | | Sil | delete |
| İçerik | contents | | Sürücü | drive |
| İptal | cancel | | Yazıcı | writer |
