<p align="center"><img src="assets/logo.png" width="112" alt="Mac+Win Disk Bridge logo"></p>
<h1 align="center">Mac+Win Disk Bridge</h1>
<p align="center">Open Mac disks (HFS+ and APFS) on Windows. One-click setup or a single portable file. No driver.<br>
<a href="README.tr.md">Türkçe</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="docs/ARCHITECTURE.md">How it works</a> · <a href="SECURITY.md">Security</a></p>

![Browsing an APFS disk with a photo preview](docs/light.png)

> [!WARNING]
> **This is beta software.** It has been tested only on disk images made by its own test suite. APFS reading has not
> been confirmed on a disk formatted by macOS, and HFS+ writing has not been confirmed on a real Mac.
> Do not enable writing on a disk whose important files are not backed up elsewhere.

## Features

| | HFS+ / HFSX | APFS |
|---|---|---|
| Browse, preview, search the whole disk | Yes | Yes |
| Copy to the PC, verified with SHA-256 | Yes | Yes |
| Mount as a drive letter in File Explorer | Yes | Yes, read-only |
| Check the disk structure (no repair) | Yes | Yes |
| Add, rename, replace, move and delete files | Yes, off by default | No, on purpose |

Also: raw disk images, safe eject, light and dark themes, English and Turkish.

## Install

Download one of these from [Releases](https://github.com/ruacoronal/mac-win-disk-bridge/releases):

- **`MacWinDiskBridge-Setup.exe`**: run it and choose **Install**. It adds the program to the Start menu and, if you
  like, the desktop. Remove it later from Windows *Settings > Apps*.
- **`MacWinDiskBridge.exe`**: the portable version. Run it from anywhere, nothing is installed.

Removing the program keeps your settings and the recovery records of interrupted disk writes in
`%LOCALAPPDATA%\MacWinDiskBridge`.

For scripts, from an administrator prompt: `MacWinDiskBridge-Setup.exe /quiet [/nodesktop]`, or `/uninstall /quiet` to remove.

## Use

1. Start the program and accept the administrator prompt. Windows requires it for reading disks directly.
2. A connected Mac disk opens by itself, read-only.
3. Select files and choose **Copy selected**, or choose **Mount as drive**.

If Windows offers to format the disk, choose **Cancel**. If the disk has its own password lock, unlock it first.

The program is not code-signed, so Windows may show an "unknown publisher" warning. You can build it yourself with one
command, see below.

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

By default Windows refuses files over 50 MB on such drives. While a drive is mounted the program raises that
system-wide limit to 4 GB, and puts the old value back when you unmount. This restarts the WebClient service, so it is
skipped if you have other WebDAV drives connected. Copy larger files from the program's own window.

## Limits

- Not supported: FileVault and other encrypted volumes, Core Storage, Fusion Drive, the old HFS format, compressed DMG files.
- The sealed macOS system volume is skipped. Your own files are on the *Data* volume, which opens.
- Files compressed with LZVN or LZFSE (mostly macOS system files) cannot be read yet.
- Symbolic links, tags, permissions and resource forks are not copied.
- Hard links, Time Machine backups, locked files and system items cannot be changed.

## Build and test

Windows 10 or 11 already contains the compiler:

```powershell
.\build.cmd
```

The results are `dist\MacWinDiskBridge.exe` and `dist\MacWinDiskBridge-Setup.exe`. The tests also need Python 3.9 or newer and never write to a physical disk:

```powershell
.\tests\run-tests.ps1 -Quick
```

Without `-Quick` they also cut the connection at every single write step and check that the disk recovers.

## Contributing

Reports from real Mac disks are the most useful contribution right now. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE). Written from public descriptions of the file systems; it contains no code from other products.
This project is independent and is not affiliated with or endorsed by Apple, Microsoft or Paragon Software. Mac, macOS
and Windows are trademarks of their respective owners and are used here only to describe compatibility.
