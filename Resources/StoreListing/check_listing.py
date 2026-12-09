#!/usr/bin/env python3
"""Checks every store-listing file against its console limit.   python3 check_listing.py"""
import os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__))
def read(n): return open(os.path.join(HERE, n), encoding="utf-8").read().strip()
bad = 0
def check(label, text, limit):
    global bad
    ok = len(text) <= limit
    bad += not ok
    print(f"{'OK  ' if ok else 'OVER'} {label:<34} {len(text):>5} / {limit}")
check("Play short description", read("play-short-description.txt"), 80)
check("Play full description", read("play-full-description.html"), 4000)
check("App Store description", read("appstore-description.txt"), 4000)
for line in read("appstore-fields.txt").splitlines():
    m = re.match(r"^(Name|Subtitle|Promotional text|Keywords) \((\d+)\):\s*(.*)$", line)
    if m: check("App Store " + m.group(1).lower(), m.group(3).strip(), int(m.group(2)))
if "<" in read("appstore-description.txt"):
    bad += 1; print("OVER App Store description contains '<' (App Store shows tags literally)")
kw = [k for k in re.split(r",", re.search(r"Keywords.*?:\s*(.*)", read("appstore-fields.txt")).group(1)) if k]
name = (re.search(r"Name.*?:\s*(.*)", read("appstore-fields.txt")).group(1) + " " + re.search(r"Subtitle.*?:\s*(.*)", read("appstore-fields.txt")).group(1)).lower()
dup = [k for k in kw if k.lower() in name]
if dup: print("WARN keywords repeat words from the name/subtitle (wasted space):", ", ".join(dup))
sys.exit(1 if bad else 0)
