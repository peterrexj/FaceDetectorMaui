"""
Renders the promo page (make_promo_video.py output) to a high-quality MP4, frame by frame.

    python3 make_promo_mp4.py                         # both formats, 4K-class, 60 fps
    python3 make_promo_mp4.py --format 16x9
    python3 make_promo_mp4.py --scale 1 --fps 30      # quick draft (1080p, 30 fps)
    python3 make_promo_mp4.py --format 16x9 --range 0-8 --out /tmp/test.mp4   # first 8 seconds only
    python3 make_promo_mp4.py --lossless              # also keep a ProRes 4444 master
    python3 make_promo_mp4.py --audio my-track.mp3    # use your own (licensed) music
    python3 make_promo_mp4.py --no-audio              # silent video

Not a screen recording: the page's JS clock is faked (Playwright page.clock) and every CSS
transition/animation is paused and set by hand to the same fake time, so each frame is exactly
the page at t = n/fps. A slow machine therefore cannot drop frames, and two runs are identical.

Frames are piped to ffmpeg as PNG (lossless); the only lossy step is the final H.264 encode at
CRF 10, 4:2:0, High profile, BT.709 tagged, +faststart - a standard H.264 file for YouTube, the website and ads.

Audio: Store/promo/audio/promo-music.wav (make with make_promo_music.py; original, royalty-free) is
muxed in by default, loudness-normalised to -16 LUFS, faded in 1.5 s and out 3 s, AAC 320 kbps.

Needs: playwright (python) + Google Chrome installed, ffmpeg on PATH. See MANUAL-STORE-CAPTURE.md.
Output: Store/promo/<format>/promo-<format>.mp4
"""
import argparse
import os
import subprocess
import sys
import time

from playwright.sync_api import sync_playwright

HERE = os.path.dirname(os.path.abspath(__file__))
PROMO = os.path.join(HERE, "Store", "promo")
DEFAULT_AUDIO = os.path.join(PROMO, "audio", "promo-music.wav")
SIZES = {"16x9": (1920, 1080), "9x16": (1080, 1920)}

# Pauses every CSS transition/animation and pins each to (fake now - the time it was first seen).
SYNC_JS = """
(() => {
  window.__t0 = window.__t0 || new WeakMap();
  const now = performance.now();
  for (const a of document.getAnimations()) {
    if (!window.__t0.has(a)) { window.__t0.set(a, now); a.pause(); }
    a.currentTime = now - window.__t0.get(a);
  }
})()
"""


def hms(sec):
    sec = int(max(0, sec))
    return f"{sec // 3600}:{sec % 3600 // 60:02d}:{sec % 60:02d}" if sec >= 3600 else f"{sec // 60}:{sec % 60:02d}"


class Progress:
    """One live line on a terminal (carriage return); a plain line every 30 s when piped to a file."""

    def __init__(self, label, total, fps):
        self.label, self.total, self.fps = label, total, fps
        self.t0 = self.last = time.monotonic()
        self.tty = sys.stdout.isatty()

    def update(self, done, stage="rendering", force=False):
        now = time.monotonic()
        if not force and now - self.last < (1.0 if self.tty else 30.0):
            return
        self.last = now
        el = now - self.t0
        rate = done / el if el > 0 and done else 0
        eta = (self.total - done) / rate if rate else 0
        pct = 100.0 * done / self.total if self.total else 100.0
        bar = "#" * int(pct / 4) + "-" * (25 - int(pct / 4))
        line = (f"  {self.label} {stage} [{bar}] {pct:5.1f}%  frame {done}/{self.total}"
                f"  video {done / self.fps:.1f}s  {rate:.2f} fps  elapsed {hms(el)}  ETA {hms(eta)}")
        print("\r" + line + "   " if self.tty else line, end="" if self.tty else "\n", flush=True)

    def done(self, extra=""):
        if self.tty:
            print()
        print(f"  {self.label} finished in {hms(time.monotonic() - self.t0)}{extra}", flush=True)


def render(fmt, args, idx=1, count=1):
    w, h = SIZES[fmt]
    page_path = os.path.join(PROMO, fmt, "index.html")
    if not os.path.exists(page_path):
        sys.exit(f"{page_path} not found - run make_promo_video.py first")
    out = args.out or os.path.join(PROMO, fmt, f"promo-{fmt}.mp4")
    fps, step = args.fps, 1000.0 / args.fps
    audio = None if args.no_audio else (args.audio or DEFAULT_AUDIO)
    if audio and not os.path.exists(audio):
        sys.exit(f"audio file not found: {audio}\n  make it with: python3 make_promo_music.py   (or pass --no-audio / --audio <file>)")

    print(f"[{idx}/{count}] {fmt}: starting Chrome and loading {page_path}", flush=True)
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", args=["--force-color-profile=srgb", "--disable-lcd-text"])
        ctx = browser.new_context(viewport={"width": w, "height": h}, device_scale_factor=args.scale)
        page = ctx.new_page()
        page.clock.install(time=0)
        page.clock.pause_at(1000)
        page.goto("file://" + page_path + "?record")
        page.wait_for_load_state("load")
        page.evaluate("Promise.all([...document.images].map(i => i.decode().catch(() => {})))")

        total = page.evaluate("[...document.querySelectorAll('.scene')].reduce((s, e) => s + +e.dataset.dur, 0)")
        lo, hi = (0.0, float(total))
        if args.range:
            a, b = args.range.split("-")
            lo, hi = float(a), min(float(b), float(total))
        n_frames = int(round((hi - lo) * fps))
        out_w, out_h = w * args.scale, h * args.scale
        print(f"[{idx}/{count}] {fmt}: {total}s page, rendering {lo:g}-{hi:g}s = {n_frames} frames "
              f"at {out_w}x{out_h}, {fps} fps, CRF {args.crf}, audio: {audio or 'none'}", flush=True)
        print(f"  -> {out}", flush=True)

        cmd = ["ffmpeg", "-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", str(fps), "-i", "-"]
        if audio:
            dur = hi - lo
            fade_out = max(0.0, dur - 3.0)
            cmd += ["-ss", str(lo), "-t", str(dur), "-i", audio,
                    "-af", f"loudnorm=I=-16:TP=-1.5:LRA=11,afade=t=in:st=0:d=1.5,afade=t=out:st={fade_out}:d=3",
                    "-c:a", "aac", "-b:a", "320k", "-ar", "48000", "-shortest"]
        cmd += ["-c:v", "libx264", "-preset", "slower", "-crf", str(args.crf), "-profile:v", "high", "-level:v", "5.2",
               "-pix_fmt", "yuv420p", "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
               "-vf", "scale=out_color_matrix=bt709:out_range=tv", "-movflags", "+faststart", out]
        ff = subprocess.Popen(cmd, stdin=subprocess.PIPE)
        master = None
        if args.lossless:
            mpath = os.path.splitext(out)[0] + "-master.mov"
            master = subprocess.Popen(["ffmpeg", "-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", str(fps),
                                       "-i", "-", "-c:v", "prores_ks", "-profile:v", "4444", "-pix_fmt", "yuv444p10le", mpath],
                                      stdin=subprocess.PIPE)

        # the page starts playing at t=0; seek to the range start by running the clock (cheap, no screenshots)
        warm = int(round(lo * fps))
        prog = Progress(f"[{idx}/{count}] {fmt}", n_frames, fps)
        seek = Progress(f"[{idx}/{count}] {fmt}", warm, fps) if warm else None
        prev = 0
        for i in range(n_frames + warm):
            tgt = round((i + 1) * step)
            page.clock.run_for(tgt - prev)  # whole ms: 1000/60 is not an integer, so accumulate without drift
            prev = tgt
            page.evaluate(SYNC_JS)
            if i < warm:
                seek.update(i + 1, "seeking  ")
                if i + 1 == warm:
                    seek.done()
                    prog = Progress(f"[{idx}/{count}] {fmt}", n_frames, fps)
                continue
            png = page.screenshot(type="png")
            ff.stdin.write(png)
            if master:
                master.stdin.write(png)
            k = i - warm + 1
            prog.update(k, "rendering")
        prog.update(n_frames, "rendering", force=True)
        print("\n" if prog.tty else "", end="")
        print("  encoding: flushing the last frames to ffmpeg...", flush=True)

        ff.stdin.close()
        if master:
            master.stdin.close()
            master.wait()
        rc = ff.wait()
        browser.close()
    if rc != 0:
        sys.exit(f"ffmpeg failed ({rc})")
    prog.done(f"  ->  {out}  ({os.path.getsize(out) / 1e6:.1f} MB)")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--format", choices=["16x9", "9x16", "both"], default="both")
    ap.add_argument("--scale", type=int, default=2, help="device scale factor: 2 = 3840x2160 / 2160x3840 (default), 1 = 1080p")
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--crf", type=int, default=10, help="x264 quality, lower = better (10 = visually lossless)")
    ap.add_argument("--range", help="render only A-B seconds, e.g. 0-8")
    ap.add_argument("--out", help="output path (single format only)")
    ap.add_argument("--audio", help="music file to mux in (default: Store/promo/audio/promo-music.wav)")
    ap.add_argument("--no-audio", action="store_true", help="render a silent video")
    ap.add_argument("--lossless", action="store_true", help="also write a ProRes 4444 master (.mov, large)")
    a = ap.parse_args()
    formats = ["16x9", "9x16"] if a.format == "both" else [a.format]
    t_all = time.monotonic()
    for n, f in enumerate(formats, 1):
        render(f, a, n, len(formats))
    print(f"All done in {hms(time.monotonic() - t_all)}. Nothing to clean up: frames were piped to ffmpeg, not saved.")
