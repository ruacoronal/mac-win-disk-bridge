#!/bin/bash
# Checks HFS+ images that were written on Windows with Apple's fsck_hfs, then compares their contents.
# Usage (on a Mac): bash tests/macos/check_images.sh <folder with .img and .json>
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
mnt="$(mktemp -d)"
failed=0
checked=0
for img in "$1"/*.img; do
  [ -e "$img" ] || continue
  echo "== $img"
  dev="$(hdiutil attach "$img" -imagekey diskimage-class=CRawDiskImage -readonly -nomount | awk '/Apple_HFS/ {print $1} NF==1 {whole=$1} END {if (whole) print whole}' | head -1)"
  if [ -z "$dev" ]; then echo "FAIL: no HFS+ volume"; failed=1; continue; fi
  if ! fsck_hfs -fn "$dev"; then echo "FAIL: fsck_hfs"; failed=1; fi
  if mount -t hfs -o ro,nobrowse "$dev" "$mnt"; then
    python3 "$here/content.py" compare "$mnt" "${img%.img}.json" || { echo "FAIL: contents"; failed=1; }
    umount "$mnt"
  else
    echo "FAIL: macOS cannot mount it"; failed=1
  fi
  hdiutil detach "$dev" -force
  checked=$((checked + 1))
done
echo "$checked images checked, failed: $failed"
[ "$checked" -gt 0 ] && [ "$failed" -eq 0 ]
