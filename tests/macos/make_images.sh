#!/bin/bash
# Makes raw HFS+, HFSX and APFS images with macOS itself, each with a .json of its contents.
# Usage (on a Mac): bash tests/macos/make_images.sh <folder>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="$1"
mkdir -p "$out"
tmp="$(mktemp -d)"
mnt="$tmp/mnt"
trap 'hdiutil detach "$mnt" -force >/dev/null 2>&1 || true; rm -rf "$tmp"' EXIT

fill() {
  python3 "$here/content.py" fill "$1"
  # Transparent compression as macOS applies it; the type depends on the macOS version.
  mkdir "$1/compressed"
  ditto --hfsCompression /System/Library/CoreServices/SystemVersion.plist "$1/compressed/plist"
  ditto --hfsCompression /usr/share/dict/words "$1/compressed/words"
}

make() {  # name, file system, layout
  mkdir -p "$mnt"
  hdiutil create -size 96m -fs "$2" -layout "$3" -volname "Mac $1" -type UDIF "$tmp/$1.dmg"
  hdiutil attach "$tmp/$1.dmg" -nobrowse -owners off -mountpoint "$mnt"
  mkdir -p "$mnt/.fseventsd" && touch "$mnt/.fseventsd/no_log"
  fill "$mnt"
  sync
  hdiutil detach "$mnt"
  hdiutil convert "$tmp/$1.dmg" -format UDTO -o "$tmp/$1"          # a plain sector copy
  mv "$tmp/$1.cdr" "$out/$1.img"
  hdiutil attach "$out/$1.img" -imagekey diskimage-class=CRawDiskImage -readonly -nobrowse -mountpoint "$mnt"
  python3 "$here/content.py" list "$mnt" "Mac $1" > "$out/$1.json"
  hdiutil detach "$mnt"
}

make hfsj "HFS+J" GPTSPUD
make hfsx "Case-sensitive HFS+J" GPTSPUD
make hfs "HFS+" NONE
make apfs "APFS" GPTSPUD
make apfsx "Case-sensitive APFS" GPTSPUD

# Data packed by Apple's own encoder, for the LZFSE and LZVN decoders.
mkdir -p "$out/packed"
python3 "$here/content.py" samples "$tmp/samples"
for f in "$tmp"/samples/*; do
  n="$(basename "$f")"
  cp "$f" "$out/packed/$n.raw"
  compression_tool -encode -a lzfse -i "$f" -o "$out/packed/$n.lzfse"
done
ls -la "$out" "$out/packed"
