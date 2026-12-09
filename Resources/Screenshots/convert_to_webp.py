#!/usr/bin/env python3
"""Convert PNG / JPEG images to WebP (for the website and promo pages).

    python3 convert_to_webp.py photo.jpg shot.png            # writes photo.webp, shot.webp beside them
    python3 convert_to_webp.py some/folder                   # every png/jpg/jpeg in it, recursively
    python3 convert_to_webp.py some/folder -o out/           # write into out/ instead (flat)
    python3 convert_to_webp.py shot.png -q 92                # quality 1-100 (default 86, as the guide uses)
    python3 convert_to_webp.py icon.png --lossless           # exact pixels, larger; for logos and line art
    python3 convert_to_webp.py some/folder --dry-run         # show what would be written

Alpha (transparent corners) is kept. The source file is left alone; delete it yourself once you are happy.
Install once: pip3 install pillow
"""
import argparse
import os
import sys

from PIL import Image

EXTS = {".png", ".jpg", ".jpeg"}


def collect(paths):
    for p in paths:
        if os.path.isdir(p):
            for root, _, names in os.walk(p):
                for n in sorted(names):
                    if os.path.splitext(n)[1].lower() in EXTS:
                        yield os.path.join(root, n)
        elif os.path.splitext(p)[1].lower() in EXTS:
            yield p
        else:
            print(f"  skipped (not png/jpg): {p}")


def main():
    ap = argparse.ArgumentParser(description="Convert PNG/JPEG to WebP.")
    ap.add_argument("paths", nargs="+", help="files and/or folders")
    ap.add_argument("-o", "--out", help="output folder (default: beside each source)")
    ap.add_argument("-q", "--quality", type=int, default=86, help="1-100, default 86")
    ap.add_argument("--lossless", action="store_true", help="lossless WebP")
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()

    if a.out and not a.dry_run:
        os.makedirs(a.out, exist_ok=True)

    done = before = after = 0
    for src in collect(a.paths):
        base = os.path.splitext(os.path.basename(src))[0] + ".webp"
        dest = os.path.join(a.out, base) if a.out else os.path.splitext(src)[0] + ".webp"
        if a.dry_run:
            print(f"  would write {dest}")
            continue
        im = Image.open(src)
        if im.mode not in ("RGB", "RGBA"):
            im = im.convert("RGBA" if "A" in im.getbands() or im.mode == "P" else "RGB")
        im.save(dest, "WEBP", lossless=a.lossless, quality=a.quality, method=6)
        b, n = os.path.getsize(src), os.path.getsize(dest)
        before += b
        after += n
        done += 1
        print(f"  {os.path.basename(src)} -> {dest}  {b // 1024} KB -> {n // 1024} KB")
    if done:
        print(f"{done} file(s), {before // 1024} KB -> {after // 1024} KB")
    elif not a.dry_run:
        sys.exit("Nothing converted.")


if __name__ == "__main__":
    main()
