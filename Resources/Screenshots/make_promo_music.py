"""
Generates the promo video's music: an original, royalty-free track made entirely in code (numpy),
so there is nothing to license, credit or take down.

    python3 make_promo_music.py                  # 64 s -> Store/promo/audio/promo-music.wav
    python3 make_promo_music.py --seconds 90 --bpm 122 --seed 3

Style: modern "tech / fintech ad" pop-electronic at 118 BPM. Four-on-the-floor kick, clap on 2 and 4,
off-beat open hats, syncopated supersaw chord stabs, a pumping sub bass and a pad that ducks against
the kick (sidechain), over vi - IV - I - V (Am - F - C - G). Arrangement for 64 s:

    bars  0-3   intro      pad + plucked arpeggio
    bars  4-7   build      kick and hats come in, riser into the drop
    bars  8-15  drop       full groove with stabs and bass
    bars 16-19  breakdown  no kick; pad, arpeggio and a riser back in
    bars 20-27  drop 2     full groove again
    bars 28-31  outro      groove thins out; make_promo_mp4.py fades the last seconds

Output is 48 kHz stereo 24-bit WAV, peak-limited. make_promo_mp4.py loudness-normalises it (-16 LUFS)
and fades it in and out when it muxes, so the level here does not matter much.

To use your own track instead: python3 make_promo_mp4.py --audio path/to/track.mp3
(only use music you are licensed to publish; store listings are checked for this).
"""
import argparse
import os
import wave

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
OUT_DIR = os.path.join(HERE, "Store", "promo", "audio")
SR = 48000


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12)


# vi - IV - I - V in C, smooth voice leading. (bass root MIDI, triad MIDI notes)
CHORDS = [
    (45, [57, 60, 64]),   # Am
    (41, [57, 60, 65]),   # F
    (48, [55, 60, 64]),   # C
    (43, [55, 59, 62]),   # G
]


def tone(freq, dur, harmonics, attack, release):
    t = np.arange(int(dur * SR)) / SR
    sig = sum((1.0 / h) * np.sin(2 * np.pi * freq * h * t) for h in harmonics)
    env = np.minimum(1.0, t / max(attack, 1e-3)) * np.minimum(1.0, np.maximum(0, dur - t) / max(release, 1e-3))
    return sig * env


def saw(freq, dur, decay, attack=0.004):
    """Band-limited saw (harmonics below 9 kHz) with a plucky exponential decay."""
    t = np.arange(int(dur * SR)) / SR
    n = int(min(40, 9000 // max(freq, 1)))
    sig = sum((1.0 / h) * np.sin(2 * np.pi * freq * h * t) for h in range(1, n + 1))
    return sig * np.exp(-t * decay) * np.minimum(1.0, t / attack)


def supersaw(freq, dur, decay):
    return (saw(freq * 0.994, dur, decay) + saw(freq, dur, decay) + saw(freq * 1.006, dur, decay)) / 3


def pluck(freq, dur=0.45):
    t = np.arange(int(dur * SR)) / SR
    sig = np.sin(2 * np.pi * freq * t) + 0.5 * np.sin(2 * np.pi * 2 * freq * t) + 0.25 * np.sin(2 * np.pi * 3 * freq * t)
    return sig * np.exp(-t * 11.0) * np.minimum(1.0, t / 0.003)


def kick():
    t = np.arange(int(0.32 * SR)) / SR
    f = 48 + 120 * np.exp(-t * 32)
    body = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 10.0)
    click = np.sin(2 * np.pi * 1800 * t) * np.exp(-t * 400.0) * 0.35
    return body + click


def clap(rng):
    n = int(0.22 * SR)
    t = np.arange(n) / SR
    noise = np.diff(rng.standard_normal(n), prepend=0)
    env = sum(np.exp(-np.maximum(0, t - o) * 45.0) * (t >= o) for o in (0.0, 0.011, 0.022)) * 0.5
    env = env + np.exp(-t * 22.0) * 0.5
    return noise * env


def hat(rng, dur=0.05, decay=90.0):
    n = int(dur * SR)
    noise = np.diff(rng.standard_normal(n), prepend=0)
    return noise * np.exp(-np.arange(n) / SR * decay)


def riser(rng, dur):
    n = int(dur * SR)
    noise = np.diff(rng.standard_normal(n), prepend=0)
    ramp = np.linspace(0, 1, n) ** 2.2
    t = np.arange(n) / SR
    tone_up = np.sin(2 * np.pi * np.cumsum(200 + 1800 * np.linspace(0, 1, n) ** 2) / SR) * 0.4
    return (noise * 0.6 + tone_up) * ramp


def add(buf, start, sig, gain=1.0, pan=0.0):
    i = int(start * SR)
    if i >= buf.shape[0] or i < 0:
        return
    seg = sig[: buf.shape[0] - i]
    l, r = np.cos((pan + 1) * np.pi / 4), np.sin((pan + 1) * np.pi / 4)
    buf[i:i + len(seg), 0] += seg * gain * l * 1.414
    buf[i:i + len(seg), 1] += seg * gain * r * 1.414


def echo(x, delay_s, fb, taps):
    out = x.copy()
    for k in range(1, taps + 1):
        d = int(delay_s * SR * k)
        if d >= len(x):
            break
        out[d:] += x[:-d] * (fb ** k)
    return out


def section(b, n_bars):
    if b >= n_bars - 4 and n_bars >= 28:
        return "outro"
    if b < 4:
        return "intro"
    if b < 8:
        return "build"
    if b < 16:
        return "drop"
    if b < 20:
        return "break"
    return "drop"


def build(seconds, bpm, seed):
    rng = np.random.default_rng(seed)
    beat = 60.0 / bpm
    bar = 4 * beat
    n_bars = int(np.ceil(seconds / bar))
    total = int((n_bars * bar + 2.0) * SR)

    pad = np.zeros((total, 2))
    bass = np.zeros((total, 2))
    arp = np.zeros((total, 2))
    stab = np.zeros((total, 2))
    drums = np.zeros((total, 2))
    fx = np.zeros((total, 2))
    kick_times = []

    k_sig, c_sig = kick(), clap(rng)

    for b in range(n_bars):
        root, notes = CHORDS[b % 4]
        t0 = b * bar
        sec = section(b, n_bars)
        groove = sec in ("drop", "outro")
        last_of_phrase = (b % 4 == 3)

        # pad: soft chord, wider and louder in the breakdown and intro where it carries the track
        pad_gain = {"intro": 0.07, "build": 0.07, "drop": 0.06, "break": 0.09, "outro": 0.06}[sec]
        for n in notes:
            f = midi(n)
            add(pad, t0, tone(f * 0.996, bar + 0.4, [1, 2, 3, 4, 5], 0.35, 0.5), pad_gain, pan=-0.6)
            add(pad, t0, tone(f * 1.004, bar + 0.4, [1, 2, 3, 4, 5], 0.35, 0.5), pad_gain, pan=0.6)

        # plucked arpeggio in 16ths: the hook in the intro and breakdown, quieter underneath the drop
        arp_gain = {"intro": 0.11, "build": 0.12, "drop": 0.07, "break": 0.13, "outro": 0.08}[sec]
        order = [0, 1, 2, 1, 2, 1, 0, 1, 2, 1, 2, 1, 0, 1, 2, 1]
        for i, k in enumerate(order):
            add(arp, t0 + i * beat / 4, pluck(midi(notes[k] + 12)), arp_gain, pan=-0.4 + 0.8 * ((i % 8) / 7))

        # drums
        if sec in ("build", "drop", "outro"):
            for s in range(4):
                tt = t0 + s * beat
                add(drums, tt, k_sig, 0.55)
                kick_times.append(tt)
            for s in range(8):
                add(drums, t0 + (s + 0.5) * beat / 2, hat(rng), 0.07 if sec == "build" else 0.09, pan=0.25)
        if groove:
            for s in (1, 3):
                add(drums, t0 + s * beat, c_sig, 0.30)
            for s in range(4):  # open hat on the off-beat
                add(drums, t0 + (s + 0.5) * beat, hat(rng, 0.14, 38.0), 0.14, pan=-0.25)

        # bass: off-beat pump between the kicks
        if groove:
            for s in range(4):
                add(bass, t0 + (s + 0.5) * beat, tone(midi(root), beat * 0.42, [1, 2, 3], 0.005, 0.07), 0.30)
        elif sec == "build":
            add(bass, t0, tone(midi(root), bar * 0.9, [1, 2], 0.05, 0.3), 0.20)

        # supersaw chord stabs on a syncopated 3-3-2 pattern
        if groove:
            for e in (0, 3, 6):
                for n in notes:
                    add(stab, t0 + e * beat / 2, supersaw(midi(n + 12), 0.4, 11.0), 0.10, pan=0.1)

        # risers into each drop
        if sec == "build" and b % 4 == 3:
            add(fx, t0 - bar, riser(rng, 2 * bar), 0.10)
        if sec == "break" and b % 4 == 3:
            add(fx, t0 - bar, riser(rng, 2 * bar), 0.10)
        if groove and b in (8, 20):
            add(fx, t0, hat(rng, 0.9, 5.0), 0.15)  # a crash-like noise splash on the drop

    # sidechain: duck pad, arp, bass and stabs briefly on every kick so the beat "pumps"
    duck = np.ones(total)
    env_len = int(0.28 * SR)
    shape = 1 - 0.72 * np.exp(-np.arange(env_len) / SR / 0.075)
    for kt in kick_times:
        i = int(kt * SR)
        seg = duck[i:i + env_len]
        duck[i:i + len(seg)] = np.minimum(seg, shape[: len(seg)])
    pumped = (pad * 1.0 + stab + bass) * duck[:, None] + arp * (0.4 + 0.6 * duck[:, None])

    pumped = pumped + (echo(arp, beat * 0.75, 0.38, 3) - arp) * (0.4 + 0.6 * duck[:, None])
    mix = pumped + drums + fx

    peak = np.max(np.abs(mix))
    mix = mix / peak * 0.89  # about -1 dBFS
    return mix[: int(seconds * SR)]


def write_wav(path, stereo):
    pcm = np.clip(stereo, -1, 1)
    pcm = (pcm * (2 ** 23 - 1)).astype(np.int32)
    b = bytearray()
    for l, r in pcm:
        b += int(l).to_bytes(4, "little", signed=True)[:3]
        b += int(r).to_bytes(4, "little", signed=True)[:3]
    with wave.open(path, "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(3)
        w.setframerate(SR)
        w.writeframes(bytes(b))


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--seconds", type=float, default=64.0, help="length; the video is 59 s, the rest is trimmed")
    ap.add_argument("--bpm", type=float, default=118.0)
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--out", default=os.path.join(OUT_DIR, "promo-music.wav"))
    a = ap.parse_args()
    os.makedirs(os.path.dirname(a.out), exist_ok=True)
    write_wav(a.out, build(a.seconds, a.bpm, a.seed))
    print(f"wrote {a.out}  ({os.path.getsize(a.out) / 1e6:.1f} MB)")
