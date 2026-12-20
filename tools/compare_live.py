"""
Live Side-by-Side Retail Parity Comparator for Mag-ACClient vs stock EoR acclient.exe.

Connects to both clients' loopback JSON-RPC bridges (default: retail 127.0.0.1:19850,
Mag-ACClient 127.0.0.1:19851), drives synchronized UI/world actions, captures client-area
screenshots + UI element trees + camera/sky/lighting state, and writes side-by-side PNGs,
amplified pixel-diff heatmaps, and matched-by-ElementId structural diff reports.
"""

import argparse
import json
import os
import socket
import sys
import time
from collections import defaultdict

from PIL import Image, ImageChops, ImageEnhance


class BridgeClient:
    def __init__(self, host, port, name, timeout=15.0):
        self.host = host
        self.port = port
        self.name = name
        self.timeout = timeout

    def call(self, payload, timeout=None):
        t = timeout if timeout is not None else self.timeout
        raw = (json.dumps(payload, separators=(",", ":")) + "\n").encode("utf-8")
        with socket.create_connection((self.host, self.port), timeout=t) as sock:
            sock.settimeout(t)
            sock.sendall(raw)
            buf = bytearray()
            while True:
                chunk = sock.recv(65536)
                if not chunk:
                    break
                buf.extend(chunk)
                if b"\n" in chunk:
                    break
        text = buf.decode("utf-8", errors="replace").strip()
        if not text:
            raise RuntimeError(f"{self.name}: empty response for {payload}")
        return json.loads(text.splitlines()[0])

    def wait_ready(self, timeout=30.0):
        deadline = time.time() + timeout
        last_err = None
        while time.time() < deadline:
            try:
                res = self.call({"cmd": "ping"}, timeout=2.0)
                if res.get("ok"):
                    return res
            except Exception as ex:
                last_err = ex
            time.sleep(0.4)
        raise RuntimeError(f"{self.name} bridge on {self.host}:{self.port} not ready: {last_err}")


def index_elements(ui_json):
    """Group visible elements by (id, parentId, occurrence_index) for deterministic matching."""
    counts = defaultdict(int)
    by_key = {}
    for el in ui_json.get("elements", []):
        if not el.get("visible", True):
            continue
        eid = str(el.get("id", "00000000")).upper()
        pid = str(el.get("parentId", "00000000")).upper()
        # Skip root/viewport sentinel or zero-size wrappers when matching
        occ = counts[(eid, pid)]
        counts[(eid, pid)] += 1
        by_key[(eid, pid, occ)] = el
    return by_key


def normalize_text(s):
    if s is None:
        return ""
    return s.replace("\r\n", "\n").replace("\r", "\n").strip()


def diff_ui_trees(retail_ui, mag_ui):
    r_map = index_elements(retail_ui)
    m_map = index_elements(mag_ui)

    # Also build id-only lookup so reparented elements are noted separately instead of lost
    r_by_id = defaultdict(list)
    m_by_id = defaultdict(list)
    for k, v in r_map.items():
        r_by_id[k[0]].append((k, v))
    for k, v in m_map.items():
        m_by_id[k[0]].append((k, v))

    missing = []
    extra = []
    rect_diffs = []
    state_diffs = []
    image_diffs = []
    text_diffs = []
    color_diffs = []
    matched = 0

    all_ids = sorted(set(r_by_id.keys()) | set(m_by_id.keys()))
    for eid in all_ids:
        r_list = r_by_id.get(eid, [])
        m_list = m_by_id.get(eid, [])
        pair_count = min(len(r_list), len(m_list))

        for i in range(pair_count):
            matched += 1
            _, r = r_list[i]
            _, m = m_list[i]

            dx = int(m.get("x", 0)) - int(r.get("x", 0))
            dy = int(m.get("y", 0)) - int(r.get("y", 0))
            dw = int(m.get("w", 0)) - int(r.get("w", 0))
            dh = int(m.get("h", 0)) - int(r.get("h", 0))
            if abs(dx) > 1 or abs(dy) > 1 or abs(dw) > 1 or abs(dh) > 1:
                rect_diffs.append((max(abs(dx), abs(dy), abs(dw), abs(dh)), eid, r, m, (dx, dy, dw, dh)))

            rs = str(r.get("state", "00000000")).upper()
            ms = str(m.get("state", "00000000")).upper()
            if rs != ms:
                state_diffs.append((eid, rs, ms))

            ri = str(r.get("imageDid", "00000000")).upper()
            mi = str(m.get("imageDid", "00000000")).upper()
            if ri != mi and (ri != "00000000" or mi != "00000000"):
                image_diffs.append((eid, ri, mi))

            rt = normalize_text(r.get("text"))
            mt = normalize_text(m.get("text"))
            if rt != mt and (rt or mt):
                text_diffs.append((eid, rt[:100], mt[:100]))
            elif rt:
                rc = str(r.get("textColor", "")).upper()
                mc = str(m.get("textColor", "")).upper()
                rf = str(r.get("fontId", "")).upper()
                mf = str(m.get("fontId", "")).upper()
                rh = r.get("hJust", 0)
                mh = m.get("hJust", 0)
                if (rc and mc and rc != mc) or (rf and mf and rf != mf) or (rh and mh and rh != mh):
                    color_diffs.append((eid, rf, mf, rc, mc, rh, mh, rt[:40]))

        for i in range(pair_count, len(r_list)):
            _, r = r_list[i]
            if int(r.get("w", 0)) > 0 and int(r.get("h", 0)) > 0:
                missing.append((eid, r))
        for i in range(pair_count, len(m_list)):
            _, m = m_list[i]
            if int(m.get("w", 0)) > 0 and int(m.get("h", 0)) > 0:
                extra.append((eid, m))

    rect_diffs.sort(key=lambda t: -t[0])
    return {
        "matched": matched,
        "missing": missing,
        "extra": extra,
        "rect_diffs": rect_diffs,
        "state_diffs": state_diffs,
        "image_diffs": image_diffs,
        "text_diffs": text_diffs,
        "color_diffs": color_diffs,
    }


def compare_images(retail_png, mag_png, side_png, diff_png):
    r_img = Image.open(retail_png).convert("RGB")
    m_img = Image.open(mag_png).convert("RGB")

    # Side-by-side canvas
    h = max(r_img.height, m_img.height)
    side = Image.new("RGB", (r_img.width + m_img.width + 4, h), (32, 32, 32))
    side.paste(r_img, (0, 0))
    side.paste(m_img, (r_img.width + 4, 0))
    side.save(side_png)

    # Pixel diff over overlapping region
    w = min(r_img.width, m_img.width)
    hh = min(r_img.height, m_img.height)
    r_crop = r_img.crop((0, 0, w, hh))
    m_crop = m_img.crop((0, 0, w, hh))
    diff = ImageChops.difference(r_crop, m_crop)
    amplified = ImageEnhance.Brightness(diff).enhance(4.0)
    amplified.save(diff_png)

    # Compute channel MAE and MedAE using histogram (zero numpy dependency)
    hist = diff.histogram()  # 256 R + 256 G + 256 B
    total = w * hh * 3
    weighted_sum = 0
    counts = [0] * 256
    for ch in range(3):
        base = ch * 256
        for v in range(256):
            c = hist[base + v]
            counts[v] += c
            weighted_sum += c * v
    mae = weighted_sum / max(1, total)
    half = total // 2
    acc = 0
    med = 0
    for v in range(256):
        acc += counts[v]
        if acc >= half:
            med = v
            break
    within16 = sum(counts[:17]) * 100.0 / max(1, total)
    return {
        "retailSize": (r_img.width, r_img.height),
        "magSize": (m_img.width, m_img.height),
        "mae": mae,
        "medae": med,
        "within16Pct": within16,
    }


def write_diff_report(name, img_stats, ui_diff, retail_ui, mag_ui, out_txt):
    lines = []
    lines.append(f"=== LIVE PARITY DIFF: {name} ===")
    lines.append(
        f"Retail: {img_stats['retailSize'][0]}x{img_stats['retailSize'][1]} phase={retail_ui.get('phase')} "
        f"| Mag: {img_stats['magSize'][0]}x{img_stats['magSize'][1]} phase={mag_ui.get('phase')}"
    )
    lines.append(
        f"Pixels: MAE={img_stats['mae']:.2f}/255  MedAE={img_stats['medae']}/255  Within16={img_stats['within16Pct']:.1f}%"
    )
    lines.append(
        f"UI Elements: matched={ui_diff['matched']}  missing_in_mag={len(ui_diff['missing'])}  "
        f"extra_in_mag={len(ui_diff['extra'])}  rect={len(ui_diff['rect_diffs'])}  "
        f"state={len(ui_diff['state_diffs'])}  image={len(ui_diff['image_diffs'])}  "
        f"text={len(ui_diff['text_diffs'])}  style={len(ui_diff['color_diffs'])}"
    )

    if ui_diff["missing"]:
        lines.append("\n-- MISSING IN MAG (visible in retail) --")
        for eid, r in ui_diff["missing"][:40]:
            lines.append(
                f"  0x{eid} parent=0x{r.get('parentId')} type={r.get('type')} rect=({r.get('x')},{r.get('y')},{r.get('w')}x{r.get('h')}) "
                f"img=0x{r.get('imageDid')} text={repr(normalize_text(r.get('text'))[:60])}"
            )

    if ui_diff["extra"]:
        lines.append("\n-- EXTRA IN MAG (hidden/absent in retail) --")
        for eid, m in ui_diff["extra"][:40]:
            lines.append(
                f"  0x{eid} parent=0x{m.get('parentId')} type={m.get('type')} rect=({m.get('x')},{m.get('y')},{m.get('w')}x{m.get('h')}) "
                f"img=0x{m.get('imageDid')} text={repr(normalize_text(m.get('text'))[:60])}"
            )

    if ui_diff["rect_diffs"]:
        lines.append("\n-- RECT DIFFS (>1px) --")
        for _, eid, r, m, (dx, dy, dw, dh) in ui_diff["rect_diffs"][:40]:
            lines.append(
                f"  0x{eid} retail=({r.get('x')},{r.get('y')},{r.get('w')}x{r.get('h')}) "
                f"mag=({m.get('x')},{m.get('y')},{m.get('w')}x{m.get('h')}) delta=(dx={dx:+d},dy={dy:+d},dw={dw:+d},dh={dh:+d})"
            )

    if ui_diff["image_diffs"]:
        lines.append("\n-- IMAGE DID DIFFS --")
        for eid, ri, mi in ui_diff["image_diffs"][:40]:
            lines.append(f"  0x{eid} retail=0x{ri} mag=0x{mi}")

    if ui_diff["state_diffs"]:
        lines.append("\n-- STATE DIFFS --")
        for eid, rs, ms in ui_diff["state_diffs"][:40]:
            lines.append(f"  0x{eid} retail=0x{rs} mag=0x{ms}")

    if ui_diff["text_diffs"]:
        lines.append("\n-- TEXT DIFFS --")
        for eid, rt, mt in ui_diff["text_diffs"][:40]:
            lines.append(f"  0x{eid}\n    retail: {repr(rt)}\n    mag   : {repr(mt)}")

    if ui_diff["color_diffs"]:
        lines.append("\n-- FONT / COLOR / ALIGN DIFFS --")
        for eid, rf, mf, rc, mc, rh, mh, sample in ui_diff["color_diffs"][:40]:
            lines.append(
                f"  0x{eid} font=({rf} vs {mf}) color=({rc} vs {mc}) hJust=({rh} vs {mh}) text={repr(sample)}"
            )

    with open(out_txt, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")


def capture_pair(retail, mag, name, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    retail.call({"cmd": "wait_frames", "count": 4})
    mag.call({"cmd": "wait_frames", "count": 4})

    r_png = os.path.abspath(os.path.join(out_dir, f"{name}_retail.png"))
    m_png = os.path.abspath(os.path.join(out_dir, f"{name}_mag.png"))
    r_ui_path = os.path.abspath(os.path.join(out_dir, f"{name}_retail.ui.json"))
    m_ui_path = os.path.abspath(os.path.join(out_dir, f"{name}_mag.ui.json"))

    r_shot = retail.call({"cmd": "screenshot", "path": r_png})
    m_shot = mag.call({"cmd": "screenshot", "path": m_png})
    if not r_shot.get("ok"):
        raise RuntimeError(f"retail screenshot failed: {r_shot}")
    if not m_shot.get("ok"):
        raise RuntimeError(f"mag screenshot failed: {m_shot}")

    r_ui_res = retail.call({"cmd": "dump_ui", "visibleOnly": True, "path": r_ui_path})
    m_ui_res = mag.call({"cmd": "dump_ui", "visibleOnly": True, "path": m_ui_path})
    if not r_ui_res.get("ok"):
        raise RuntimeError(f"retail dump_ui failed: {r_ui_res}")
    if not m_ui_res.get("ok"):
        raise RuntimeError(f"mag dump_ui failed: {m_ui_res}")

    with open(r_ui_path, "r", encoding="utf-8") as f:
        retail_ui = json.load(f)
    with open(m_ui_path, "r", encoding="utf-8") as f:
        mag_ui = json.load(f)

    side_png = os.path.join(out_dir, f"{name}_sidebyside.png")
    diff_png = os.path.join(out_dir, f"{name}_diff.png")
    diff_txt = os.path.join(out_dir, f"{name}_diff.txt")

    img_stats = compare_images(r_png, m_png, side_png, diff_png)
    ui_diff = diff_ui_trees(retail_ui, mag_ui)
    write_diff_report(name, img_stats, ui_diff, retail_ui, mag_ui, diff_txt)

    print(
        f"[CAPTURE {name}] {img_stats['retailSize'][0]}x{img_stats['retailSize'][1]} vs {img_stats['magSize'][0]}x{img_stats['magSize'][1]} "
        f"MAE={img_stats['mae']:.2f} MedAE={img_stats['medae']} W16={img_stats['within16Pct']:.1f}% | "
        f"match={ui_diff['matched']} miss={len(ui_diff['missing'])} extra={len(ui_diff['extra'])} "
        f"rect={len(ui_diff['rect_diffs'])} img={len(ui_diff['image_diffs'])} text={len(ui_diff['text_diffs'])} style={len(ui_diff['color_diffs'])}"
    )
    return img_stats, ui_diff


def run_steps(retail, mag, steps, out_dir):
    for step in steps:
        action = step["action"]
        target = step.get("target", "both")
        clients = []
        if target in ("both", "retail") and retail is not None:
            clients.append(retail)
        if target in ("both", "mag") and mag is not None:
            clients.append(mag)

        if action == "capture":
            capture_pair(retail, mag, step["name"], out_dir)
        elif action == "sleep":
            time.sleep(float(step.get("seconds", 0.5)))
        elif action == "dump_state":
            for c in clients:
                res = c.call({"cmd": "dump_state"})
                out_path = os.path.join(out_dir, f"{step['name']}_{c.name}_state.json")
                with open(out_path, "w", encoding="utf-8") as f:
                    json.dump(res, f, indent=2)
                print(f"[STATE {step['name']} {c.name}] saved -> {out_path}")
        else:
            payload = {k: v for k, v in step.items() if k not in ("action", "target")}
            payload["cmd"] = action
            for c in clients:
                res = c.call(payload)
                if not res.get("ok"):
                    print(f"[WARN {c.name}] {payload} -> {res}")


SCENARIOS = {
    "pregame": [
        {"action": "capture", "name": "01_charselect"},
        {"action": "click_id", "id": "0x100003A0"},
        {"action": "sleep", "seconds": 0.6},
        {"action": "click_id", "id": "0x100003BF"},
        {"action": "sleep", "seconds": 0.3},
        {"action": "capture", "name": "02_chargen_heritage_aluvian"},
        {"action": "click_id", "id": "0x10000590"},
        {"action": "sleep", "seconds": 0.3},
        {"action": "capture", "name": "03_chargen_heritage_umbraen"},
        {"action": "click_id", "id": "0x100003BF"},
        {"action": "sleep", "seconds": 0.2},
        {"action": "click_id", "id": "0x100003F0"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "click_id", "id": "0x100003DA"},
        {"action": "sleep", "seconds": 0.3},
        {"action": "capture", "name": "04_chargen_profession"},
        {"action": "click_id", "id": "0x100003F1"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "05_chargen_skills"},
        {"action": "click_id", "id": "0x100003F2"},
        {"action": "sleep", "seconds": 0.6},
        {"action": "click_id", "id": "0x100003A8"},
        {"action": "sleep", "seconds": 0.3},
        {"action": "capture", "name": "06_chargen_appearance_face"},
        {"action": "click_id", "id": "0x100003B0"},
        {"action": "sleep", "seconds": 0.3},
        {"action": "capture", "name": "07_chargen_appearance_eyes"},
        {"action": "click_id", "id": "0x100003AA"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "08_chargen_appearance_clothes"},
        {"action": "click_id", "id": "0x100003F3"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "09_chargen_town"},
        {"action": "click_id", "id": "0x100003F4"},
        {"action": "sleep", "seconds": 0.6},
        {"action": "capture", "name": "10_chargen_summary"},
    ],
    "inworld": [
        {"action": "capture", "name": "01_hud_default"},
        {"action": "click_id", "id": "0x100001B1"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "02_panel_inventory"},
        {"action": "click_id", "id": "0x10000199"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "03_panel_character"},
        {"action": "click_id", "id": "0x10000198"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "04_panel_spellbook"},
        {"action": "click_id", "id": "0x10000197"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "05_panel_social"},
        {"action": "click_id", "id": "0x1000019B"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "06_panel_map"},
        {"action": "click_id", "id": "0x10000558"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "07_panel_journal"},
        {"action": "click_id", "id": "0x1000019A"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "08_panel_options"},
        {"action": "dump_state", "name": "09_world"},
    ],
}


def main():
    parser = argparse.ArgumentParser(description="Live Side-by-Side Retail Parity Comparator")
    parser.add_argument("--retail-port", type=int, default=19850)
    parser.add_argument("--mag-port", type=int, default=19851)
    parser.add_argument("--out", default="live-parity-out")
    parser.add_argument("--scenario", choices=sorted(SCENARIOS.keys()))
    parser.add_argument("--steps", help="Path to JSON array of steps")
    parser.add_argument("--cmd", help="One-shot JSON command to send")
    parser.add_argument("--target", choices=["both", "retail", "mag"], default="both")
    parser.add_argument("--capture", help="Capture single named comparison pair immediately")
    args = parser.parse_args()

    retail = BridgeClient("127.0.0.1", args.retail_port, "retail") if args.target in ("both", "retail") else None
    mag = BridgeClient("127.0.0.1", args.mag_port, "mag") if args.target in ("both", "mag") else None

    if args.cmd:
        payload = json.loads(args.cmd)
        if retail:
            print("retail:", json.dumps(retail.call(payload)))
        if mag:
            print("mag:", json.dumps(mag.call(payload)))
        return

    if retail:
        r_info = retail.wait_ready()
        print("retail ready:", r_info)
    if mag:
        m_info = mag.wait_ready()
        print("mag ready:", m_info)

    if args.capture:
        capture_pair(retail, mag, args.capture, args.out)
        return

    if args.steps:
        with open(args.steps, "r", encoding="utf-8") as f:
            steps = json.load(f)
        run_steps(retail, mag, steps, args.out)
        return

    if args.scenario:
        run_steps(retail, mag, SCENARIOS[args.scenario], args.out)
        return

    print("Nothing requested; specify --scenario, --steps, --capture, or --cmd.")


if __name__ == "__main__":
    main()
