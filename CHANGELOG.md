# Changelog

Versions follow [Semantic Versioning](https://semver.org). Until 1.0, on-disk writing is considered experimental.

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
