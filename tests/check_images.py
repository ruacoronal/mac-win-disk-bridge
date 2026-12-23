"""Independent referee: checks the HFS+ structure of every .img and .sparse in a folder.

Shares no code with the program. Usage: python tests/check_images.py <folder>
"""
import glob
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import denetle  # noqa: E402
import sparse_make  # noqa: E402

bozuk = 0
dosyalar = sorted(glob.glob(os.path.join(sys.argv[1], "*.img")) + glob.glob(os.path.join(sys.argv[1], "*.sparse")))
for f in dosyalar:
    if f.endswith(".sparse"):
        v = sparse_make.oku(f)
    else:
        with open(f, "rb") as d:
            v = d.read()
    # The volume starts at the front, at sector 2048 (MBR) or where the GPT generator puts it.
    bas = next((b for b in (0, 2048 * 512, 64 * 512) if v[b + 1024:b + 1026] in (b"H+", b"HX")), None)
    s = ["no HFS+ volume found"] if bas is None else denetle.birim_denetle(v, bas)
    if s:
        bozuk += 1
        print(os.path.basename(f), len(s), s[:3])
print(f"{len(dosyalar)} images checked, {bozuk} damaged")
sys.exit(1 if bozuk or not dosyalar else 0)
