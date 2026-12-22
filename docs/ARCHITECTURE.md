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
```

| File | Purpose |
|---|---|
| `Kaynak.cs` | Disks and images, sector-aligned access, MBR/GPT/APM partitions, volume locking |
| `Birim.cs` | Common interface of a volume; transparent file compression |
| `HfsPlus.cs`, `Apfs.cs` | The two readers |
| `Yazici.cs`, `AgacYazma.cs` | HFS+ writer, structure check, recovery records, B-tree changes |
| `Surucu.cs` | WebDAV server on localhost, drive letters, starting programs with normal rights, eject |
| `Kopyalayici.cs` | Copying to the PC, safe file names, verification |
| `Inceleme.cs` | Whole-disk search, previews, opening documents |
| `Pencere.cs`, `Gorunum.cs`, `Arayuz.xaml` | Window, themes, layout |
| `Dil.cs`, `Ayarlar.cs` | English texts, settings |
| `setup/` | Installer and uninstaller. The setup file carries the program inside and installs to Program Files, where ordinary programs cannot replace it |

## How a write stays safe

1. File contents go to free blocks first. Nothing on the disk refers to them yet.
2. Changes to the disk's own structures collect in memory.
3. The old and new version of every changed sector is saved in a recovery record on the PC and flushed.
4. The sectors are written to the Mac disk, flushed and read back.
5. The record is deleted.

If the connection is lost before step 3, the disk is unchanged. After step 3, opening the disk again completes the
change. A record is applied only to the volume it belongs to and only if its checksum is right. The power-loss test
interrupts every write step, half of them in the middle of a write, and requires the old or the new state, never a mix.

## How it is tested

The generators in `tests/` build disk images byte by byte and record the expected contents. They share no code with the
program. `denetle.py` is a separate structure checker that acts as referee after every write test. Both were written
from the same understanding of the formats as the program, so a misunderstanding could be present on both sides. Only
real Mac disks can rule that out.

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
