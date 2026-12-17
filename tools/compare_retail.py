"""Renders Mag-ACClient's terrain from the camera of each retail screenshot and writes retail-over-ours comparison images.

Input: the screenshots of the ClassicACE Tester plugin's scenario (for example scenarios/terrain-compare.txt), each with a
<name>.camera.json next to it: the cell, the landblock-local origin and the quaternion of the client's viewer, the game field of view and
the client area of the window. The retail vertical field of view is gameFov / (aspect - 0.1) (SmartBox::RenderNormalMode).

Usage: py compare_retail.py <results folder> <file prefix> [--dats folder] [--exe Mag-ACClient.exe] [--radius 5] [--scale 2] [--detail] [--sky | --sky-group n --sky-time 0.5]
Needs Python 3 with Pillow. The dats must be the ones the retail client ran with.
"""
import argparse
import glob
import json
import math
import os
import subprocess
import sys

from PIL import Image

parser = argparse.ArgumentParser()
parser.add_argument("folder")
parser.add_argument("prefix")
parser.add_argument("--dats", default="Dats")
parser.add_argument("--exe", default=os.path.join(os.path.dirname(__file__), "..", "Source", "Mag-ACClient", "bin", "x64", "Debug", "net10.0", "Mag-ACClient.exe"))
parser.add_argument("--radius", default="5")
parser.add_argument("--sky-group", default=None, help="the day group whose lighting and fog to use (default: the client's plain lighting, no fog)")
parser.add_argument("--sky-time", default="0.5")
parser.add_argument("--tex-detail", default="0", help="the landscape texture detail setting, 0 Full to 3 (sixteenth)")
parser.add_argument("--filter", default="trilinear", choices=["bilinear", "trilinear"], help="the retail client's texture filtering preference")
parser.add_argument("--sky", action="store_true", help="use the day group the plugin recorded in the camera file, with --sky-time (the time of day the camera file records is not the one the client lit with after a jump of the sky time)")
parser.add_argument("--lod", default="on", choices=["on", "off"], help="draw far landblocks with fewer cells and smaller textures, as the retail client does")
parser.add_argument("--inset-top", type=int, default=11, help="rows at the top of the client area the retail 3D view does not cover (measured against the screenshots)")
parser.add_argument("--measured-light", action="store_true", help="use the lighting and fog the plugin read from the retail client (the camera file's lighting and fog)")
parser.add_argument("--sky-objects", default="on", choices=["on", "off"], help="draw the sky objects")
parser.add_argument("--detail", action="store_true", help="draw the landscape detail texture, for a retail client with Landscape Detail Textures on")
parser.add_argument("--scale", type=int, default=2, help="the retail picture is divided by this before it is compared")
args = parser.parse_args()

for json_path in sorted(glob.glob(os.path.join(args.folder, args.prefix + "*.camera.json"))):
    stem = json_path[:-len(".camera.json")]
    if not os.path.exists(stem + ".png"):
        continue

    camera = json.load(open(json_path))
    width = camera["clientWidth"] // args.scale
    height = (camera["clientHeight"] - args.inset_top) // args.scale
    fov = math.degrees(camera["gameFov"] / (camera["clientWidth"] / (camera["clientHeight"] - args.inset_top) - 0.1))

    ours = stem + "-ours.png"
    subprocess.run([
        args.exe, "--dats", args.dats, "--cell", camera["cell"],
        "--origin", ",".join(repr(v) for v in camera["origin"]),
        "--quat", ",".join(repr(v) for v in camera["quaternionWXYZ"]),
        "--fov", repr(fov), "--size", "%dx%d" % (width, height), "--radius", args.radius, "--detail", "on" if args.detail else "off", "--filter", args.filter, "--lod", args.lod, "--sky-objects", args.sky_objects, "--tex-detail", args.tex_detail, "--screenshot", ours] + (["--light-from", json_path] if args.measured_light and camera.get("lighting") else ["--sky-group", str(camera["dayGroup"]), "--sky-time", args.sky_time] if args.sky and camera.get("dayGroup", -1) >= 0 else ["--sky-group", args.sky_group, "--sky-time", args.sky_time] if args.sky_group is not None else []), check=True)

    x, y = camera["clientX"], camera["clientY"] + args.inset_top
    retail = Image.open(stem + ".png").convert("RGB").crop((x, y, x + camera["clientWidth"], y + camera["clientHeight"] - args.inset_top)).resize((width, height))
    mine = Image.open(ours).convert("RGB").resize((width, height))

    both = Image.new("RGB", (width, height * 2))
    both.paste(retail, (0, 0))
    both.paste(mine, (0, height))
    both.save(stem + "-compare.png")
    print(os.path.basename(stem), "fov %.2f" % fov, "->", stem + "-compare.png")
