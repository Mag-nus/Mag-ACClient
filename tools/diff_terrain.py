"""Numeric comparison of the retail client's terrain with ours, over the pixels that are terrain in both.

For every <prefix>*.png that has a <name>.camera.json and a <name>-ours.png next to it (written by compare_retail.py) it reports
the median absolute difference per channel, on the pictures as they are and on blurred copies (the blur keeps the colour and
the blend shapes and drops the texture grain), and the share of pixels within a tolerance. It also writes <name>-diff.png:
retail, ours and the difference side by side.

The pixels counted are those where our picture is not sky and which are outside the retail user interface and the character (fixed
rectangles as fractions of the client area, for the default interface layout). Buildings and other objects the retail picture
has and ours does not are not masked: they count as differences, so the medians are the figures to read, not the means.

Usage: py diff_terrain.py <results folder> <file prefix> [--scale 2] [--tolerance 24]
Needs Python 3 with Pillow and numpy.
"""
import argparse
import glob
import json
import os

import numpy as np
from PIL import Image, ImageFilter

parser = argparse.ArgumentParser()
parser.add_argument("folder")
parser.add_argument("prefix")
parser.add_argument("--full-ui", action="store_true", help="mask the places of the whole retail interface (captures taken without ui hide)")
parser.add_argument("--inset-top", type=int, default=11, help="rows at the top of the client area the retail 3D view does not cover")
parser.add_argument("--scale", type=int, default=2)
parser.add_argument("--tolerance", type=int, default=24)
args = parser.parse_args()

# x0, y0, x1, y1 as fractions of the client area: plugin window, chat and radar, vitals, shortcut bar, character, title text.
UI_RECTS = [(0.0, 0.0, 0.2, 0.46), (0.0, 0.76, 0.46, 1.0), (0.46, 0.76, 0.6, 1.0), (0.74, 0.84, 1.0, 1.0), (0.43, 0.20, 0.57, 0.80), (0.4, 0.0, 0.6, 0.04)]
# With the interface hidden (the plugin's ui hide step) only the character and a row of shortcut icons are left of it.
HIDDEN_UI_RECTS = [(0.43, 0.20, 0.57, 0.88), (0.14, 0.77, 0.30, 0.81)]
SKY = np.array([115, 158, 217])  # our clear colour, 0.45 0.62 0.85
BLUR = 6

for json_path in sorted(glob.glob(os.path.join(args.folder, args.prefix + "*.camera.json"))):
    stem = json_path[:-len(".camera.json")]
    ours_path = stem + "-ours.png"
    if not os.path.exists(stem + ".png") or not os.path.exists(ours_path):
        continue

    camera = json.load(open(json_path))
    width = camera["clientWidth"] // args.scale
    height = (camera["clientHeight"] - args.inset_top) // args.scale
    x, y = camera["clientX"], camera["clientY"] + args.inset_top
    retail = Image.open(stem + ".png").convert("RGB").crop((x, y, x + camera["clientWidth"], y + camera["clientHeight"] - args.inset_top)).resize((width, height))
    ours = Image.open(ours_path).convert("RGB").resize((width, height))

    mask = np.abs(np.asarray(ours).astype(int) - SKY).sum(axis=2) > 30
    mask &= np.asarray(retail).sum(axis=2) > 0  # rows below the screen edge are black in the screenshot
    for x0, y0, x1, y1 in UI_RECTS if args.full_ui else HIDDEN_UI_RECTS:
        mask[int(y0 * height):int(y1 * height), int(x0 * width):int(x1 * width)] = False

    def stats(a, b):
        diff = np.abs(np.asarray(a).astype(int) - np.asarray(b).astype(int))
        sel = diff[mask]
        return np.median(sel, axis=0), (sel.max(axis=1) <= args.tolerance).mean()

    raw, raw_ok = stats(retail, ours)
    soft, soft_ok = stats(retail.filter(ImageFilter.GaussianBlur(BLUR)), ours.filter(ImageFilter.GaussianBlur(BLUR)))
    print("%-48s pixels %6d  median |diff| RGB raw %s blurred %s  within %d: raw %3.0f%% blurred %3.0f%%" % (
        os.path.basename(stem), mask.sum(), raw.astype(int), soft.astype(int), args.tolerance, raw_ok * 100, soft_ok * 100))

    heat = np.abs(np.asarray(retail).astype(int) - np.asarray(ours).astype(int)).max(axis=2).clip(0, 128) * 2
    heat[~mask] = 0
    out = Image.new("RGB", (width * 3, height))
    out.paste(retail, (0, 0))
    out.paste(ours, (width, 0))
    out.paste(Image.fromarray(heat.astype(np.uint8)).convert("RGB"), (width * 2, 0))
    out.save(stem + "-diff.png")
