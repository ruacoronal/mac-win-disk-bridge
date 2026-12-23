# Contributing

Issues and pull requests are welcome in English or Turkish.

## Most wanted

1. **Results from real disks.** Which macOS version formatted the disk, HFS+ or APFS, and what worked. Add the text from
   *More actions > About and shortcuts > Copy diagnostics*. It contains no file or disk names.
2. After writing to HFS+, the result of First Aid on a Mac. Use a disk you can afford to lose.
3. Whether a FileVault volume, a snapshot or a DMG made by macOS opens. Never send the password.
4. Small sample images that contain no personal files.

Never attach an image or a screenshot of a disk with private data.

## Changing the code

1. Run `.\tests\run-tests.ps1` before opening a pull request. Changes to `Yazici.cs` or `AgacYazma.cs` need the full run,
   not `-Quick`.
2. The compiler is the one in Windows, so the code must stay within **C# 5**: no `$""`, `?.`, `nameof` or `out var`.
   Warnings are errors.
3. Do not add dependencies or downloads. The program should remain one file that anyone can build offline.
4. Interface texts are written in Turkish and translated in `Dil.cs`. `tests/check_translations.py` fails when one is missing.
5. A new write operation needs a random test and must survive the power-loss test.
6. Do not copy code from other products, or from projects whose license does not allow it here.

Identifiers and comments are in Turkish. [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) has a map of the files and a
glossary. New code may use English names.

Be kind and assume good intent. Maintainers may remove comments that insult or harass others.
