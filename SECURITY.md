# Security

## Reporting a problem

Please use **Report a vulnerability** on the repository's *Security* tab instead of a public issue. If that button is
missing, open an issue that only asks for a private contact, without details. Only the newest release receives fixes.

A bug that can damage data on a disk is treated with the same urgency as a vulnerability.

## What the program can do

It runs as administrator because Windows does not allow raw disk access otherwise. With those rights it:

- reads disks, and writes to an HFS+ partition only after you turn on **Writing**, with one exception: a write that was
  interrupted earlier is completed from its recovery record when the disk is opened. Writes outside the partition are blocked;
- keeps recovery records and settings in `%LOCALAPPDATA%\MacWinDiskBridge`. Files that File Explorer could not add to the
  Mac disk are kept there too, in `not-copied`, unencrypted, until you delete them;
- while a drive is mounted, raises two WebClient limits in the registry (`FileSizeLimitInBytes` and
  `FileAttributesLimitInBytes` under `HKLM\SYSTEM\CurrentControlSet\Services\WebClient\Parameters`). It does not ask first.
  They apply to the whole PC. The old values are kept in `HKLM\SOFTWARE\MacWinDiskBridge` and put back when the last drive
  is unmounted, at the next start after a crash, or when the program is removed. Nothing is changed while another WebDAV
  drive is connected;
- starts the WebClient service when you mount a drive, and restarts it when the limits change;
- opens FileVault volumes with a password or recovery key that you type. Neither is written to the disk, to settings or to a
  message. The program overwrites its own copies after use; copies made inside Windows, .NET or a script that pipes the
  password are outside its control. The decrypted volume can be read by other programs while it is mounted as a drive;
- reads a whole disk for a rescue copy, and writes only to the image, its `.map` and its `.sha256` file.

It collects no data and makes no internet connections, with one exception that is **off by default**: if you turn on
*Check for new versions*, it reads the public release list of this project from `api.github.com` at most once a day,
counting failed attempts. The request contains no information about you, the PC or the disks. Nothing is downloaded or installed.

## Design notes

- The drive letter is served on `localhost` only, under a random 128-bit key that changes every time. Other programs
  running under your account can read the mounted drive, as with any other drive.
- Data on the disk is treated as untrusted. File names are made safe before they reach Windows, and damaged structures
  must end in an error message, not a crash. The test suite checks this with randomly damaged images.
- Only one copy of the program runs per Windows session. Another Windows user who is signed in at the same time can start
  a second one.
- A disk that stays mounted after you open another one is read-only. If you only close the window and chose to keep drives
  mounted, the current drive stays writable if **Writing** was on.
- Previews are decoded by the image codecs of Windows inside the elevated program. The first page of a PDF is drawn by Windows
  too, but only after you press the button. Turn the info panel off
  when looking at a disk you do not trust.
- **Open** works only for documents and media, never for programs, scripts or archives. The temporary copy is marked as coming
  from elsewhere and is opened with your normal rights, not as administrator.
- `mwdb.exe` runs with the rights of the prompt it is started from. Control characters in names from the disk are not printed.
- Recovery records are protected against corruption, not against tampering by someone who already controls your
  Windows account.
