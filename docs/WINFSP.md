# Design: a WinFsp backend for drive letters

Status: **design only**. Nothing here is built, installed or downloaded by the project.

## Why

Drive letters use the WebDAV client of Windows. It needs no driver, but it has limits that the program cannot remove:

| | WebDAV (today) | WinFsp |
|---|---|---|
| Largest file | 4 GB, after changing a system-wide setting | No limit |
| Opening a file | The whole file is downloaded to a Windows cache first | Reads only what is asked for |
| "Saved" means | The upload has finished; some programs do not wait for it | The write itself has finished |
| Free space and file attributes | Approximate | Exact |
| Installation | None | A signed third-party driver, installed by an administrator |

The last row is the reason to keep WebDAV as the default.

## Where it fits

`Katman.cs` separates the window from the backend:

- `ISurucuKatmani.Bagla(volume, writer, letter)` mounts a volume and returns an `ISurucu`.
- `ISurucu` has the letter, a change counter, two error events, `Ayir(force)` and `Dispose`.
- `writer` is a function. While it returns `null`, the drive is read-only and must refuse changes.

A `WinFspKatmani` implements the same two interfaces. The window needs one change: choose the backend at start.

## Finding WinFsp

1. Use it only if the user installed it and turned it on in the program. Never offer to download it.
2. Read the install folder from `HKLM\SOFTWARE\WOW6432Node\WinFsp`, value `InstallDir`.
3. Load `winfsp-x64.dll` from exactly that folder with a full path. The program runs as administrator, so the normal DLL
   search order must not be used. Check that the file has a valid signature and that only administrators can change the folder.
4. If any step fails, use WebDAV and say so in the window.

The native interface is called through P/Invoke, so the program stays one file without a build dependency. Before writing
code, check the WinFsp license terms for programs under the MIT license.

## Mapping

| WinFsp callback | Program |
|---|---|
| `GetVolumeInfo` | `Birim.Boyut`, `Birim.Bos`, or the writer's `KullanilabilirBayt` |
| `Open`, `GetFileInfo`, `ReadDirectory` | `Birim.Ara`, `Birim.Listele`; names through the same rules as `DavSunucu` |
| `Read` | `Birim.Icerik(item, offset, length)` |
| `Create` (folder) | `HfsYazici.KlasorAc` |
| `Rename` | `HfsYazici.Tasi(item, folder, name, replace)`, one operation also when a target exists |
| `CanDelete`, `Cleanup` | `HfsYazici.SilmeyiDenetle`, then `Sil` |
| `Write`, `Overwrite`, `SetFileSize` | see below |
| `Flush`, and `Cleanup` of a changed file | `HfsYazici.Bitir` before returning success |

### Writes in the middle of a file

The writer only replaces whole files, which is what makes its commit simple to reason about. The backend keeps that rule:

1. The first change copies the file to a temporary file on the PC, in a folder only this user can read.
2. Reads and writes of that handle go to the temporary file.
3. `Flush` and `Cleanup` write it back with `DosyaYaz(replace: true)` and `Bitir`, and only then report success.

Large files therefore cost temporary space. Writing in place would need a new kind of commit and is out of scope.

## Safety rules that must not change

- One writer per program. Drives in the background are read-only.
- Success is reported only after `Bitir`.
- Lock order: the handle's own lock first, then `Birim.Kilit`. Never the other way round.
- On `Hata`, the drive is unmounted by force and every open handle fails.

## Tests before it could be offered

1. `WindowTests` already runs the window against a fake `ISurucuKatmani`.
2. The cases of `SafetyTests rules` for uploads, renames and refused moves, repeated through the WinFsp callbacks without
   mounting anything.
3. The power-loss test with writes that come through the callbacks.
4. On a separate test PC only: the file system test program that comes with WinFsp, and removal of the disk while files are open.
