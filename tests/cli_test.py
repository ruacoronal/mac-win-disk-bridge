"""Runs mwdb.exe as a script would and compares its answers with the known content of the test images.

Usage: python tests/cli_test.py <mwdb.exe> <hfs folder> <apfs folder> <work folder> <folder from extras_make.py>
"""
import hashlib
import json
import os
import subprocess
import sys

exe, hfs, apfs, work, extras = (os.path.abspath(x) for x in sys.argv[1:6])
os.makedirs(work, exist_ok=True)
failed = 0


def t(name, ok):
    global failed
    failed += not ok
    print(("ok    " if ok else "FAIL  ") + name)


def run(*a, stdin=b""):
    p = subprocess.run([exe, *a], input=stdin, capture_output=True, timeout=120, creationflags=0x08000000)
    return p.returncode, p.stdout.decode("utf-8"), p.stderr.decode("utf-8")


def js(*a, **k):
    c, out, err = run(*a, "--json", **k)
    return c, json.loads(out) if out else None, err


def known(folder, name):
    with open(os.path.join(folder, name + ".json"), encoding="utf-8") as f:
        return json.load(f)


def sha(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


img = os.path.join(hfs, "gunluk.img")
before = sha(img)
name, files = next(iter(known(hfs, "gunluk").items()))
c, v, _ = js("volumes", img)
t("volumes", c == 0 and [x["name"] for x in v] == [name] and not v[0]["locked"])
c, l, _ = js("ls", img, "--recursive")
l = [x for x in l if not x["path"].startswith("/.journal")]        # not in the list of known files
t("ls: the whole volume", c == 0 and {x["path"] + ("/" if x["type"] == "folder" else "") for x in l} == set(files))
t("ls: sizes", all(x["size"] == int(files[x["path"]].split()[0]) for x in l if x["type"] == "file"))
c, l, _ = js("ls", img, "/Belgeler")
t("ls: one folder", c == 0 and {x["path"] for x in l} == {p.rstrip("/") for p in files if p.startswith("/Belgeler/") and p.count("/") == 2 and p != "/Belgeler/"})
c, out, _ = run("ls", img, "/Belgeler/büyük.bin")
t("ls: one file as text", c == 0 and out.split("\t")[1] == "900001")

to = os.path.join(work, "copy")
os.makedirs(to)
c, r, _ = js("copy", img, "/Belgeler", to)
good = all(sha(os.path.join(to, *p.strip("/").split("/"))) == files[p].split()[1] for p in files if p.startswith("/Belgeler/") and not p.endswith("/"))
t("copy: contents and summary", c == 0 and good and r["files"] == r["verified"] and not r["failed"])
c, r, _ = js("copy", img, "/Belgeler", to)
t("copy: again changes nothing", c == 0 and r["alreadyThere"] > 0 and r["files"] == 0)
t("copy: missing path", run("copy", img, "/yok", to)[0] == 1)
t("copy: missing target", run("copy", img, "/Belgeler", os.path.join(work, "nowhere"))[0] == 1)
t("copy: '..' is only a name", run("copy", img, "/../Belgeler", to)[0] == 1)
c, r, _ = js("check", img)
t("check: healthy", c == 0 and r[0]["healthy"])
c, r, _ = js("check", os.path.join(hfs, "dmg_mixed.dmg"))
t("check: compressed image", c == 0 and r[0]["name"] == "DMG" and all(x["healthy"] for x in r) and len(r) > 1)
broken = bytearray(open(os.path.join(hfs, "dmg_zlib.dmg"), "rb").read())
broken[len(broken) // 3] ^= 0x55
with open(os.path.join(work, "broken.dmg"), "wb") as f:
    f.write(broken)
t("check: damaged image", js("check", os.path.join(work, "broken.dmg"))[0] == 1)

fv = os.path.join(apfs, "filevault.img")
with open(os.path.join(apfs, "filevault.keys.json"), encoding="utf-8") as f:
    keys = json.load(f)["Gizli"]["passwords"]
want = known(apfs, "filevault")["Gizli"]
c, v, _ = js("volumes", fv)
t("locked volumes are listed", c == 0 and any(x["name"] == "Gizli" and x["locked"] for x in v))
t("locked: no password", run("ls", fv, "--volume", "Gizli")[0] == 3)
c, out, err = run("ls", fv, "--volume", "Gizli", "--password-stdin", stdin="yanlış-parola\n".encode())
t("locked: wrong password, not repeated in the message", c == 3 and "yanlış-parola" not in out + err)
for i, k in enumerate(keys):
    c, l, err = js("ls", fv, "--volume", "Gizli", "--recursive", "--password-stdin", stdin=k.encode("utf-8") + b"\r\n")
    t(f"locked: password {i + 1}", c == 0 and {x["path"] + ("/" if x["type"] == "folder" else "") for x in l} == set(want))

sn = os.path.join(apfs, "anlik.img")
c, v, _ = js("volumes", sn)
vol = v[0]["name"]
c, s, _ = js("snapshots", sn, "--volume", "1")
t("snapshots", c == 0 and len(s) == 2)
allsnap = known(apfs, "anlik")
for x in s:
    c, l, _ = js("ls", sn, "--volume", "1", "--snapshot", x["name"], "--recursive")
    t("snapshot content", c == 0 and {y["path"] + ("/" if y["type"] == "folder" else "") for y in l} == set(allsnap[vol + "@" + x["name"]]))

many = os.path.join(apfs, "cok_birim.img")
c, _, err = run("ls", many)
t("several volumes: asks which one", c == 2 and "--volume" in err)
t("volume by number", run("ls", many, "--volume", "2")[0] == 0)
for a in ([], ["bad"], ["ls"], ["ls", img, "--what"], ["ls", img, "--volume"], ["ls", "disk:x"], ["copy", img, "/"]):
    t("wrong use: " + " ".join(x if x != img else "IMG" for x in a), run(*a)[0] == 2)
t("missing file", run("ls", os.path.join(work, "none.img"))[0] == 1)
for p in ("a|b.img", "x:y:z.img", "", "con<.img"):
    c, _, err = run("ls", p)
    t("a bad path is refused cleanly: " + repr(p), c in (1, 2) and "   at " not in err and "   konum" not in err)
c, _, err = run("copy", img, "/", os.path.join(work, "a|b"))
t("a bad target is refused cleanly", c in (1, 2) and "   konum" not in err and "   at " not in err)

mac = os.path.join(extras, "macdata.img")
to = os.path.join(work, "loss")
os.makedirs(to)
c, r, err = js("copy", mac, "/", to)
lost = ["/Sub/tagged.txt", "/font", "/only-resource", "/photo.jpg"]
t("copy: Mac-only data left behind is in the summary", sorted(x["path"] for x in r.get("macDataNotCopied", [])) == lost)
t("copy: and in the exit code", c == 4)
c, out, err = run("copy", mac, "/", to)
t("copy: and in the messages, also the second time", c == 4 and all(x + ": " in err for x in lost))
t("copy: a file without such data", run("copy", mac, "/plain.txt", to)[0] == 0)

dirty = os.path.join(extras, "dirty.img")
c, v, err = js("volumes", dirty)
t("warnings of a disk that was not ejected", c == 0 and len(v[0].get("warnings", [])) == 1 and "not ejected properly" in err)
t("warnings: also while listing and copying", "not ejected properly" in run("ls", dirty)[2] and "not ejected properly" in run("copy", dirty, "/plain.txt", to)[2])
t("warnings: in the summary of a copy", len(js("copy", dirty, "/plain.txt", to)[1].get("warnings", [])) == 1)
t("warnings: none for a clean disk", js("volumes", img)[1][0].get("warnings") == [] and run("ls", img)[2] == "")

for n, want, code in (("badcrc", False, 1), ("ignore", True, 0), ("unknown", None, 0), ("part", None, 0)):
    c, r, _ = js("check", os.path.join(extras, f"dmg_{n}.dmg"))
    t(f"check: DMG whose checksum is {n}", c == code and r[0]["name"] == "DMG" and r[0]["healthy"] is want and all(x["healthy"] for x in r[1:]))
c, out, _ = run("check", os.path.join(extras, "dmg_unknown.dmg"))
t("check: a DMG without a usable checksum is not called healthy", c == 0 and "DMG: healthy" not in out and "DMG: " in out)

note = "only with images made by this project"
t("untested formats are mentioned", note in run("ls", os.path.join(hfs, "dmg_zlib.dmg"))[2] and note in run("ls", sn, "--volume", "1", "--snapshot", "1")[2]
  and note in run("ls", fv, "--volume", "Gizli", "--password-stdin", stdin=keys[0].encode())[2] and note not in run("ls", sn, "--volume", "1")[2])
t("help and version", run("--help")[0] == 0 and run("--version")[1].count(".") == 2)
t("the image was not changed", sha(img) == before)
print(f"{failed} failures")
sys.exit(1 if failed else 0)
