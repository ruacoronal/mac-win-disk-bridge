"""Fills a mounted volume with test files, or lists a volume in the format that ReadTests compares with.

  content.py fill <mount point>
  content.py list <mount point> <volume name>        JSON on standard output
  content.py compare <mount point> <json file>       exit code 1 if anything differs
  content.py samples <folder>                        files for the packing test
"""
import hashlib
import json
import os
import random
import subprocess
import sys
import unicodedata


def fill(m):
    r = random.Random(11)
    os.makedirs(f"{m}/Belgeler/iç ğüşİ 日本 😀")
    for name, data in (("big.bin", r.randbytes(9_000_001)), ("empty", b""), ("block", r.randbytes(8192))):
        with open(f"{m}/Belgeler/{name}", "wb") as f:
            f.write(data)
    with open(f"{m}/Belgeler/iç ğüşİ 日本 😀/şarkı.txt", "w", encoding="utf-8") as f:
        f.write("merhaba\n" * 100)
    os.mkdir(f"{m}/many")
    for i in range(1500):
        with open(f"{m}/many/file {i:05d} {'x' * (i % 60)}.txt", "wb") as f:
            f.write(b"y" * (i % 7 * 11))
    for i in range(0, 1500, 3):                         # holes in the index and in the free space
        os.remove(f"{m}/many/file {i:05d} {'x' * (i % 60)}.txt")
    os.link(f"{m}/Belgeler/block", f"{m}/hard link")
    os.symlink("Belgeler", f"{m}/symlink")
    with open(f"{m}/extras", "wb") as f:
        f.write(b"data")
    with open(f"{m}/extras/..namedfork/rsrc", "wb") as f:
        f.write(r.randbytes(70000))
    subprocess.run(["xattr", "-w", "com.example.note", "merhaba", f"{m}/extras"], check=True)


def contents(m):
    s = {}
    for d, dirs, files in os.walk(m):
        rel = unicodedata.normalize("NFC", d[len(m):])
        for n in sorted(dirs + files):
            p, r = os.path.join(d, n), rel + "/" + unicodedata.normalize("NFC", n)
            if os.path.islink(p):
                s[r] = "BAG"
            elif os.path.isdir(p):
                s[r + "/"] = ""
            else:
                with open(p, "rb") as f:
                    b = f.read()
                s[r] = f"{len(b)} {hashlib.sha256(b).hexdigest()}"
    return s


def compare(m, path):
    with open(path, encoding="utf-8") as f:
        want = next(iter(json.load(f).values()))
    have = contents(m)
    diff = sorted(set(want.items()) ^ set(have.items()))
    print(f"{len(have)} items, {len(diff)} differences")
    for x in diff[:10]:
        print("  ", x)
    return bool(diff)


def samples(d):
    r = random.Random(5)
    os.makedirs(d)
    words = [bytes(r.choices(b"abcdefghijklmnop", k=r.randint(2, 9))) for _ in range(400)]
    for name, b in (("text", b" ".join(r.choices(words, k=30000))), ("zeros", bytes(200000)), ("random", r.randbytes(70000)),
                    ("short", b"abcabcabc" * 9), ("mixed", b"".join(r.randbytes(500) + b"q" * 900 for _ in range(150)))):
        with open(f"{d}/{name}", "wb") as f:
            f.write(b)


if __name__ == "__main__":
    a = sys.argv
    if a[1] == "fill":
        fill(a[2])
    elif a[1] == "list":
        json.dump({a[3]: contents(a[2])}, sys.stdout, ensure_ascii=False)
    elif a[1] == "compare":
        sys.exit(compare(a[2], a[3]))
    else:
        samples(a[2])
