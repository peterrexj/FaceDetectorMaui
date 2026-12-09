#!/usr/bin/env python3
"""
Losslessly shrinks PNGs in place (or lossy with --colors), so the committed raw captures stay small.

    python3 compress_images.py                       # everything under Captures/
    python3 compress_images.py --dry-run             # show the saving, change nothing
    python3 compress_images.py --colors 256 some/dir # lossy palette (about 3-5x smaller), for guide shots only
    python3 compress_images.py a.png folder/         # any files and folders (searched recursively)

Only needs Pillow. Never touches Store/ output unless you name it.
"""
import argparse
import os
import sys

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))


def pngs(paths):
    for p in paths:
        if os.path.isdir(p):
            for root, _, files in os.walk(p):
                for f in sorted(files):
                    if f.lower().endswith(".png"):
                        yield os.path.join(root, f)
        elif p.lower().endswith(".png") and os.path.exists(p):
            yield p


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("paths", nargs="*", default=[os.path.join(HERE, "Captures")])
    ap.add_argument("--colors", type=int, help="quantise to N colours (lossy)")
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()
    before = after = n = 0
    for path in pngs(a.paths):
        size = os.path.getsize(path)
        with Image.open(path) as im:
            im.load()
            out = im
            if a.colors:
                out = im.convert("RGB").quantize(colors=a.colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
            tmp = path + ".tmp.png"
            out.save(tmp, "PNG", optimize=True)
        new = os.path.getsize(tmp)
        if new < size and not a.dry_run:
            os.replace(tmp, path)
        else:
            os.remove(tmp)
        before += size
        after += min(new, size)
        n += 1
    print(f"{n} files, {before / 1e6:.1f} MB -> {after / 1e6:.1f} MB{' (dry run)' if a.dry_run else ''}")


if __name__ == "__main__":
    sys.exit(main())
