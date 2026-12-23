"""Types a password into mwdb.exe on a real console that has no window, and looks for it on the screen of that console.

Usage: python tests/console_test.py <mwdb.exe> <apfs folder>
"""
import ctypes
import json
import msvcrt
import os
import struct
import subprocess
import sys
import time
from ctypes import wintypes

NO_WINDOW = 0x08000000
k = ctypes.WinDLL("kernel32", use_last_error=True)
k.CreateFileW.restype = wintypes.HANDLE


def console(name):
    h = k.CreateFileW(name, 0xC0000000, 3, None, 3, 0, None)
    if h in (None, wintypes.HANDLE(-1).value):
        raise ctypes.WinError(ctypes.get_last_error())
    return h


def child(exe, image, password, out):
    con = console("CONIN$")
    screen = console("CONOUT$")
    with open(out, "wb") as f:
        p = subprocess.Popen([exe, "ls", image, "--volume", "Gizli", "--password-stdin"], stdin=msvcrt.open_osfhandle(con, os.O_RDONLY), stdout=f, stderr=f)
        time.sleep(2)
        text = "Z\b" + password + "\r"
        for c in text:
            for down in (1, 0):
                r = struct.pack("<HxxIHHHHI", 1, down, 1, {"\b": 8, "\r": 13}.get(c, 0), 0, ord(c), 0)
                n = wintypes.DWORD()
                k.WriteConsoleInputW(wintypes.HANDLE(con), r, 1, ctypes.byref(n))
        try:
            code = p.wait(40)
        except subprocess.TimeoutExpired:
            p.kill()
            code = "no answer"
    b, n = ctypes.create_unicode_buffer(20000), wintypes.DWORD()
    k.ReadConsoleOutputCharacterW(wintypes.HANDLE(screen), b, 19999, 0, ctypes.byref(n))
    print(json.dumps({"code": code, "screen": b.value[:n.value]}))


def main(exe, apfs):
    with open(os.path.join(apfs, "filevault.keys.json"), encoding="utf-8") as f:
        password = next(p for p in json.load(f)["Gizli"]["passwords"] if p.isascii())
    out = os.path.join(os.path.dirname(os.path.abspath(exe)), "console-output.txt")
    r = subprocess.run([sys.executable, os.path.abspath(__file__), "child", os.path.abspath(exe), os.path.abspath(os.path.join(apfs, "filevault.img")), password, out],
                       capture_output=True, stdin=subprocess.DEVNULL, creationflags=NO_WINDOW, timeout=90)
    if r.returncode:
        sys.exit(r.stderr.decode(errors="replace"))
    r = json.loads(r.stdout)
    with open(out, encoding="utf-8") as f:
        text = f.read()
    checks = (("a typed password opens the volume, Backspace works", r["code"] == 0),
              ("a typed password is not shown", password not in r["screen"].replace("\n", "") and password not in text))
    for name, ok in checks:
        print(("ok    " if ok else "FAIL  ") + name)
    if r["code"] != 0:
        print("     ", r["code"], text[:300])
    sys.exit(0 if all(ok for _, ok in checks) else 1)


if __name__ == "__main__":
    child(*sys.argv[2:]) if sys.argv[1] == "child" else main(*sys.argv[1:])
