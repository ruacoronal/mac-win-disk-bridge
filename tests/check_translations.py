"""Fails if a Turkish UI or error text in src/ has no English translation, or if a dictionary entry is unused.

Usage: python tests/check_translations.py
"""
import pathlib
import re
import sys

SRC = pathlib.Path(__file__).resolve().parent.parent / "src"
LIT = r'"((?:[^"\\]|\\.)*)"'
TURKCE = re.compile("[çğıöşüÇĞİÖŞÜ]")

dil = (SRC / "Dil.cs").read_text(encoding="utf-8")
sinir = dil.index("Parcali = new Dictionary")
cift = re.compile(r"\{\s*" + LIT + r"\s*,\s*" + LIT + r"\s*\}")
tam = dict(cift.findall(dil[:sinir]))
parca = sorted(dict(cift.findall(dil[sinir:])).items(), key=lambda x: -len(x[0]))


def cevir(m):
    if m in tam:
        return tam[m]
    for a, b in parca:
        m = m.replace(a, b)
    return m


# Pieces that are only ever joined into a longer message that is translated as a whole.
PARCA_METIN = {"çok derin", "tür ", " hatası (konum ", "klasör"}

hata, metinler = [], set()
for bolum in (dil[:sinir], dil[sinir:]):        # a repeated key compiles, but stops the program at its start
    anahtar = [a for a, _ in cift.findall(bolum)]
    hata += [f"repeated in Dil.cs: {a}" for a in sorted(set(anahtar)) if anahtar.count(a) > 1]
for f in sorted(SRC.glob("*.cs")):
    if f.name == "Dil.cs":
        continue
    s = f.read_text(encoding="utf-8")
    s = re.sub(r"(?m)//.*$", "", s) if "://" not in s else re.sub(r"(?m)(?<!:)//.*$", "", s)
    s = re.sub(r'@"(?:[^"]|"")*"', '""', s)     # verbatim strings: paths and patterns, where \ is an ordinary character
    s = re.sub(r'"\s*\+\s*"', "", s)            # literals split over several lines
    for m in re.findall(LIT, s):
        metinler.add(m)
        if TURKCE.search(m) and TURKCE.search(cevir(m)) and m not in PARCA_METIN:
            hata.append(f"{f.name}: {m}")
    # Texts without Turkish letters are only certain to be UI text inside Dil.C(...)
    for m in re.findall(r"Dil\.C\(\s*" + LIT, s):
        if m not in tam and cevir(m) == m:
            hata.append(f"{f.name}: {m}")

for a, b in list(tam.items()) + parca:
    if sorted(re.findall(r"\{\d\}", a)) != sorted(re.findall(r"\{\d\}", b)):
        hata.append(f"placeholders differ: {a}")
    if TURKCE.search(b):
        hata.append(f"translation is still Turkish: {b}")
kullanilmayan = [a for a in tam if a not in metinler]
print("\n".join(dict.fromkeys(hata)))
print(f"{len(tam)} texts, {len(parca)} error fragments, {len(set(hata))} problems")
if kullanilmayan:
    print("unused:", *kullanilmayan, sep="\n  ")
sys.exit(1 if hata or kullanilmayan else 0)
