# Screenshots: scripts, how to run them, what they make

Raw screens go in `Captures/` (committed). Python scripts turn them into finished store images, a feature graphic and a
promo video in `Store/` (**git-ignored, regenerable**). How to take the raw screens: `../Docs/CAPTURE-GUIDE.md`.

```
Resources/Screenshots/
  Captures/<device>/             RAW screenshots, committed (the source)
    ios-iphone-6.9/                iPhone 17 Pro Max, 1320x2868, prefix iOS-
    ios-ipad-13/                   iPad Pro 13" (M5), 2064x2752, prefix iOS-
    android-phone/                 Android emulator, 1080x2160, prefix Android-
  Store/                         FINISHED images, git-ignored: Store/<device>/<style>/, feature-graphic/, promo/
  make_store_images.py           Captures -> Store: phone frame, 9:41 status bar, headline. 20 styles, 13 phone skins
  store_styles.py                the style definitions (layouts + palettes); add yours here
  make_feature_graphic.py        Play feature graphic 1024x500, 7 variants
  make_promo_video.py            promo as an HTML page (16:9 and 9:16)
  make_promo_mp4.py              HTML promo -> real 4K 60fps MP4 (needs ffmpeg + playwright)
  make_promo_music.py            royalty-free generated soundtrack for the MP4
  convert_to_webp.py             PNG/JPEG -> WebP for the website
  compress_images.py             lossless PNG shrink for the committed captures
  capture_ios.sh                 semi-automatic iOS captures via the Debug hooks
```

Install once: `pip3 install pillow` (the MP4 needs `brew install ffmpeg` and `pip3 install playwright numpy`).
Run everything from this folder. Output sizes: **iPhone 6.9"** 1320x2868, **iPad 13"** 2064x2752, **Play phone** 1080x2160,
**Play tablet 10"** 1600x2560 (portrait) / 2560x1600 (landscape), **feature graphic** 1024x500.

## Store images: `make_store_images.py`

Reads `Captures/<device>/<Prefix>-default-<name>.png`, writes `Store/<device>/<style-name>/NN-slug.png`.
Devices: `iphone`, `ipad`, `android`, `tablet10`, `tablet10l`. Styles: numbers 1 to 22 (`--list` prints them).

| Command | What it does |
|---|---|
| `python3 make_store_images.py` | Menu: pick styles, then a phone type, for all three devices |
| `python3 make_store_images.py --list` | Every style and phone type, renders nothing |
| `python3 make_store_images.py -s 1,2` | Styles 1 (classic) and 2 (panorama), all three platforms |
| `python3 make_store_images.py iphone -s 3,5,8` | Several styles, one device |
| `python3 make_store_images.py -s 2-6` | A range |
| `python3 make_store_images.py -s all` | Every style (60 renders, a few minutes, parallel) |
| `python3 make_store_images.py iphone -s 4 --skin gold` | Style 4 with a gold phone (folder gets `+gold`) |
| `python3 make_store_images.py iphone -s 1 --skin all` | Style 1 once per phone type |
| `python3 make_store_images.py tablet10 -s 1` | Android 10" tablet, from the iPad captures |
| `python3 make_store_images.py tablet10l -s 21,22` | Android tablet landscape (styles 21/22 only) |
| `-j N` | Parallel workers (default: half your cores, 1 to 6). `-j 1` to debug |

Flags: `-s/--style`, `-k/--skin` (`black silver titanium gold blue white case-red case-navy case-mint case-clear case-rugged notch no-camera`),
`-j/--jobs`, `-l/--list`. Re-running a style overwrites only its own folder. A missing capture is reported and skipped.

**Headlines and screens:** edit `HERO` (phones) and `TABLET_HERO` at the top of `make_store_images.py`; each entry is
(capture name, file slug, headline). The first one is what shows in search, so give it the strongest promise.
**New style:** add a line to `STYLES` at the bottom of `store_styles.py`. **New phone type:** add to `SKINS`.

## Feature graphic: `make_feature_graphic.py`

`python3 make_feature_graphic.py` writes every variant to `Store/feature-graphic/` (`--list`, or name variants; `--scale 1` is
fast and rough). The card is drawn from scratch; change the words in `COPY` and the figures in `CARD` at the top, and keep `CARD`
in step with the Scan screenshot. Variants that include phones read `Captures/ios-iphone-6.9` and `ios-ipad-13`.

## Promo video

```bash
python3 make_promo_video.py            # Store/promo/16x9/index.html and 9x16/index.html
python3 make_promo_video.py --list     # scenes and which captures they need
```

Open `index.html` in a browser: Space pause, ←/→ scene, F fullscreen, R restart. Query options `?scene=3 ?loop ?paused ?speed=2
?static ?record`. Edit `SCENES` and `CHIPS` at the top of the script for words, order and the animated figures (keep them in
step with the captures). For a real MP4: `python3 make_promo_music.py` once, then `python3 make_promo_mp4.py`
(4K, 60 fps, frame by frame; allow an hour per format; do a draft first:
`python3 make_promo_mp4.py --format 16x9 --scale 1 --fps 30 --range 0-10 --out /tmp/draft.mp4`).
Use only music you are licensed to publish (the generated track is original).

## Images for the website

`python3 convert_to_webp.py banner.jpg` (also folders; `-q 92`, `--lossless` for logos, `--dry-run`). Do **not** convert store
images: the stores want PNG or JPEG.

## Troubleshooting

- `ValueError: x1 must be greater than or equal to x0`: already handled in the script; rerun with `-j 1` and read the traceback.
- Out of memory / freezing: fewer workers (`-j 2`) or fewer styles at once.
- `missing ... skipped`: that capture is not in `Captures/<device>/` yet.
- Status bar looks wrong: the repaint settings are in `DEVICES` in `make_store_images.py`; they match the listed simulators.
