<p align="center"><img src="assets/logo.png" width="112" alt="Mac+Win Disk Bridge logo"></p>
<h1 align="center">Mac+Win Disk Bridge</h1>
<p align="center">Open Mac disks (HFS+ and APFS) on Windows, next to your Windows disks. One-click setup or a single portable file. No driver.<br>
<a href="README.tr.md">Türkçe</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="docs/ARCHITECTURE.md">How it works</a> · <a href="SECURITY.md">Security</a></p>

![Browsing an APFS disk with a photo preview](docs/light.png)

> [!WARNING]
> **This is beta software.** It has been tested only on disk images made by its own test suite. APFS reading has not
> been confirmed on a disk formatted by macOS; that includes FileVault and snapshots. HFS+ writing has not been confirmed on a real Mac.
> Do not enable writing on a disk whose important files are not backed up elsewhere.

## Features

| | HFS+ / HFSX | APFS |
|---|---|---|
| Browse, preview, search the whole disk | Yes | Yes |
| Copy to the PC, verified with SHA-256 | Yes | Yes |
| Mount as a drive letter in File Explorer | Yes | Yes, read-only |
| Check the disk structure (no repair) | Yes | Yes |
| Open FileVault volumes with the password or recovery key | No | Yes, read-only |
| Browse snapshots | - | Yes |
| Sync a folder to the PC, rescue copy, disk usage map | Yes | Yes |
| Collect photos and videos, find duplicates, verify a copy, file list (CSV) | Yes | Yes |
| Add, rename, replace, move and delete files | Yes, off by default | No, on purpose |

**Windows disks** (NTFS, FAT32, exFAT, ReFS, DVDs and mounted ISO files) open in the same window. With **Writing** on you can add,
rename and delete files there too. Disks with another file system, such as Linux ext4, are listed but cannot be opened.

Also: one-click updates, several disks at once, raw and compressed disk images (DMG), a command line tool for scripts, safe eject, light, dark and high contrast colors, English and Turkish.

## Install

Download one of these from [Releases](https://github.com/ruacoronal/mac-win-disk-bridge/releases):

- **`MacWinDiskBridge-Setup.exe`**: run it and choose **Install**. It adds the program to the Start menu and, if you
  like, the desktop. Remove it later from Windows *Settings > Apps*.
- **`MacWinDiskBridge.exe`**: the portable version. Run it from anywhere, nothing is installed.
- **`mwdb.exe`**: the command line tool. The setup installs it too, in the folder of the program.

Removing the program keeps `%LOCALAPPDATA%\MacWinDiskBridge`. It holds your settings, the recovery records of interrupted
disk writes and, in `not-copied`, files that could not be added to a Mac disk. Check that folder before deleting it.

For scripts, from an administrator prompt: `MacWinDiskBridge-Setup.exe /quiet [/nodesktop]`, or `/uninstall /quiet` to remove.

## Use

1. Start the program and accept the administrator prompt. Windows requires it for reading disks directly.
2. A connected Mac disk opens by itself, read-only.
3. Select files and choose **Copy selected**, or choose **Mount as drive**.

If Windows offers to format the disk, choose **Cancel**. If the disk has its own password lock (a feature
of the drive, not FileVault), unlock it first.

The program is not code-signed, so Windows may show an "unknown publisher" warning. You can build it yourself with one
command, see below.

### Updates

An installed copy looks for a new version once a day and shows a bar when there is one. **Update** downloads the setup file,
compares it with the checksum of the release, closes the program, installs and opens it again. Mounted drives are unmounted
first. The portable version only opens the releases page. Turn the daily check off under *More actions*.

### Windows disks

Choose a disk under *Windows disks* in the sidebar. Windows itself does the reading and writing. Existing files are never
replaced; a new file with the same name gets a number. Deleted items go to the Recycle Bin, or are gone for good on drives
without one; the question says which. The folders of Windows and of programs, user profiles and system files cannot be
changed, because the program runs as administrator. Partitions without a drive letter are read-only. Sync and photo
collection copy only the contents of files, without the "from the internet" mark.

### Tools

The **Tools** button (Ctrl+T) works on the selected folder, or on the open one if nothing is selected. Every tool only reads the disk.

- **Collect photos and videos** copies them into folders by year and month. The capture date comes from the photo; videos and
  photos without one use the file date. A photo that is already there is not copied again. In a Photos library only the
  originals are taken.
- **Verify a copy** compares the contents of every file with the copy on the PC. Symbolic links are not compared. They are
  listed, and so is Mac-only information that the copy does not have.
- **Find duplicate files** lists files with identical contents. It deletes nothing.
- **Save a file list** creates a CSV file with path, kind, size and date.

### FileVault, snapshots, sync and rescue

- **FileVault:** a locked volume has a lock icon in the sidebar. Click it and type the password or recovery key. The program
  clears its own copies of the password and keys from memory when it is done; Windows may hold others for a while.
- **Snapshots:** *Tools > Snapshots* opens the disk as it was at that time.
- **Sync:** select a folder, then *Tools > Sync folder*. A preview shows what will be copied.
  Files are compared by size and date. Nothing is deleted on the PC, and replaced files are kept in `_DiskBridge-old`.
- **Rescue copy:** for a failing disk, make an image first and copy your files from that. *Tools > Rescue copy*
  needs room for the whole disk. Choose the same file again to continue, or to retry the unreadable places.

### Command line

```powershell
mwdb volumes disk.dmg
mwdb ls disk.dmg /Documents --recursive --json
mwdb copy disk.dmg /Documents C:\Copy
mwdb check disk.dmg
```

`mwdb --help` lists everything, including the exit codes. `copy` ends with 4 if the files were copied but Mac-only information was not. `disk:N` instead of a file opens a connected disk and needs an
administrator prompt. A password is read from standard input with `--password-stdin`, as UTF-8. If it has letters outside
English, first set `$OutputEncoding = [Text.Encoding]::UTF8` in Windows PowerShell.

### Writing to HFS+

Turn on the **Writing** switch. The disk structure is checked first, and writing stays off if anything is wrong.
Deleted files do not go to the Trash and cannot be recovered.

If the cable is pulled or the power fails during a write, **open the disk again on the same PC and Windows account
before connecting it to a Mac**. The interrupted change is then completed from a recovery record. After your first
write, run First Aid in Disk Utility on a Mac.

### Drive letters

No driver is installed. The Windows WebClient service maps the letter to a server inside the program that only accepts
connections from the same PC. Keep the program open while the drive is in use. A free letter is chosen automatically;
*More actions > Mount with another letter* lets you pick one.

If a file cannot be added through File Explorer, for example because the Mac disk is full, its contents are kept in
`%LOCALAPPDATA%\MacWinDiskBridge\not-copied`. The window shows where; if it is hidden, the tray icon shows a notification.
Delete them there when you no longer need them.

You can open another disk while a drive is mounted. The first one stays mounted, read-only, until you select it again.
Under *More actions* you can also have disks mounted automatically (read-only) or keep drives mounted when the window
closes. Both are off by default.

By default Windows refuses files over 50 MB on such drives. While a drive is mounted the program raises that
system-wide limit to 4 GB, and puts the old value back when you unmount. This restarts the WebClient service, so it is
skipped if you have other WebDAV drives connected. Copy larger files from the program's own window.

## Limits

- Not supported: Core Storage (including FileVault on HFS+), Fusion Drive, the old HFS format; encrypted, sparse and split DMG files.
- The internal disk of a Mac with a T2 or Apple chip can only be unlocked on that Mac.
- FileVault, snapshots and DMG files have been tested only with images from the project's own generators, not from macOS.
- The checksum of some DMG files cannot be checked. *Check disk* and `mwdb check` say so.
- The sealed macOS system volume is skipped. Your own files are on the *Data* volume, which opens.
- LZVN and LZFSE decompression has been tested only with data from the project's own encoder, not with files from macOS.
- Symbolic links and permissions are not copied. Resource forks and tags stay behind and are listed after every kind of copy. A file can have its whole content in the
  resource fork; its copy is then empty. For an ordinary copy in the window, *More actions* has an option that saves them as `._` files.
- If the disk was not ejected properly on the Mac, it can be read but not written.
- Hard links, Time Machine backups, locked files and system items cannot be changed.

## Build and test

Windows 10 or 11 already contains the compiler:

```powershell
.\build.cmd
```

The results are in `dist`: `MacWinDiskBridge.exe`, `mwdb.exe` and `MacWinDiskBridge-Setup.exe`. The tests also need Python 3.9 or newer and never write to a physical disk:

```powershell
.\tests\run-tests.ps1 -Quick
```

Without `-Quick` they also cut the connection at every single write step and check that the disk recovers. `-NoUi` and
`-NoMount` skip the tests that open a window off-screen or mount a real drive letter.

## Contributing

Reports from real Mac disks are the most useful contribution right now. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE). Written from public descriptions of the file systems; it contains no code from other products.
This project is independent and is not affiliated with or endorsed by Apple, Microsoft or Paragon Software. Mac, macOS
and Windows are trademarks of their respective owners and are used here only to describe compatibility.
