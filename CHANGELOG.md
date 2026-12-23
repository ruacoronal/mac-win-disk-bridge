# Changelog

Versions follow [Semantic Versioning](https://semver.org). Until 1.0, on-disk writing is considered experimental.

## 0.9.0 (beta) - 2026-12-23

The code that writes to HFS+ is unchanged.

### Added
- **Updates with one click.** The program looks for a new version once a day, shows it, and after a click downloads, verifies
  and installs it and opens again. The first version that can update itself is this one; it has to be installed by hand.
  The portable version opens the releases page instead.
- **Windows disks in the same window:** NTFS, FAT32, exFAT, ReFS, DVDs and mounted ISO files. Browse, preview, search, use the
  tools, copy, and with **Writing** turned on add, rename and delete. Deleted items go to the Recycle Bin where there is one.
  Windows itself reads and writes these disks; the program does not touch the raw partition.
- The folders of Windows and of programs, user profiles, system files and partitions without a letter cannot be changed.

### Changed
- Looking for new versions is now on unless you turn it off under *More actions*. See [SECURITY.md](SECURITY.md).

## 0.8.1 (beta) - not published separately

Fixes for the features of 0.8.0, found in a review. The code that writes to HFS+ is unchanged.

### Fixed
- Mac-only data that stays behind (resource forks, tags, Finder information) is now listed by sync, by collecting photos and
  by `mwdb copy`, which then ends with exit code 4. Before, only an ordinary copy in the window listed it.
- Verifying a copy says "The file contents are identical" instead of "complete", and lists what it did not compare. A file
  whose whole content is in the resource fork is reported as different, because its copy is empty.
- Folders more than 200 levels deep are reported as not copied. Before, they were only listed as skipped, or not at all.
- A target folder is refused if Windows cannot tell where it really is, or if it is on a drive letter that the program has
  given to a Mac disk. An ordinary copy in the window now checks the target too.
- Rescue copy: a place at which the disk disconnects no longer stops every attempt at the same point. The copy goes on
  behind it and tries it again at the end.
- Rescue copy: a copy is not continued if the disk has changed since it was started.
- A DMG whose checksum cannot be checked is no longer called healthy. If only some parts can be checked, their number is shown.
- `mwdb` shows the warnings about a disk that the window shows, also in JSON.
- A crafted property list could use gigabytes of memory in the preview.
- A password typed into `mwdb` is no longer visible.

### Changed
- Opening a DMG, a FileVault volume or a snapshot shows one line saying that these were tested only with our own images.

## 0.8.0 (beta) - not published separately

Everything added here only reads the Mac disk. The code that writes to HFS+ is the same as in 0.7.0.

### Added
- APFS volumes encrypted with FileVault open read-only with their password or recovery key. The password is asked for in the
  window, never stored, and never part of a message. Volumes tied to the hardware of a Mac are recognized and explained.
- APFS snapshots can be browsed, and files copied from them.
- Compressed disk images (DMG): zlib, bzip2, LZFSE, LZMA and ADC, read-only. Checking the disk structure also checks the
  checksums inside the image where that is possible. Encrypted, sparse and split images are recognized and explained.
- Sync a folder to the PC: only new and changed files, after a preview. Nothing is deleted on the PC. The old version of
  a changed file is kept in `_DiskBridge-old`. Syncing again continues where it stopped.
- Rescue copy of a whole disk or partition to an image file. Unreadable places are skipped, tried again in smaller steps and
  listed in a map beside the image. It can be stopped and continued, and ends with a SHA-256 value. A target on the same disk
  is refused.
- **Tools** button (Ctrl+T) with everything that works on a folder or the whole disk. New there: collect photos and videos
  into folders by year and month, find duplicate files, verify a copy on the PC file by file, save a file list as CSV.
- Disk usage map, the largest files, and a search filter for type, size and date.
- Previews: property lists, the first page of a PDF (only after you ask), HEIC if Windows has the codecs, and length, size
  and format of audio and video files.
- `mwdb.exe`, a command line tool for scripts: list, copy and check. It never writes to the Mac disk.

### Not confirmed on data from macOS
- FileVault, snapshots and DMG files were tested only with images from this project's own generators. The encryption
  methods themselves are also checked against published test vectors.

## 0.7.0 (beta) - not published separately

### Fixed, data safety
- Enabling writing no longer trusts data read earlier. The disk's identity and header are compared again. Before the
  directory and other structures of the volume are changed, the old content of each changed sector is compared with the
  disk. Contents of new files go to free space; before them, the header is compared again if half a second or more has passed.
  It is always compared before the directory is enlarged and before each group of changes is written.
- File Explorer is told "saved" only after a file with contents, a folder or a move is on the disk. An empty file follows
  when it is closed or within a few seconds.
- If a file with contents is refused or fails, File Explorer may already have deleted the original. Its contents are now
  kept on the PC, in `%LOCALAPPDATA%\MacWinDiskBridge\not-copied`. The window shows where; if it is hidden, the tray icon
  shows a notification. If the file cannot get its own name there, it stays under a temporary one ending in `.part`. Nothing
  can be kept if the PC has no room or the transfer itself breaks off; the message says so. Files left there by a crash are
  mentioned at the next start and never deleted by the program.
- Turning writing off asks first if a file on the drive is open for writing.
- Writing to one partition no longer changes how another partition of the same disk is read.
- Uploading several files at once to a disk image could write during a flush. They now wait for each other.
- Replacing a file by moving another one over it is one operation. A refused move leaves the target untouched.
- An interrupted write now also marks the volume as inconsistent, so macOS and this program on another PC notice it.
  Recovery records of 0.6.1 are still completed. If one no longer fits the disk, it is set aside and the window recommends
  First Aid on a Mac.
- Copies made in the program's window to the Mac disk are read back and compared with SHA-256, like copies to the PC. Files
  added through File Explorer are not.
- When the cable is pulled during a copy, the summary no longer counts files that did not reach the disk.
- On disks with 4096-byte sectors, writing is refused if the partition does not end at a sector boundary. It could stop
  halfway, and the disk then no longer opened on that PC.
- Resource forks and attributes that a copy leaves out are listed in the summary. They can be saved as `._` files.
- With the window hidden, the tray icon also tells when sleep has closed writing or the open disk is gone.
- Pulling out the disk closes writing. Sleep closes it too, also during a copy, which then stops. Windows allows about two
  seconds for this; if the disk is slower, writing is closed after waking up.
- Only one copy of the program runs per Windows session.
- The WebClient limits are restored after a crash and on removal, and not while another session still has a drive.

### Added
- LZVN and LZFSE compressed files can be read, on HFS+ and APFS.
- HFS+ disks that were not ejected properly: the latest changes are read from the journal, in memory only. If more than
  128 MB would be needed, or the volume cannot be opened with them, it opens without them and with a warning.
- Several disks can be mounted at once. Those in the background are read-only.
- Options, all off by default: mount disks automatically (read-only), keep drives mounted when the window closes, check for new versions.
- High contrast colors, names for screen readers, sharp display on several monitors with different scaling.
- The installer warns before replacing a newer version.
- A workflow that checks written images with Apple's `fsck_hfs` (not run yet).

### Fixed, other
- Mounting could fail with "The drive connection could not be started" when Windows had reserved the chosen range of ports.
- If a different `._` file is already in the target folder, it is kept and the missing Mac information is listed.

### Changed
- Drive letters are behind an interface. [docs/WINFSP.md](docs/WINFSP.md) describes a possible second backend.

## 0.6.1 (beta) - 2026-12-22

First published version.

### Fixed
- File Explorer now opens the mounted drive with normal rights. It was started as administrator, where Windows does not
  show the drive letter.
- Letters used by the desktop session are recognized, and dead letters left by a crash are removed.

### Changed
- Mounting is one click: no letter menu and no question about the Windows file size limit. The limit is raised only
  while a drive is mounted.
- Unmounting asks only if a file on the drive is open for writing. The warning about writing is shown once.

## 0.6.0 - not published

### Added
- APFS volumes, read-only: clones, sparse files, hard links, zlib-compressed files.
- New window: sidebar, dark theme, breadcrumb, back and forward, sorting, dialogs inside the window.
- Info panel with image and text previews and folder sizes.
- Search across the whole disk.
- Copies are read back and compared with SHA-256 (can be turned off).
- Documents and media open from a temporary read-only copy, without administrator rights.
- About dialog with diagnostics that contain no file or disk names.
- One-click installer with Start menu and desktop shortcuts and removal from Windows Settings; the portable file remains.
- One-command test suite, independent structure checker, automatic builds.

### Changed
- The program is now called Mac+Win Disk Bridge (previously DiskKöprü). Settings start fresh; interrupted writes left by
  the older version are still found and completed.

## 0.4.0

- Mount as a drive letter, unmount, safe eject, disk check.

## 0.3.0

- Writing to HFS+ with a recovery record, English interface.

## 0.2.0

- First Windows program: browse HFS+ disks and copy files to the PC.
