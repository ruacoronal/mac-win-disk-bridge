# Security

## Reporting a problem

Please use **Report a vulnerability** on the repository's *Security* tab instead of a public issue. If that button is
missing, open an issue that only asks for a private contact, without details. Only the newest release receives fixes.

A bug that can damage data on a disk is treated with the same urgency as a vulnerability.

## What the program can do

It runs as administrator because Windows does not allow raw disk access otherwise. With those rights it:

- reads disks, and writes to an HFS+ partition only after you turn on **Writing**. Writes outside that partition are blocked;
- keeps recovery records and settings in `%LOCALAPPDATA%\MacWinDiskBridge`;
- changes the WebClient file size limits in the registry, only if you agree;
- starts the WebClient service when you mount a drive.

It makes no internet connections and collects no data.

## Design notes

- The drive letter is served on `localhost` only, under a random 128-bit key that changes every time. Other programs
  running under your account can read the mounted drive, as with any other drive.
- Data on the disk is treated as untrusted. File names are made safe before they reach Windows, and damaged structures
  must end in an error message, not a crash. The test suite checks this with randomly damaged images.
- Previews are decoded by the image codecs of Windows inside the elevated program. Turn the info panel off when
  looking at a disk you do not trust.
- **Open** works only for documents and media, never for programs, scripts or archives. The temporary copy is marked as coming
  from elsewhere and is opened with your normal rights, not as administrator.
- Recovery records are protected against corruption, not against tampering by someone who already controls your
  Windows account.
