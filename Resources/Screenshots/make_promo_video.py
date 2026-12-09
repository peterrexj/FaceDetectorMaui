"""
Promo "video" as a single self-contained HTML page: a CSS/JS timeline, no MP4.

    python3 make_promo_video.py                  # both formats
    python3 make_promo_video.py --format 16x9    # or 9x16
    python3 make_promo_video.py --list           # scenes and which captures they need

Output: Store/promo/<format>/index.html  (+ Store/promo/assets/*.webp, shared by both).
Open index.html in a browser. Space = play/pause, <- / -> = scene, F = fullscreen, R = restart.
Query options: ?scene=3  ?loop  ?paused  ?speed=2  ?at=2.5 (seconds into that scene) ?static (no animation, for stills)  ?record (hides cursor and the progress bar, for
screen-recording to a real MP4 later: Chrome full screen + QuickTime/OBS).

The only thing you normally edit is SCENES below. A scene whose captures are missing is skipped with a
warning, so the video can be built before every screen has been captured .

Layout is authored on a fixed stage (1920x1080, or 1080x1920 for 9x16) and scaled to the window with a
CSS transform, so it looks the same on a laptop and on a 4K TV. All motion is CSS transform/opacity.
"""
import argparse
import html
import os
import sys

from PIL import Image

import make_store_images as b

OUT = os.path.join(b.HERE, "Store", "promo")
ASSETS = os.path.join(OUT, "assets")
CAP = os.path.join(b.HERE, "Captures", "ios-iphone-6.9")
PHONE_PX = 760          # width the framed phone is written at; plenty for a 900 px tall on-screen phone

# One dict per scene.
#   dur      seconds on screen
#   kicker   small caps line above the headline
#   h1       headline; a "|" splits it into plain + accent-coloured parts
#   sub      one sentence under it
#   bullets  short lines revealed one after another (optional)
#   screens  capture stems (Captures/ios-iphone-6.9/iOS-default-<stem>.png); 1 = single, 2 = pair
#   layout   "left" (text left, phones right) or "right"; 9x16 always stacks text over phones
#   bg       palette key from BGS
#   count    optional count-up figure shown big: dict(to=4294, prefix="$", suffix=" a month spare")
SCENES = [
    dict(kicker="FACEVAULT", h1="Find everyone|in your photos",
         sub="Name a face once and FaceVault finds that person across your whole library.",
         screens=["04-photo-tag"], layout="left", bg="ocean",
         count=dict(to=3906, suffix=" faces found, on this device")),
    dict(kicker="SCAN", h1="Scan your library,|on your device",
         sub="Pick the folders you want. FaceVault finds the faces and groups the look-alikes.",
         bullets=["Choose whole folders, not one photo at a time", "Pause and resume any time",
                  "Handles thousands of photos"],
         screens=["03-scan"], layout="right", bg="midnight"),
    dict(kicker="PEOPLE", h1="Everyone,|grouped for you",
         sub="Each person gets a card. Open one to see every photo they are in.",
         bullets=["Unnamed groups are ready to name", "Merge duplicates in a tap"],
         screens=["02-people", "06-person"], layout="left", bg="grape"),
    dict(kicker="NAME THEM", h1="Name a face|once",
         sub="A guided flow shows one person at a time. Type a name and move on.",
         bullets=["Tap a face to see the whole photo", "Names you have used are suggested"],
         screens=["05-naming"], layout="right", bg="sunset"),
    dict(kicker="DEEP MATCH", h1="Find more photos|of the same person",
         sub="Pick the faces that look alike, tick the right ones and add them all at once.",
         bullets=["Strong matches are pre-ticked", "Copies of the same picture are handled for you"],
         screens=["07-deep-match", "08-quick-confirm"], layout="left", bg="ocean"),
    dict(kicker="YOURS", h1="Private by design|your way",
         sub="Everything runs on your device. No account, no cloud, no tracking.",
         screens=["10-settings"], layout="right", bg="forest", outro=True),
]


# ── Animated callouts ("chips") beside the phones, so every scene has something moving, not just the text ──
# Each is a glass card that slides in, then counts up / fills a bar / sweeps a ring. Every figure is read off
# the captured screens (3,906 faces, 42 people, 1,284 photos scanned) so the video agrees with the store images.
def Stat(label, to, pre="", suf="", dec=0):         return dict(t="stat", label=label, to=to, pre=pre, suf=suf, dec=dec)
def Bar(label, to, pct, pre="", suf="", dec=0, col="teal"):
    return dict(t="bar", label=label, to=to, pct=pct, pre=pre, suf=suf, dec=dec, col=col)
def Ring(label, pct):                                return dict(t="ring", label=label, to=pct, pct=pct, pre="", suf="%", dec=0)
def Split(label, principal):                         return dict(t="split", label=label, pct=principal)
def Text(label, text):                               return dict(t="text", label=label, text=text)

CHIPS = {   # keyed by scene kicker; figures match the example library in the Scan capture
    "FACEVAULT":  [Stat("faces found", 3906), Stat("people", 42), Ring("of faces already named", 87)],
    "SCAN":       [Stat("photos scanned", 1284), Bar("faces grouped", 3788, 97, col="teal"), Stat("faces not grouped yet", 118)],
    "PEOPLE":     [Stat("people found", 42), Bar("named", 37, 88, col="teal"), Bar("to name", 5, 12, col="amber")],
    "NAME THEM":  [Ring("of people named", 88), Stat("faces not grouped yet", 118)],
    "DEEP MATCH": [Stat("more faces look like Sam", 14), Ring("match", 92)],
    "YOURS":      [Text("accounts needed", "None"), Text("photos uploaded", "0"), Text("works", "Offline")],
}


def auto_dur(sc):
    """Long enough to light each line of text once (~1.2 s each) plus a second to land; never under 5 s."""
    return max(5.0, round(1.0 + 1.2 * (1 + len(sc.get("bullets", []))), 1))


for _sc in SCENES:
    _sc["dur"] = auto_dur(_sc)


def chip_html(sp, k, n, fmt, layout, cx):
    W, H = FORMATS[fmt]
    delay = int((0.9 + k * 0.28) * 1000)
    if fmt == "16x9":
        slot = 250
        y = H / 2 - n * slot / 2 + 50 + k * slot
        base = min(cx + 130, W - 30 - 330) if layout == "left" else max(30, cx - 130 - 330)
        x = base - (60 if k % 2 else 0) if layout == "left" else base + (60 if k % 2 else 0)
    else:
        y = 900 + k * 210
        x = 24 if k % 2 == 0 else W - 24 - 300
    def esc(v): return html.escape(str(v))
    def num():
        return (f'<b><span class="num" data-to="{sp["to"]}" data-prefix="{esc(sp["pre"])}" data-suffix="{esc(sp["suf"])}" '
                f'data-dec="{sp["dec"]}" data-delay="{delay}">{esc(sp["pre"])}0{esc(sp["suf"])}</span></b>')
    t = sp["t"]
    if t == "stat":
        inner = f'{num()}<small>{esc(sp["label"])}</small>'
    elif t == "bar":
        inner = f'{num()}<small>{esc(sp["label"])}</small><div class="trk"><i class="{sp["col"]}" style="--w:{sp["pct"]}%"></i></div>'
    elif t == "split":
        inner = (f'<small>{esc(sp["label"])}</small><div class="trk tall"><i class="teal" style="--w:{sp["pct"]}%"></i>'
                 f'<i class="amber" style="--w:{100 - sp["pct"]}%"></i></div>')
    elif t == "ring":
        off = 264 * (1 - sp["pct"] / 100)
        inner = (f'<div class="rg"><svg viewBox="0 0 100 100"><circle class="bgc" cx="50" cy="50" r="42"/>'
                 f'<circle class="fg" cx="50" cy="50" r="42" style="--off:{off:.1f}"/></svg></div>'
                 f'<div>{num()}<small>{esc(sp["label"])}</small></div>')
    else:
        inner = f'<b class="txt">{esc(sp["text"])}</b><small>{esc(sp["label"])}</small>'
    return (f'<div class="chip c-{t}" style="left:{x:.0f}px;top:{y:.0f}px;--i:{k}">{inner}</div>')


BGS = {   # three gradient stops + a glow colour
    "ocean":    ("#071426", "#0b3442", "#10585e", "#2ec4ac"),
    "midnight": ("#06080e", "#0e1628", "#16243f", "#508cff"),
    "grape":    ("#180c38", "#46207a", "#78442a0", "#be6eff"),
    "sunset":   ("#301046", "#96285a", "#f47850", "#ffaa5a"),
    "forest":   ("#08201a", "#104634", "#286e50", "#78dc96"),
}
BGS["grape"] = ("#180c38", "#46207a", "#78449f", "#be6eff")

FORMATS = {"16x9": (1920, 1080), "9x16": (1080, 1920)}


def phone(stem):
    """Write the framed phone for a capture once, return its asset file name (or None if no capture)."""
    src = os.path.join(CAP, f"iOS-default-{stem}.png")
    if not os.path.exists(src):
        return None
    name = f"{stem}.webp"
    dst = os.path.join(ASSETS, name)
    if not os.path.exists(dst) or os.path.getmtime(dst) < os.path.getmtime(src):
        os.makedirs(ASSETS, exist_ok=True)
        b.framed_device(src, b.DEVICES["iphone"], PHONE_PX).save(dst, "WEBP", quality=92, method=4)
    return name



def mock_html(kind):
    """Hook for drawn (screenshot-free) scenes: add a `mock=\"name\"` scene and return its HTML here."""
    raise ValueError(f"unknown mock {kind!r}")

def place(fmt, layout, n, i, aspect):
    """(left, top, height, rotation) for phone i of n, as stage pixels."""
    W, H = FORMATS[fmt]
    if fmt == "16x9":
        h = 940 if n == 1 else 860
        w = h * aspect
        region_l = 1000 if layout == "left" else 60
        region_w = 860
        if n == 1:
            return region_l + (region_w - w) / 2, (H - h) / 2, h, 0
        x = region_l + (region_w - w) / 2 + (-150 if i == 0 else 150)
        return x, (H - h) / 2 + (-30 if i == 0 else 40), h, -5 if i == 0 else 5
    h = 1060 if n == 1 else 900
    w = h * aspect
    if n == 1:
        return (W - w) / 2, 800, h, 0
    x = (W - w) / 2 + (-170 if i == 0 else 170)
    return x, 860 + (0 if i == 0 else 50), h, -5 if i == 0 else 5


def build(fmt, scenes):
    W, H = FORMATS[fmt]
    secs, total = [], 0
    for k, sc in enumerate(scenes):
        files = [phone(s) for s in sc.get("screens", [])]
        a = []
        for f in files:
            with Image.open(os.path.join(ASSETS, f)) as im:
                a.append(im.width / im.height)
        if sc.get("mock"):
            if fmt == "16x9":
                x0 = 1040 if sc["layout"] == "left" else 80
                mx, my, k = x0, (150 if sc["mock"] == "pdf" else 320), 1.0
            else:
                mx, my, k = 90, (840 if sc["mock"] == "pdf" else 960), 900 / 760
            pos = (f'<div class="ph mockwrap" style="left:{mx:.0f}px;top:{my:.0f}px;--rot:0deg;--i:0;--k:{k:.4f}">'
                   f'<div class="mk mk-{sc["mock"]}">{mock_html(sc["mock"])}</div></div>')
        else:
          pos = "".join(
            f'<div class="ph" style="left:{x:.0f}px;top:{y:.0f}px;height:{h:.0f}px;--rot:{r}deg;--i:{i}">'
            f'<img src="../assets/{f}" alt="" style="height:100%"></div>'
            for i, (f, asp) in enumerate(zip(files, a))
            for (x, y, h, r) in [place(fmt, sc["layout"], len(files), i, asp)]
        )
        if not sc.get("mock"):
            spec = CHIPS.get(sc["kicker"], [])
            if fmt == "16x9":
                cx = (1000 if sc["layout"] == "left" else 60) + 430
                hx, hy, hs = cx, H / 2, 1000
            else:
                cx, hx, hy, hs = W / 2, W / 2, 1330, 1100
            pos += f'<div class="halo" style="left:{hx - hs / 2:.0f}px;top:{hy - hs / 2:.0f}px;width:{hs}px;height:{hs}px"></div>'
            pos += "".join(chip_html(s, j, len(spec), fmt, sc["layout"], cx) for j, s in enumerate(spec))
        p1, _, p2 = sc["h1"].partition("|")
        bullets = "".join(f'<li style="--i:{j}">{html.escape(t)}</li>' for j, t in enumerate(sc.get("bullets", [])))
        count = ""
        if sc.get("count"):
            c = sc["count"]
            count = (f'<div class="count"><span class="num" data-to="{c["to"]}" data-prefix="{html.escape(c.get("prefix", ""))}">'
                     f'{html.escape(c.get("prefix", ""))}0</span><span class="cap">{html.escape(c.get("suffix", ""))}</span></div>')
        c1, c2, c3, glow = BGS[sc["bg"]]
        secs.append(f'''
<section class="scene {sc["layout"]}{' outro' if sc.get("outro") else ''}" data-dur="{sc["dur"]}" style="--c1:{c1};--c2:{c2};--c3:{c3};--glow:{glow}">
  <div class="bg"></div><div class="blob b1"></div><div class="blob b2"></div>
  <div class="text">
    <div class="kicker">{html.escape(sc["kicker"])}</div><div class="rule"></div>
    <h1>{html.escape(p1)}<br><span>{html.escape(p2)}</span></h1>
    <p class="sub">{html.escape(sc["sub"])}</p>
    {count}
    <ul>{bullets}</ul>
  </div>
  <div class="phones">{pos}</div>
</section>''')
        total += sc["dur"]
    return PAGE.replace("__W__", str(W)).replace("__H__", str(H)).replace("__FMT__", fmt) \
               .replace("__SCENES__", "".join(secs)).replace("__TOTAL__", str(total))


PAGE = r'''<!doctype html>
<html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>FaceVault</title>
<style>
  html,body{margin:0;height:100%;background:#000;overflow:hidden;font-family:"Lato","Segoe UI","Helvetica Neue",Arial,sans-serif}
  #stage{position:absolute;left:50%;top:50%;width:__W__px;height:__H__px;transform-origin:0 0;overflow:hidden;background:#000}
  .scene{position:absolute;inset:0;opacity:0;visibility:hidden;transition:opacity .3s ease, visibility 0s .3s;color:#fff}
  .scene.active{opacity:1;visibility:visible;transition:opacity .3s ease}
  .bg{position:absolute;inset:-10%;background:linear-gradient(115deg,var(--c1),var(--c2) 55%,var(--c3));background-size:140% 140%;animation:drift 18s ease-in-out infinite alternate}
  @keyframes drift{from{background-position:0% 40%}to{background-position:100% 60%}}
  .blob{position:absolute;border-radius:50%;filter:blur(90px);background:var(--glow);opacity:.28;animation:blob 14s ease-in-out infinite alternate}
  .b1{width:620px;height:620px;right:-120px;top:-120px}
  .b2{width:480px;height:480px;left:-140px;bottom:-160px;opacity:.18;animation-duration:19s}
  @keyframes blob{from{transform:translate(0,0) scale(1)}to{transform:translate(-70px,50px) scale(1.18)}}

  .text{position:absolute;display:flex;flex-direction:column;justify-content:center}
  .kicker{font-size:30px;letter-spacing:.12em;font-weight:700;color:var(--glow);filter:brightness(1.35)}
  .rule{width:120px;height:7px;border-radius:4px;background:#e8b048;margin:18px 0 34px}
  h1{margin:0;font-size:118px;line-height:1.04;font-weight:800;letter-spacing:-.01em}
  h1 span{color:var(--glow);filter:brightness(1.4)}
  .sub{font-size:40px;line-height:1.4;opacity:.88;margin:34px 0 0;max-width:820px}
  ul{list-style:none;padding:0;margin:34px 0 0}
  li{font-size:36px;line-height:1.35;margin:14px 0;padding-left:48px;position:relative;opacity:.95}
  li::before{content:"";position:absolute;left:0;top:.45em;width:22px;height:22px;border-radius:50%;background:var(--glow);filter:brightness(1.3)}
  .count{margin-top:30px;display:flex;align-items:baseline;gap:22px}
  .count .num{font-size:150px;font-weight:800;line-height:1;font-variant-numeric:tabular-nums}
  .count .cap{font-size:38px;opacity:.85}

  .left .text{left:110px;top:0;bottom:0;width:820px}
  .right .text{left:960px;top:0;bottom:0;width:860px}
  .phones{position:absolute;inset:0;pointer-events:none}
  .ph{position:absolute;opacity:0;transform:translateY(90px) rotate(var(--rot)) scale(.96);
      transition:transform .65s cubic-bezier(.2,.8,.2,1) calc(.05s + var(--i)*.12s), opacity .45s ease calc(.05s + var(--i)*.12s)}
  .ph img{display:block;filter:drop-shadow(0 40px 60px rgba(0,0,0,.55));animation:float 7s ease-in-out infinite alternate}
  @keyframes float{from{transform:translateY(0)}to{transform:translateY(-16px)}}
  .active .ph{opacity:1;transform:translateY(0) rotate(var(--rot)) scale(1)}

  .text>*{opacity:0;transform:translateY(34px);transition:opacity .4s ease, transform .5s cubic-bezier(.2,.8,.2,1)}
  .active .text>*{opacity:1;transform:none}
  .active .kicker{transition-delay:0s}.active .rule{transition-delay:.05s}.active h1{transition-delay:.1s}
  .active .sub{transition-delay:.22s}.active .count{transition-delay:.28s}.active ul{transition-delay:.3s}
  li{opacity:0;transform:translateX(-30px);transition:opacity .3s ease calc(.2s + var(--i)*.06s), transform .35s ease calc(.2s + var(--i)*.06s)}
  .active li{opacity:.95;transform:none}

  body.static *{transition:none!important;animation:none!important}
  body.record{cursor:none}

  /* ── Drawn mocks (no screenshots), if you add mock scenes ── */
  .mockwrap{width:760px;height:760px}
  .mk{width:760px;height:760px;position:relative;transform:scale(var(--k,1));transform-origin:0 0;color:#14202f}
  .scan{position:absolute;left:0;right:0;top:-80px;height:80px;background:linear-gradient(180deg,transparent,color-mix(in srgb,var(--glow) 38%,transparent),transparent);animation:scan 3.2s ease-in-out 1s infinite}
  @keyframes scan{from{transform:translateY(0)}to{transform:translateY(840px)}}

            opacity:0;transform:translateY(40px);transition:opacity .45s ease calc(.15s + var(--i)*.14s),transform .55s cubic-bezier(.2,.8,.2,1) calc(.15s + var(--i)*.14s)}
  @keyframes pulse{from{box-shadow:0 0 12px #f29be0}to{box-shadow:0 0 34px #f29be0}}

  /* ── Callout chips: glass cards that count up, fill and sweep beside the phones ── */
  .halo{position:absolute;border-radius:50%;background:radial-gradient(closest-side,color-mix(in srgb,var(--glow) 42%,transparent),transparent);
        opacity:0;transition:opacity .6s ease .1s;animation:halo 3.6s ease-in-out infinite alternate}
  .active .halo{opacity:.85}
  @keyframes halo{from{transform:scale(.88)}to{transform:scale(1.08)}}
  .chip{position:absolute;width:330px;box-sizing:border-box;padding:18px 22px 20px;border-radius:22px;background:rgba(10,18,34,.74);
        border:1.5px solid color-mix(in srgb,var(--glow) 75%,transparent);backdrop-filter:blur(8px);color:#fff;
        box-shadow:0 0 30px color-mix(in srgb,var(--glow) 38%,transparent);opacity:0;transform:translateY(34px) scale(.93);
        transition:opacity .4s ease calc(.6s + var(--i)*.28s),transform .6s cubic-bezier(.2,.8,.2,1) calc(.6s + var(--i)*.28s);
        animation:chipglow 2.2s ease-in-out infinite alternate}
  .active .chip{opacity:1;transform:none}
  @keyframes chipglow{from{box-shadow:0 0 18px color-mix(in srgb,var(--glow) 25%,transparent)}to{box-shadow:0 0 44px color-mix(in srgb,var(--glow) 60%,transparent)}}
  .chip b{display:block;font-size:52px;line-height:1.1;font-weight:800;font-variant-numeric:tabular-nums}
  .chip small{display:block;font-size:22px;line-height:1.25;opacity:.78;margin-top:4px}
  .trk{height:14px;border-radius:7px;background:rgba(255,255,255,.14);margin-top:12px;overflow:hidden;display:flex}
  .trk.tall{height:22px;margin-top:14px}
  .trk i{display:block;height:100%;width:0;background:#5fbdb0;box-shadow:0 0 14px currentColor;transition:width 1.2s ease calc(.9s + var(--i)*.28s)}
  .trk i.teal{background:#5fbdb0;color:#5fbdb0}.trk i.amber{background:#e0a458;color:#e0a458}.trk i.blue{background:#6aa3ff;color:#6aa3ff}
  .trk:not(.tall) i{border-radius:7px}
  .active .trk i{width:var(--w)}
  .c-ring{display:flex;align-items:center;gap:18px}
  .rg{width:96px;height:96px;flex:none}.rg svg{width:100%;height:100%;transform:rotate(-90deg)}
  .rg circle{fill:none;stroke-width:12}.rg .bgc{stroke:rgba(255,255,255,.15)}
  .rg .fg{stroke:#5fbdb0;stroke-linecap:round;stroke-dasharray:264;stroke-dashoffset:264;filter:drop-shadow(0 0 6px #5fbdb0);
          transition:stroke-dashoffset 1.4s ease calc(.9s + var(--i)*.28s)}
  .active .rg .fg{stroke-dashoffset:var(--off)}
  .fmt-9x16 .chip{width:300px;padding:14px 18px 16px}.fmt-9x16 .chip b{font-size:44px}.fmt-9x16 .chip small{font-size:20px}
  .fmt-9x16 .rg{width:76px;height:76px}.fmt-9x16 .c-ring{gap:12px}

  /* Reading flow: once the scene has landed, a glow walks down the subline and each bullet in turn while
     the rest dim, then the scene hands over. JS toggles .flow on the scene and .lit on one item. */
  .sub,li{transition-property:opacity,transform,text-shadow}
  li::before{transition:transform .3s ease, box-shadow .3s ease}
  .scene.active.flow .text .sub:not(.lit),.scene.active.flow .text li:not(.lit){opacity:.5}
  .scene.active .text .lit{opacity:1;text-shadow:0 0 26px var(--glow),0 0 6px rgba(255,255,255,.55)}
  .scene.active li.lit{transform:translateX(12px)}
  .scene.active li.lit::before{transform:scale(1.35);box-shadow:0 0 20px 5px var(--glow)}
  .flow .text .sub,.flow li{transition-delay:0s!important;transition-duration:.3s!important}

  /* Portrait stage: text over phones */
  .fmt-9x16 .left .text,.fmt-9x16 .right .text{left:80px;right:80px;width:auto;top:90px;bottom:auto;height:690px;justify-content:flex-start}
  .fmt-9x16 h1{font-size:104px}.fmt-9x16 .sub{font-size:38px;max-width:none}
  .fmt-9x16 .count .num{font-size:130px}.fmt-9x16 li{font-size:34px}
  .fmt-9x16 .rule{margin:14px 0 26px}
</style></head>
<body class="fmt-__FMT__">
<div id="stage">__SCENES__
</div>
<script>
(function(){
  var W=__W__,H=__H__,stage=document.getElementById('stage');
  var scenes=[].slice.call(document.querySelectorAll('.scene')),dur=scenes.map(function(s){return +s.dataset.dur;}),
      start=[],total=0;dur.forEach(function(d){start.push(total);total+=d;});
  var q=new URLSearchParams(location.search),loop=q.has('loop'),speed=+q.get('speed')||1,playing=!q.has('paused');
  if(q.has('record'))document.body.classList.add('record');
  var still=q.has('static');if(still)document.body.classList.add('static');
  function fit(){var k=Math.min(innerWidth/W,innerHeight/H);stage.style.transform='scale('+k+') translate(-50%,-50%)';
    stage.style.left='50%';stage.style.top='50%';}
  addEventListener('resize',fit);fit();
  /* scale about the centre: translate(-50%,-50%) is applied in stage pixels, after the scale */
  var pos=q.has('scene')?start[Math.max(0,Math.min(scenes.length-1,+q.get('scene')))]+(+q.get('at')||.01):0,cur=-1,last=null;
  function counts(el){
    [].forEach.call(el.querySelectorAll('.num'),function(n){
      var to=+n.dataset.to,pre=n.dataset.prefix||'',suf=n.dataset.suffix||'',dec=+n.dataset.dec||0,
          t0=performance.now()+(+n.dataset.delay||0),d=1100;
      function fmt(v){return pre+v.toLocaleString(undefined,{minimumFractionDigits:dec,maximumFractionDigits:dec})+suf;}
      if(still){n.textContent=fmt(to);return;}
      n.textContent=fmt(0);
      (function step(now){var k=Math.max(0,Math.min(1,(now-t0)/d)),e=1-Math.pow(1-k,3);
        n.textContent=fmt(to*e);if(k<1&&el.classList.contains('active'))requestAnimationFrame(step);})(performance.now());
    });}
  function show(i){if(i===cur)return;cur=i;scenes[i]._k=undefined;scenes.forEach(function(s,k){s.classList.toggle('active',k===i);});counts(scenes[i]);}
  function flow(i){
    var sc=scenes[i],items=sc._items||(sc._items=[].slice.call(sc.querySelectorAll('.sub, li'))),n=items.length;
    var local=pos-start[i],t0=.45,t1=dur[i]-.25,k=local<t0?-1:Math.min(n-1,Math.floor((local-t0)/((t1-t0)/n)));
    if(sc._k===k)return;sc._k=k;sc.classList.toggle('flow',k>=0);
    items.forEach(function(el,j){el.classList.toggle('lit',j===k);});}
  function idx(p){for(var i=scenes.length-1;i>=0;i--)if(p>=start[i])return i;return 0;}
  function frame(now){
    if(last===null)last=now;var dt=(now-last)/1000;last=now;
    if(playing){pos+=dt*speed;if(pos>=total){if(loop)pos=0;else{pos=total-.001;playing=false;}}}
    var si=idx(pos);show(si);flow(si);
    requestAnimationFrame(frame);}
  function go(i){i=Math.max(0,Math.min(scenes.length-1,i));pos=start[i]+.01;cur=-1;}
  addEventListener('keydown',function(e){
    if(e.code==='Space'){e.preventDefault();playing=!playing;}
    else if(e.code==='ArrowRight')go(idx(pos)+1);else if(e.code==='ArrowLeft')go(idx(pos)-1);
    else if(e.key==='r'||e.key==='R'){pos=0;cur=-1;playing=true;}
    else if(e.key==='f'||e.key==='F'){document.fullscreenElement?document.exitFullscreen():document.documentElement.requestFullscreen();}});
  addEventListener('click',function(){playing=!playing;});
  requestAnimationFrame(frame);
})();
</script></body></html>
'''


def main():
    ap = argparse.ArgumentParser(description="Build the promo page(s).")
    ap.add_argument("--format", choices=["16x9", "9x16", "both"], default="both")
    ap.add_argument("-l", "--list", action="store_true")
    args = ap.parse_args()

    ready, total = [], 0
    for sc in SCENES:
        missing = [s for s in sc.get("screens", []) if not os.path.exists(os.path.join(CAP, f"iOS-default-{s}.png"))]
        if args.list:
            print(f"{sc['dur']:>3}s  {sc['h1'].replace('|', ' ')!r:<46} {'MISSING ' + ', '.join(missing) if missing else 'ok'}")
        if missing:
            if not args.list:
                print(f"  skipped scene {sc['h1'].replace('|', ' ')!r}: no capture for {', '.join(missing)}")
            continue
        ready.append(sc)
        total += sc["dur"]
    if args.list:
        return
    if not ready:
        sys.exit("No scene has its captures.")
    for fmt in (FORMATS if args.format == "both" else [args.format]):
        os.makedirs(os.path.join(OUT, fmt), exist_ok=True)
        path = os.path.join(OUT, fmt, "index.html")
        with open(path, "w", encoding="utf-8") as f:
            f.write(build(fmt, ready))
        print(f"{fmt}: {len(ready)} scenes, {total}s -> {path}")


if __name__ == "__main__":
    main()
