"""
Live Side-by-Side Retail Parity Comparator for Mag-ACClient vs stock EoR acclient.exe.

Connects to both clients' loopback JSON-RPC bridges (default: retail 127.0.0.1:19850,
Mag-ACClient 127.0.0.1:19851), drives synchronized UI/world actions, captures client-area
screenshots + UI element trees + camera/sky/lighting state, and writes:
  - side-by-side PNGs & amplified diff heatmaps
  - matched structural + text-style + line-layout diff reports (zero silent skips)
  - per-element pixel diffs with automatic (dx, dy) sub-element alignment shift detection
  - connected-component pixel-diff hotspots + 4x zoomed contact sheets
  - cross-screen summary.json / summary.txt and optional hit-test / hover sweeps
"""

import argparse
import glob
import json
import os
import socket
import sys
import time
from collections import defaultdict, deque

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageEnhance

# Known dynamic 3D preview / world viewport element IDs (excluded from pure-UI hotspot masking unless --include-3d).
VIEWPORT_3D_IDS = {
    "100003A4",  # CharGen 3D character turntable viewport
    "100003BB",  # CharGen Appearance 3D character viewport
    "10000406",  # CharGen Summary 3D character viewport
    "100003C8",  # CharGen heritage background 3D preview
    "10000181",  # In-world 3D viewport
    "100001E9",  # Paperdoll 3D viewport (if dynamic)
    "10000571",  # Barber 3D head preview
}

# Element types that are dynamic 3D viewports in retail UI.
VIEWPORT_3D_TYPES = {0x10000034, 0x10000032}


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


def norm_hex(val):
    if val is None:
        return "00000000"
    s = str(val).strip().upper()
    if s.startswith("0X"):
        s = s[2:]
    if not s:
        return "00000000"
    return s.zfill(8)


def normalize_newlines(s):
    if s is None:
        return ""
    return s.replace("\r\n", "\n").replace("\r", "\n")


def normalize_text(s):
    return normalize_newlines(s).strip()


def visible_elements(ui_json):
    out = []
    for el in ui_json.get("elements", []):
        if not el.get("visible", True):
            continue
        out.append(el)
    return out


def match_elements(r_els, m_els):
    """
    Spatially and parent-aware matching of visible elements by ElementId.
    Avoids arbitrary array-order vs DFS-order mismatches for duplicate IDs.
    Returns (pairs, missing_in_mag, extra_in_mag) where pairs is list of (eid, r, m, reparented).
    """
    r_by_id = defaultdict(list)
    m_by_id = defaultdict(list)
    for idx, el in enumerate(r_els):
        r_by_id[norm_hex(el.get("id"))].append((idx, el))
    for idx, el in enumerate(m_els):
        m_by_id[norm_hex(el.get("id"))].append((idx, el))

    pairs = []
    missing = []
    extra = []

    def pair_cost(r, m, same_parent):
        dx = abs(int(m.get("x", 0)) - int(r.get("x", 0)))
        dy = abs(int(m.get("y", 0)) - int(r.get("y", 0)))
        dw = abs(int(m.get("w", 0)) - int(r.get("w", 0)))
        dh = abs(int(m.get("h", 0)) - int(r.get("h", 0)))
        rt = normalize_text(r.get("text"))
        mt = normalize_text(m.get("text"))
        text_pen = 0 if rt == mt else 50
        parent_pen = 0 if same_parent else 10000
        return parent_pen + dx + dy + (dw + dh) * 0.5 + text_pen

    for eid in sorted(set(r_by_id.keys()) | set(m_by_id.keys())):
        r_list = r_by_id.get(eid, [])
        m_list = m_by_id.get(eid, [])
        if not r_list:
            for _, m in m_list:
                if int(m.get("w", 0)) > 0 and int(m.get("h", 0)) > 0:
                    extra.append((eid, m))
            continue
        if not m_list:
            for _, r in r_list:
                if int(r.get("w", 0)) > 0 and int(r.get("h", 0)) > 0:
                    missing.append((eid, r))
            continue

        if len(r_list) == 1 and len(m_list) == 1:
            r = r_list[0][1]
            m = m_list[0][1]
            reparented = norm_hex(r.get("parentId")) != norm_hex(m.get("parentId"))
            pairs.append((eid, r, m, reparented))
            continue

        # Greedy minimum-cost bipartite matching (small N per duplicate ID).
        cand = []
        for ri, (_, r) in enumerate(r_list):
            rp = norm_hex(r.get("parentId"))
            for mi, (_, m) in enumerate(m_list):
                mp = norm_hex(m.get("parentId"))
                cand.append((pair_cost(r, m, rp == mp), ri, mi, rp != mp))
        cand.sort(key=lambda t: t[0])

        used_r = set()
        used_m = set()
        for _, ri, mi, reparented in cand:
            if ri in used_r or mi in used_m:
                continue
            used_r.add(ri)
            used_m.add(mi)
            pairs.append((eid, r_list[ri][1], m_list[mi][1], reparented))

        for ri, (_, r) in enumerate(r_list):
            if ri not in used_r and int(r.get("w", 0)) > 0 and int(r.get("h", 0)) > 0:
                missing.append((eid, r))
        for mi, (_, m) in enumerate(m_list):
            if mi not in used_m and int(m.get("w", 0)) > 0 and int(m.get("h", 0)) > 0:
                extra.append((eid, m))

    return pairs, missing, extra


def diff_ui_trees(retail_ui, mag_ui):
    r_els = visible_elements(retail_ui)
    m_els = visible_elements(mag_ui)
    pairs, missing, extra = match_elements(r_els, m_els)

    rect_diffs = []
    rect_1px_diffs = []
    parent_diffs = []
    state_diffs = []
    image_diffs = []
    mask_diffs = []
    zlevel_diffs = []
    region_style_diffs = []
    text_diffs = []
    whitespace_diffs = []
    style_diffs = []
    margin_diffs = []
    line_layout_diffs = []

    for eid, r, m, reparented in pairs:
        if reparented:
            parent_diffs.append((eid, norm_hex(r.get("parentId")), norm_hex(m.get("parentId"))))

        dx = int(m.get("x", 0)) - int(r.get("x", 0))
        dy = int(m.get("y", 0)) - int(r.get("y", 0))
        dw = int(m.get("w", 0)) - int(r.get("w", 0))
        dh = int(m.get("h", 0)) - int(r.get("h", 0))
        max_d = max(abs(dx), abs(dy), abs(dw), abs(dh))
        if max_d > 1:
            rect_diffs.append((max_d, eid, r, m, (dx, dy, dw, dh)))
        elif max_d == 1:
            rect_1px_diffs.append((max_d, eid, r, m, (dx, dy, dw, dh)))

        rs = norm_hex(r.get("state"))
        ms = norm_hex(m.get("state"))
        if rs != ms:
            state_diffs.append((eid, rs, ms))

        ri = norm_hex(r.get("imageDid"))
        mi = norm_hex(m.get("imageDid"))
        if ri != mi and (ri != "00000000" or mi != "00000000"):
            image_diffs.append((eid, ri, mi))

        rmask = norm_hex(r.get("maskDid"))
        mmask = norm_hex(m.get("maskDid"))
        if rmask != mmask and (rmask != "00000000" or mmask != "00000000"):
            mask_diffs.append((eid, rmask, mmask))

        if "zLevel" in r and "zLevel" in m and int(r["zLevel"]) != int(m["zLevel"]):
            zlevel_diffs.append((eid, int(r["zLevel"]), int(m["zLevel"])))

        # Extended region properties (when both bridges export them)
        reg_notes = []
        if "blitMode" in r and "blitMode" in m and r["blitMode"] != m["blitMode"]:
            reg_notes.append(f"blitMode={r['blitMode']} vs {m['blitMode']}")
        if "alpha" in r and "alpha" in m and abs(float(r["alpha"]) - float(m["alpha"])) > 0.02:
            reg_notes.append(f"alpha={r['alpha']:.2f} vs {m['alpha']:.2f}")
        if "drawAfterChildren" in r and "drawAfterChildren" in m and bool(r["drawAfterChildren"]) != bool(m["drawAfterChildren"]):
            reg_notes.append(f"drawAfter={r['drawAfterChildren']} vs {m['drawAfterChildren']}")
        if "tilingOffset" in r and "tilingOffset" in m and r["tilingOffset"] != m["tilingOffset"]:
            reg_notes.append(f"tileOff={r['tilingOffset']} vs {m['tilingOffset']}")
        if reg_notes:
            region_style_diffs.append((eid, ", ".join(reg_notes)))

        # Text content + whitespace checks
        rt_raw = normalize_newlines(r.get("text"))
        mt_raw = normalize_newlines(m.get("text"))
        rt = rt_raw.strip()
        mt = mt_raw.strip()
        if rt != mt and (rt or mt):
            text_diffs.append((eid, rt[:120], mt[:120]))
        elif rt_raw != mt_raw and (rt_raw or mt_raw):
            whitespace_diffs.append((eid, rt_raw[:120], mt_raw[:120]))

        # Font / Color / Alignment / Outline / Scroll checks — run ALWAYS when text is present, independent of text equality!
        has_text = bool(rt or mt)
        r_is_text = "text" in r and r.get("text") is not None
        m_is_text = "text" in m and m.get("text") is not None
        if has_text and r_is_text and m_is_text:
            notes = []
            rf = norm_hex(r.get("fontId"))
            mf = norm_hex(m.get("fontId"))
            if rf != mf and (rf != "00000000" or mf != "00000000"):
                notes.append(f"font=({rf} vs {mf})")

            rc = norm_hex(r.get("textColor"))
            mc = norm_hex(m.get("textColor"))
            if rc != mc and (rc != "00000000" or mc != "00000000"):
                notes.append(f"color=({rc} vs {mc})")

            if "hJust" in r and "hJust" in m and r["hJust"] is not None and m["hJust"] is not None:
                if int(r["hJust"]) != int(m["hJust"]):
                    notes.append(f"hJust=({r['hJust']} vs {m['hJust']})")

            if "vJust" in r and "vJust" in m and r["vJust"] is not None and m["vJust"] is not None:
                if int(r["vJust"]) != int(m["vJust"]):
                    notes.append(f"vJust=({r['vJust']} vs {m['vJust']})")

            if "outlineEnabled" in r and "outlineEnabled" in m:
                ro = bool(r["outlineEnabled"])
                mo = bool(m["outlineEnabled"])
                if ro != mo:
                    notes.append(f"outline=({ro} vs {mo})")
                elif ro and "outlineColor" in r and "outlineColor" in m:
                    roc = norm_hex(r.get("outlineColor"))
                    moc = norm_hex(m.get("outlineColor"))
                    if roc != moc:
                        notes.append(f"outlineColor=({roc} vs {moc})")

            if "oneLine" in r and "oneLine" in m and bool(r["oneLine"]) != bool(m["oneLine"]):
                notes.append(f"oneLine=({r['oneLine']} vs {m['oneLine']})")

            if "scrollY" in r and "scrollY" in m and abs(int(r["scrollY"]) - int(m["scrollY"])) > 0:
                notes.append(f"scrollY=({r['scrollY']} vs {m['scrollY']})")

            if notes:
                style_diffs.append((eid, ", ".join(notes), (rt or mt)[:50]))

            # Margins check
            if "margins" in r and "margins" in m and r["margins"] is not None and m["margins"] is not None:
                rm = r["margins"]
                mm = m["margins"]
                if rm != mm:
                    margin_diffs.append((eid, rm, mm, (rt or mt)[:40]))

            # Per-line layout check (line count, widths, heights, start indices, glyph runs)
            if "lines" in r and "lines" in m and r["lines"] is not None and m["lines"] is not None:
                rl = r["lines"]
                ml = m["lines"]
                ln_notes = []
                if len(rl) != len(ml):
                    ln_notes.append(f"lineCount=({len(rl)} vs {len(ml)})")
                for li in range(min(len(rl), len(ml))):
                    a, b = rl[li], ml[li]
                    if a.get("idx") != b.get("idx") or abs(int(a.get("w", 0)) - int(b.get("w", 0))) > 0 or abs(int(a.get("h", 0)) - int(b.get("h", 0))) > 0:
                        ln_notes.append(
                            f"L{li}:idx({a.get('idx')} vs {b.get('idx')}) w({a.get('w')} vs {b.get('w')}) h({a.get('h')} vs {b.get('h')})"
                        )
                        if len(ln_notes) >= 4:
                            break
                if "scrollableH" in r and "scrollableH" in m and int(r["scrollableH"]) != int(m["scrollableH"]):
                    ln_notes.append(f"scrollH=({r['scrollableH']} vs {m['scrollableH']})")
                if "glyphRuns" in r and "glyphRuns" in m and r["glyphRuns"] != m["glyphRuns"]:
                    ln_notes.append(f"runs=({len(r['glyphRuns'])} vs {len(m['glyphRuns'])})")
                if ln_notes:
                    line_layout_diffs.append((eid, "; ".join(ln_notes), (rt or mt)[:40]))

    rect_diffs.sort(key=lambda t: -t[0])
    return {
        "matched": len(pairs),
        "pairs": pairs,
        "missing": missing,
        "extra": extra,
        "parent_diffs": parent_diffs,
        "rect_diffs": rect_diffs,
        "rect_1px_diffs": rect_1px_diffs,
        "state_diffs": state_diffs,
        "image_diffs": image_diffs,
        "mask_diffs": mask_diffs,
        "zlevel_diffs": zlevel_diffs,
        "region_style_diffs": region_style_diffs,
        "text_diffs": text_diffs,
        "whitespace_diffs": whitespace_diffs,
        "style_diffs": style_diffs,
        "margin_diffs": margin_diffs,
        "line_layout_diffs": line_layout_diffs,
    }


def is_viewport_3d_element(el):
    eid = norm_hex(el.get("id"))
    if eid in VIEWPORT_3D_IDS:
        return True
    try:
        if int(el.get("type", 0)) in VIEWPORT_3D_TYPES:
            return True
    except Exception:
        pass
    return False


def detect_shift(r_arr, m_arr, x0, y0, x1, y1, max_shift=6):
    """
    Search small integer (dx, dy) translations of Mag relative to Retail on region [y0:y1, x0:x1].
    Positive dx means Mag content is drawn to the RIGHT of Retail (shifting Mag left by dx aligns them).
    Returns (best_dx, best_dy, base_mae, best_mae).
    """
    H, W, _ = r_arr.shape
    r_crop = r_arr[y0:y1, x0:x1]
    m_crop = m_arr[y0:y1, x0:x1]
    if r_crop.size == 0:
        return 0, 0, 0.0, 0.0

    base_mae = float(np.mean(np.abs(r_crop - m_crop)))
    if base_mae < 1.0:
        return 0, 0, base_mae, base_mae

    best_dx = 0
    best_dy = 0
    best_mae = base_mae

    rh = y1 - y0
    rw = x1 - x0
    ms = min(max_shift, max(1, min(rw, rh) // 3))
    # Subsample large crops by 2x for fast search; shift vector is still exact within +-1px then refined below
    stride = 2 if (rw * rh > 16000) else 1

    for dy in range(-ms, ms + 1, stride):
        my0 = y0 + dy
        my1 = y1 + dy
        ry0_o = max(0, -my0)
        ry1_o = rh - max(0, my1 - H)
        if ry1_o - ry0_o < max(4, rh // 2):
            continue
        for dx in range(-ms, ms + 1, stride):
            if dx == 0 and dy == 0:
                continue
            mx0 = x0 + dx
            mx1 = x1 + dx
            rx0_o = max(0, -mx0)
            rx1_o = rw - max(0, mx1 - W)
            if rx1_o - rx0_o < max(4, rw // 2):
                continue

            r_sub = r_arr[y0 + ry0_o:y0 + ry1_o:stride, x0 + rx0_o:x0 + rx1_o:stride]
            m_sub = m_arr[my0 + ry0_o:my0 + ry1_o:stride, mx0 + rx0_o:mx0 + rx1_o:stride]
            mae = float(np.mean(np.abs(r_sub - m_sub)))
            if mae < best_mae:
                best_mae = mae
                best_dx = dx
                best_dy = dy

    return best_dx, best_dy, base_mae, best_mae


def classify_element_pixel_diff(el, r_crop, m_crop, diff_max, dx, dy, base_mae, best_mae):
    if (dx != 0 or dy != 0) and best_mae <= base_mae * 0.60 and (base_mae - best_mae) >= 1.8:
        return f"SHIFTED({dx:+d},{dy:+d})"

    has_text = bool(normalize_text(el.get("text")))
    h, w = diff_max.shape
    changed = diff_max > 12
    total_changed = int(np.count_nonzero(changed))
    if has_text and total_changed > 0:
        # Check if differing pixels cluster strongly at the bottom or right edge (cropping / wrap overflow)
        edge_band = np.zeros_like(changed)
        bh = min(6, max(2, h // 5))
        bw = min(6, max(2, w // 8))
        edge_band[max(0, h - bh):, :] = True
        edge_band[:, max(0, w - bw):] = True
        edge_frac = np.count_nonzero(changed & edge_band) / float(total_changed)
        if edge_frac >= 0.65:
            return "TEXT_EDGE_CROP_OR_WRAP"
        return "FONT_OUTLINE_OR_COLOR"

    # Check if uniform color/tint shift explains error
    if total_changed > 0:
        signed = (m_crop - r_crop)[changed]
        mean_abs = np.mean(np.abs(signed))
        centered = np.mean(np.abs(signed - np.mean(signed, axis=0)))
        if mean_abs > 4.0 and centered < mean_abs * 0.45:
            return "COLOR_OR_ALPHA_TINT"
    return "GRAPHIC_OR_BORDER"


def analyze_element_pixels(r_arr, m_arr, retail_ui, ui_diff, include_3d=False):
    """
    Crop every matched visible drawing/leaf element from both screenshots and compute
    per-element MAE, changed-pixel count, % changed, and automatic (dx, dy) shift diagnosis.
    """
    H, W, _ = r_arr.shape
    r_els = visible_elements(retail_ui)

    # Identify parent IDs that have visible children in retail
    r_parent_ids = set()
    vp_rects = []
    for el in r_els:
        r_parent_ids.add(norm_hex(el.get("parentId")))
        if not include_3d and is_viewport_3d_element(el):
            rx = max(0, int(el.get("x", 0)))
            ry = max(0, int(el.get("y", 0)))
            rx1 = min(W, rx + int(el.get("w", 0)))
            ry1 = min(H, ry + int(el.get("h", 0)))
            if rx1 > rx and ry1 > ry:
                vp_rects.append((rx, ry, rx1, ry1))

    def overlaps_vp(x0, y0, x1, y1):
        for vx0, vy0, vx1, vy1 in vp_rects:
            if x0 < vx1 and x1 > vx0 and y0 < vy1 and y1 > vy0:
                return True
        return False

    results = []
    for eid, r, m, _ in ui_diff["pairs"]:
        if not include_3d and is_viewport_3d_element(r):
            continue
        x0 = max(0, int(r.get("x", 0)))
        y0 = max(0, int(r.get("y", 0)))
        rw = int(r.get("w", 0))
        rh = int(r.get("h", 0))
        x1 = min(W, x0 + rw)
        y1 = min(H, y0 + rh)
        cw = x1 - x0
        ch = y1 - y0
        if cw < 3 or ch < 3:
            continue
        area = cw * ch
        # Skip huge full-screen background containers so leaf/panel diffs aren't duplicated across the whole screen
        if area > int(W * H * 0.45):
            continue

        has_text = bool(normalize_text(r.get("text")) or normalize_text(m.get("text")))
        has_img = norm_hex(r.get("imageDid")) != "00000000" or norm_hex(m.get("imageDid")) != "00000000"
        is_leaf = eid not in r_parent_ids
        is_list = int(r.get("type", 0)) in (5, 7, 12, 0x10000031)
        if not (has_text or has_img or is_leaf or is_list):
            continue
        if not include_3d and overlaps_vp(x0, y0, x1, y1):
            # Only skip if it's purely behind/around the 3D viewport container
            if not has_text and area > 20000:
                continue

        r_crop = r_arr[y0:y1, x0:x1]
        m_crop = m_arr[y0:y1, x0:x1]
        abs_diff = np.abs(r_crop - m_crop)
        diff_max = np.max(abs_diff, axis=2)
        mae = float(np.mean(abs_diff))
        max_ae = int(np.max(diff_max))
        changed_px = int(np.count_nonzero(diff_max > 12))
        pct_changed = changed_px * 100.0 / float(area)

        if changed_px < 8 or (mae < 1.2 and pct_changed < 1.5):
            continue

        dx, dy, base_mae, best_mae = detect_shift(r_arr, m_arr, x0, y0, x1, y1, max_shift=6)
        kind = classify_element_pixel_diff(r, r_crop, m_crop, diff_max, dx, dy, base_mae, best_mae)
        results.append({
            "id": eid,
            "rect": (x0, y0, cw, ch),
            "mae": mae,
            "maxAe": max_ae,
            "changedPx": changed_px,
            "pctChanged": pct_changed,
            "shift": (dx, dy),
            "shiftedMae": best_mae,
            "kind": kind,
            "text": normalize_text(r.get("text"))[:48],
            "imageDid": norm_hex(r.get("imageDid")),
            "type": int(r.get("type", 0)),
        })

    # Rank worst / most visually significant offenders first
    results.sort(key=lambda d: -(d["mae"] * min(d["pctChanged"], 50.0) + d["changedPx"] * 0.02))
    return results


def build_ui_mask(H, W, retail_ui, mag_ui, include_3d=False):
    """
    Build a boolean mask of pixels eligible for UI hotspot detection.
    - For pre-game screens (800x600 / non-InWorld), everything except explicit 3D viewports is included.
    - For InWorld screens (unless --include-3d), only pixels covered by visible non-fullscreen HUD elements are included
      so moving 3D world scenery does not drown out UI hotspots.
    """
    in_world = str(retail_ui.get("phase", "")) == "InWorld" or str(mag_ui.get("phase", "")) == "InWorld"

    if include_3d or not in_world:
        mask = np.ones((H, W), dtype=bool)
    else:
        mask = np.zeros((H, W), dtype=bool)
        for ui in (retail_ui, mag_ui):
            for el in visible_elements(ui):
                if is_viewport_3d_element(el):
                    continue
                # Skip 5px outer resize frame of the full-screen 3D viewport (0x1000049A) so HUD panels stay isolated.
                if norm_hex(el.get("parentId")) == "1000049A":
                    continue
                x0 = max(0, int(el.get("x", 0)))
                y0 = max(0, int(el.get("y", 0)))
                x1 = min(W, x0 + int(el.get("w", 0)))
                y1 = min(H, y0 + int(el.get("h", 0)))
                if x1 <= x0 or y1 <= y0:
                    continue
                # Ignore full-screen root wrappers in InWorld
                if (x1 - x0) >= W - 4 and (y1 - y0) >= H - 4:
                    continue
                mask[y0:y1, x0:x1] = True

    if not include_3d:
        for ui in (retail_ui, mag_ui):
            for el in visible_elements(ui):
                if is_viewport_3d_element(el):
                    x0 = max(0, int(el.get("x", 0)))
                    y0 = max(0, int(el.get("y", 0)))
                    x1 = min(W, x0 + int(el.get("w", 0)))
                    y1 = min(H, y0 + int(el.get("h", 0)))
                    if x1 > x0 and y1 > y0:
                        mask[y0:y1, x0:x1] = False

    return mask


def dilate_mask(mask, radius=4):
    """Fast separable box dilation in pure numpy (no scipy dependency)."""
    h, w = mask.shape
    out = mask.copy()
    for _ in range(radius):
        tmp = out.copy()
        tmp[1:, :] |= out[:-1, :]
        tmp[:-1, :] |= out[1:, :]
        out = tmp
        tmp = out.copy()
        tmp[:, 1:] |= out[:, :-1]
        tmp[:, :-1] |= out[:, 1:]
        out = tmp
    return out


def find_covering_element(els, x0, y0, x1, y1):
    cx = (x0 + x1) // 2
    cy = (y0 + y1) // 2
    best = None
    best_area = 10**12
    for el in els:
        ex0 = int(el.get("x", 0))
        ey0 = int(el.get("y", 0))
        ew = int(el.get("w", 0))
        eh = int(el.get("h", 0))
        if ew <= 0 or eh <= 0:
            continue
        if ex0 <= cx < ex0 + ew and ey0 <= cy < ey0 + eh:
            area = ew * eh
            if area < best_area:
                best_area = area
                best = el
    return best


def find_diff_hotspots(r_arr, m_arr, retail_ui, mag_ui, threshold=12, include_3d=False, max_hotspots=40):
    """
    Find connected-component bounding boxes of pixels differing by > threshold/255
    (masked to UI regions), map each cluster to its covering retail & Mag elements,
    and run shift detection on each cluster.
    """
    H, W, _ = r_arr.shape
    ui_mask = build_ui_mask(H, W, retail_ui, mag_ui, include_3d=include_3d)
    abs_diff = np.abs(r_arr - m_arr)
    diff_max = np.max(abs_diff, axis=2)
    raw_changed = (diff_max > threshold) & ui_mask
    if not np.any(raw_changed):
        return []

    # Dilate slightly to merge individual letters of a differing word/line into one hotspot
    # Downsample 2x for very fast connected-component BFS on large (2560x1080) frames
    scale = 2 if (W * H > 700000) else 1
    if scale == 2:
        hs = H // 2
        ws = W // 2
        small = raw_changed[:hs * 2, :ws * 2].reshape(hs, 2, ws, 2).any(axis=(1, 3))
        dil = dilate_mask(small, radius=3)
    else:
        dil = dilate_mask(raw_changed, radius=4)

    dh, dw = dil.shape
    visited = np.zeros((dh, dw), dtype=bool)
    ys, xs = np.nonzero(dil)

    r_els = visible_elements(retail_ui)
    m_els = visible_elements(mag_ui)
    hotspots = []

    for sy, sx in zip(ys.tolist(), xs.tolist()):
        if visited[sy, sx]:
            continue
        q = deque([(sy, sx)])
        visited[sy, sx] = True
        min_y = max_y = sy
        min_x = max_x = sx
        while q:
            cy, cx = q.popleft()
            if cy < min_y:
                min_y = cy
            if cy > max_y:
                max_y = cy
            if cx < min_x:
                min_x = cx
            if cx > max_x:
                max_x = cx
            for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                if 0 <= ny < dh and 0 <= nx < dw and dil[ny, nx] and not visited[ny, nx]:
                    visited[ny, nx] = True
                    q.append((ny, nx))

        # Map back to full-res coordinates and tighten to actual raw_changed pixels inside bbox
        fx0 = max(0, min_x * scale)
        fy0 = max(0, min_y * scale)
        fx1 = min(W, (max_x + 1) * scale)
        fy1 = min(H, (max_y + 1) * scale)
        sub_raw = raw_changed[fy0:fy1, fx0:fx1]
        ry_idx, rx_idx = np.nonzero(sub_raw)
        raw_px = int(ry_idx.size)
        if raw_px < 8:
            continue

        tx0 = fx0 + int(rx_idx.min())
        tx1 = fx0 + int(rx_idx.max()) + 1
        ty0 = fy0 + int(ry_idx.min())
        ty1 = fy0 + int(ry_idx.max()) + 1

        # Pad by 2px for shift context & contact sheet visibility
        px0 = max(0, tx0 - 2)
        py0 = max(0, ty0 - 2)
        px1 = min(W, tx1 + 2)
        py1 = min(H, ty1 + 2)

        sub_abs = abs_diff[py0:py1, px0:px1]
        mae = float(np.mean(sub_abs))
        max_ae = int(np.max(diff_max[py0:py1, px0:px1]))
        dx, dy, base_mae, best_mae = detect_shift(r_arr, m_arr, px0, py0, px1, py1, max_shift=6)

        r_el = find_covering_element(r_els, tx0, ty0, tx1, ty1)
        m_el = find_covering_element(m_els, tx0, ty0, tx1, ty1)
        ref_el = r_el or m_el or {}
        kind = classify_element_pixel_diff(ref_el, r_arr[py0:py1, px0:px1], m_arr[py0:py1, px0:px1], diff_max[py0:py1, px0:px1], dx, dy, base_mae, best_mae)

        hotspots.append({
            "rect": (tx0, ty0, tx1 - tx0, ty1 - ty0),
            "paddedRect": (px0, py0, px1 - px0, py1 - py0),
            "changedPx": raw_px,
            "mae": mae,
            "maxAe": max_ae,
            "shift": (dx, dy),
            "shiftedMae": best_mae,
            "kind": kind,
            "retailId": norm_hex(r_el.get("id")) if r_el else "00000000",
            "magId": norm_hex(m_el.get("id")) if m_el else "00000000",
            "text": normalize_text((r_el or m_el or {}).get("text"))[:48],
        })

    hotspots.sort(key=lambda h: -(h["changedPx"] * max(h["mae"], 1.0)))
    return hotspots[:max_hotspots]


def render_hotspot_sheet(r_img, m_img, hotspots, out_png, max_rows=20):
    """
    Save an annotated zoomed contact sheet: for each hotspot, show
    [Retail | Mag | 6x Amplified Diff | Red/Cyan Alignment Overlay] at 2x-4x zoom.
    """
    if not hotspots:
        return

    rows = hotspots[:max_rows]
    r_np = np.asarray(r_img, dtype=np.int16)
    m_np = np.asarray(m_img, dtype=np.int16)
    H, W, _ = r_np.shape

    panels = []
    max_row_w = 640
    header_h = 18
    gap = 6

    for idx, h in enumerate(rows, 1):
        x, y, w, hh = h["paddedRect"]
        # Give slightly wider context around tiny regions
        cx0 = max(0, x - 4)
        cy0 = max(0, y - 4)
        cx1 = min(W, x + w + 4)
        cy1 = min(H, y + hh + 4)
        cw = cx1 - cx0
        ch = cy1 - cy0
        if cw <= 0 or ch <= 0:
            continue

        # Adaptive zoom: 4x for small glyphs/borders, 2x for medium panels, 1x for very wide strips
        zoom = 4 if (cw <= 110 and ch <= 48) else (2 if (cw <= 260 and ch <= 120) else 1)
        sw = cw * zoom
        sh = ch * zoom

        rc = r_img.crop((cx0, cy0, cx1, cy1)).resize((sw, sh), Image.Resampling.NEAREST)
        mc = m_img.crop((cx0, cy0, cx1, cy1)).resize((sw, sh), Image.Resampling.NEAREST)

        diff_arr = np.clip(np.abs(r_np[cy0:cy1, cx0:cx1] - m_np[cy0:cy1, cx0:cx1]) * 6, 0, 255).astype(np.uint8)
        dc = Image.fromarray(diff_arr, "RGB").resize((sw, sh), Image.Resampling.NEAREST)

        # Red = Retail luminance, Cyan (G+B) = Mag luminance -> exact overlaps look white/gray, shifts show red/cyan fringes!
        r_lum = np.mean(r_np[cy0:cy1, cx0:cx1], axis=2)
        m_lum = np.mean(m_np[cy0:cy1, cx0:cx1], axis=2)
        ov_arr = np.stack([r_lum, m_lum, m_lum], axis=2).clip(0, 255).astype(np.uint8)
        oc = Image.fromarray(ov_arr, "RGB").resize((sw, sh), Image.Resampling.NEAREST)

        row_w = sw * 4 + gap * 5
        max_row_w = max(max_row_w, row_w)
        dx, dy = h["shift"]
        label = (
            f"#{idx} ({h['rect'][0]},{h['rect'][1]},{h['rect'][2]}x{h['rect'][3]}) {zoom}x "
            f"r=0x{h['retailId']} m=0x{h['magId']} px={h['changedPx']} MAE={h['mae']:.1f}->{h['shiftedMae']:.1f} "
            f"shift=({dx:+d},{dy:+d}) [{h['kind']}] {repr(h['text'][:28]) if h['text'] else ''}"
        )
        panels.append((label, rc, mc, dc, oc, sh))

    if not panels:
        return

    total_h = sum(header_h + p[5] + gap for p in panels) + gap
    canvas = Image.new("RGB", (max_row_w, total_h), (24, 24, 28))
    draw = ImageDraw.Draw(canvas)

    cur_y = gap
    for label, rc, mc, dc, oc, sh in panels:
        draw.text((gap, cur_y + 2), label, fill=(235, 235, 220))
        py = cur_y + header_h
        x = gap
        for tile in (rc, mc, dc, oc):
            canvas.paste(tile, (x, py))
            draw.rectangle([x - 1, py - 1, x + tile.width, py + tile.height], outline=(70, 70, 80))
            x += tile.width + gap
        cur_y = py + sh + gap

    canvas.save(out_png)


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

    r_arr = np.asarray(r_crop, dtype=np.int16)
    m_arr = np.asarray(m_crop, dtype=np.int16)
    abs_diff = np.abs(r_arr - m_arr)
    mae = float(np.mean(abs_diff))
    med = int(np.median(abs_diff))
    within16 = float(np.mean(abs_diff <= 16) * 100.0)
    return {
        "retailSize": (r_img.width, r_img.height),
        "magSize": (m_img.width, m_img.height),
        "mae": mae,
        "medae": med,
        "within16Pct": within16,
    }, r_crop, m_crop, r_arr, m_arr


def write_diff_report(name, img_stats, ui_diff, elem_pixels, hotspots, retail_ui, mag_ui, out_txt):
    lines = []
    lines.append(f"=== LIVE PARITY DIFF: {name} ===")
    lines.append(
        f"Retail: {img_stats['retailSize'][0]}x{img_stats['retailSize'][1]} phase={retail_ui.get('phase')} "
        f"| Mag: {img_stats['magSize'][0]}x{img_stats['magSize'][1]} phase={mag_ui.get('phase')}"
    )
    lines.append(
        f"Pixels: MAE={img_stats['mae']:.2f}/255  MedAE={img_stats['medae']}/255  Within16={img_stats['within16Pct']:.1f}%"
    )
    shifted_count = sum(1 for e in elem_pixels if e["kind"].startswith("SHIFTED"))
    lines.append(
        f"UI Elements: matched={ui_diff['matched']}  miss={len(ui_diff['missing'])}  extra={len(ui_diff['extra'])}  "
        f"reparent={len(ui_diff['parent_diffs'])}  rect>1px={len(ui_diff['rect_diffs'])}  rect1px={len(ui_diff['rect_1px_diffs'])}  "
        f"state={len(ui_diff['state_diffs'])}  img={len(ui_diff['image_diffs'])}  mask={len(ui_diff['mask_diffs'])}  "
        f"z={len(ui_diff['zlevel_diffs'])}  regStyle={len(ui_diff['region_style_diffs'])}  "
        f"text={len(ui_diff['text_diffs'])}  ws={len(ui_diff['whitespace_diffs'])}  style={len(ui_diff['style_diffs'])}  "
        f"margin={len(ui_diff['margin_diffs'])}  lines={len(ui_diff['line_layout_diffs'])}"
    )
    lines.append(
        f"Per-Element Pixels: flagged={len(elem_pixels)}  shifted={shifted_count}  hotspots={len(hotspots)}"
    )

    if ui_diff["missing"]:
        lines.append("\n-- MISSING IN MAG (visible in retail) --")
        for eid, r in ui_diff["missing"]:
            lines.append(
                f"  0x{eid} parent=0x{norm_hex(r.get('parentId'))} type={r.get('type')} rect=({r.get('x')},{r.get('y')},{r.get('w')}x{r.get('h')}) "
                f"img=0x{norm_hex(r.get('imageDid'))} text={repr(normalize_text(r.get('text'))[:60])}"
            )

    if ui_diff["extra"]:
        lines.append("\n-- EXTRA IN MAG (hidden/absent in retail) --")
        for eid, m in ui_diff["extra"]:
            lines.append(
                f"  0x{eid} parent=0x{norm_hex(m.get('parentId'))} type={m.get('type')} rect=({m.get('x')},{m.get('y')},{m.get('w')}x{m.get('h')}) "
                f"img=0x{norm_hex(m.get('imageDid'))} text={repr(normalize_text(m.get('text'))[:60])}"
            )

    if ui_diff["parent_diffs"]:
        lines.append("\n-- REPARENTED ELEMENTS --")
        for eid, rp, mp in ui_diff["parent_diffs"]:
            lines.append(f"  0x{eid} parent retail=0x{rp} mag=0x{mp}")

    if ui_diff["rect_diffs"]:
        lines.append("\n-- RECT DIFFS (>1px) --")
        for _, eid, r, m, (dx, dy, dw, dh) in ui_diff["rect_diffs"]:
            lines.append(
                f"  0x{eid} retail=({r.get('x')},{r.get('y')},{r.get('w')}x{r.get('h')}) "
                f"mag=({m.get('x')},{m.get('y')},{m.get('w')}x{m.get('h')}) delta=(dx={dx:+d},dy={dy:+d},dw={dw:+d},dh={dh:+d})"
            )

    if ui_diff["rect_1px_diffs"]:
        lines.append("\n-- RECT DIFFS (exact 1px) --")
        for _, eid, r, m, (dx, dy, dw, dh) in ui_diff["rect_1px_diffs"]:
            lines.append(
                f"  0x{eid} retail=({r.get('x')},{r.get('y')},{r.get('w')}x{r.get('h')}) "
                f"mag=({m.get('x')},{m.get('y')},{m.get('w')}x{m.get('h')}) delta=(dx={dx:+d},dy={dy:+d},dw={dw:+d},dh={dh:+d})"
            )

    if ui_diff["image_diffs"]:
        lines.append("\n-- IMAGE DID DIFFS --")
        for eid, ri, mi in ui_diff["image_diffs"]:
            lines.append(f"  0x{eid} retail=0x{ri} mag=0x{mi}")

    if ui_diff["mask_diffs"]:
        lines.append("\n-- ALPHA MASK DID DIFFS --")
        for eid, rm, mm in ui_diff["mask_diffs"]:
            lines.append(f"  0x{eid} retail=0x{rm} mag=0x{mm}")

    if ui_diff["state_diffs"]:
        lines.append("\n-- STATE DIFFS --")
        for eid, rs, ms in ui_diff["state_diffs"]:
            lines.append(f"  0x{eid} retail=0x{rs} mag=0x{ms}")

    if ui_diff["zlevel_diffs"]:
        lines.append("\n-- Z-LEVEL DIFFS --")
        for eid, rz, mz in ui_diff["zlevel_diffs"]:
            lines.append(f"  0x{eid} retail={rz} mag={mz}")

    if ui_diff["region_style_diffs"]:
        lines.append("\n-- REGION STYLE DIFFS (blitMode/alpha/drawAfter/tileOff) --")
        for eid, note in ui_diff["region_style_diffs"]:
            lines.append(f"  0x{eid} {note}")

    if ui_diff["text_diffs"]:
        lines.append("\n-- TEXT DIFFS --")
        for eid, rt, mt in ui_diff["text_diffs"]:
            lines.append(f"  0x{eid}\n    retail: {repr(rt)}\n    mag   : {repr(mt)}")

    if ui_diff["whitespace_diffs"]:
        lines.append("\n-- TEXT WHITESPACE / INDENT DIFFS --")
        for eid, rt, mt in ui_diff["whitespace_diffs"]:
            lines.append(f"  0x{eid}\n    retail: {repr(rt)}\n    mag   : {repr(mt)}")

    if ui_diff["style_diffs"]:
        lines.append("\n-- FONT / COLOR / ALIGN / OUTLINE / SCROLL DIFFS --")
        for eid, note, sample in ui_diff["style_diffs"]:
            lines.append(f"  0x{eid} {note} text={repr(sample)}")

    if ui_diff["margin_diffs"]:
        lines.append("\n-- TEXT MARGIN DIFFS [L,R,T,B] --")
        for eid, rm, mm, sample in ui_diff["margin_diffs"]:
            lines.append(f"  0x{eid} retail={rm} mag={mm} text={repr(sample)}")

    if ui_diff["line_layout_diffs"]:
        lines.append("\n-- LINE / GLYPH LAYOUT DIFFS --")
        for eid, note, sample in ui_diff["line_layout_diffs"]:
            lines.append(f"  0x{eid} {note} text={repr(sample)}")

    if elem_pixels:
        lines.append("\n-- PER-ELEMENT PIXEL DIFFS (ranked) --")
        for e in elem_pixels[:60]:
            dx, dy = e["shift"]
            rx, ry, rw, rh = e["rect"]
            lines.append(
                f"  0x{e['id']} ({rx},{ry},{rw}x{rh}) MAE={e['mae']:.1f}->{e['shiftedMae']:.1f} "
                f"px={e['changedPx']} ({e['pctChanged']:.1f}%) max={e['maxAe']} "
                f"shift=({dx:+d},{dy:+d}) [{e['kind']}] img=0x{e['imageDid']} text={repr(e['text'])}"
            )

    if hotspots:
        lines.append("\n-- PIXEL-DIFF HOTSPOTS (UI-masked connected clusters) --")
        for idx, h in enumerate(hotspots, 1):
            dx, dy = h["shift"]
            rx, ry, rw, rh = h["rect"]
            lines.append(
                f"  #{idx:02d} ({rx},{ry},{rw}x{rh}) px={h['changedPx']} MAE={h['mae']:.1f}->{h['shiftedMae']:.1f} "
                f"max={h['maxAe']} shift=({dx:+d},{dy:+d}) [{h['kind']}] "
                f"retail=0x{h['retailId']} mag=0x{h['magId']} text={repr(h['text'])}"
            )

    with open(out_txt, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")


def analyze_pair(name, r_png, m_png, r_ui_path, m_ui_path, out_dir, include_3d=False):
    with open(r_ui_path, "r", encoding="utf-8") as f:
        retail_ui = json.load(f)
    with open(m_ui_path, "r", encoding="utf-8") as f:
        mag_ui = json.load(f)

    side_png = os.path.join(out_dir, f"{name}_sidebyside.png")
    diff_png = os.path.join(out_dir, f"{name}_diff.png")
    hot_png = os.path.join(out_dir, f"{name}_hotspots.png")
    diff_txt = os.path.join(out_dir, f"{name}_diff.txt")

    img_stats, r_crop, m_crop, r_arr, m_arr = compare_images(r_png, m_png, side_png, diff_png)
    ui_diff = diff_ui_trees(retail_ui, mag_ui)
    elem_pixels = analyze_element_pixels(r_arr, m_arr, retail_ui, ui_diff, include_3d=include_3d)
    hotspots = find_diff_hotspots(r_arr, m_arr, retail_ui, mag_ui, include_3d=include_3d)
    if hotspots:
        render_hotspot_sheet(r_crop, m_crop, hotspots, hot_png)
    elif os.path.exists(hot_png):
        os.remove(hot_png)

    write_diff_report(name, img_stats, ui_diff, elem_pixels, hotspots, retail_ui, mag_ui, diff_txt)

    shifted = sum(1 for e in elem_pixels if e["kind"].startswith("SHIFTED"))
    summary = {
        "name": name,
        "retailSize": list(img_stats["retailSize"]),
        "magSize": list(img_stats["magSize"]),
        "mae": round(img_stats["mae"], 3),
        "medae": img_stats["medae"],
        "within16Pct": round(img_stats["within16Pct"], 2),
        "matched": ui_diff["matched"],
        "missing": len(ui_diff["missing"]),
        "extra": len(ui_diff["extra"]),
        "reparented": len(ui_diff["parent_diffs"]),
        "rectGt1": len(ui_diff["rect_diffs"]),
        "rect1px": len(ui_diff["rect_1px_diffs"]),
        "state": len(ui_diff["state_diffs"]),
        "image": len(ui_diff["image_diffs"]),
        "mask": len(ui_diff["mask_diffs"]),
        "zLevel": len(ui_diff["zlevel_diffs"]),
        "regionStyle": len(ui_diff["region_style_diffs"]),
        "text": len(ui_diff["text_diffs"]),
        "whitespace": len(ui_diff["whitespace_diffs"]),
        "style": len(ui_diff["style_diffs"]),
        "margins": len(ui_diff["margin_diffs"]),
        "lines": len(ui_diff["line_layout_diffs"]),
        "pixelElements": len(elem_pixels),
        "shiftedElements": shifted,
        "hotspots": len(hotspots),
        "topHotspots": [
            {
                "rect": list(h["rect"]),
                "px": h["changedPx"],
                "mae": round(h["mae"], 2),
                "shift": list(h["shift"]),
                "kind": h["kind"],
                "retailId": h["retailId"],
                "magId": h["magId"],
                "text": h["text"],
            }
            for h in hotspots[:5]
        ],
    }

    print(
        f"[CAPTURE {name}] {img_stats['retailSize'][0]}x{img_stats['retailSize'][1]} "
        f"MAE={img_stats['mae']:.2f} Med={img_stats['medae']} W16={img_stats['within16Pct']:.1f}% | "
        f"match={summary['matched']} miss={summary['missing']} extra={summary['extra']} "
        f"rect={summary['rectGt1']}(+1px:{summary['rect1px']}) img={summary['image']} "
        f"text={summary['text']}(ws:{summary['whitespace']}) style={summary['style']} "
        f"marg={summary['margins']} lines={summary['lines']} | "
        f"pxEl={summary['pixelElements']}(shift:{shifted}) hot={summary['hotspots']}"
    )
    return summary


def capture_pair(retail, mag, name, out_dir, include_3d=False):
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

    return analyze_pair(name, r_png, m_png, r_ui_path, m_ui_path, out_dir, include_3d=include_3d)


def write_run_summary(summaries, out_dir):
    if not summaries:
        return
    os.makedirs(out_dir, exist_ok=True)
    sum_json = os.path.join(out_dir, "summary.json")
    with open(sum_json, "w", encoding="utf-8") as f:
        json.dump(summaries, f, indent=2)

    lines = [
        "=== LIVE PARITY RUN SUMMARY ===",
        f"{'Capture':<28} {'MAE':>5} {'Miss':>4} {'Extr':>4} {'R>1':>4} {'R=1':>4} {'Img':>4} {'Txt':>4} {'Sty':>4} {'Mrg':>4} {'Lin':>4} {'PxEl':>4} {'Shft':>4} {'Hot':>4}",
        "-" * 96,
    ]
    for s in summaries:
        lines.append(
            f"{s['name']:<28} {s['mae']:5.2f} {s['missing']:4d} {s['extra']:4d} "
            f"{s['rectGt1']:4d} {s['rect1px']:4d} {s['image']:4d} {s['text']:4d} "
            f"{s['style']:4d} {s['margins']:4d} {s['lines']:4d} {s['pixelElements']:4d} "
            f"{s['shiftedElements']:4d} {s['hotspots']:4d}"
        )
    sum_txt = os.path.join(out_dir, "summary.txt")
    with open(sum_txt, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print("\n" + "\n".join(lines))


def run_hittest_grid(retail, mag, name, out_dir, step_px=16):
    """Query both clients on a grid of (x, y) points for topmost hit-tested ElementId."""
    r_info = retail.call({"cmd": "ping"})
    w = int(r_info.get("width", 800))
    h = int(r_info.get("height", 600))
    mismatches = []
    total = 0
    for y in range(step_px // 2, h, step_px):
        for x in range(step_px // 2, w, step_px):
            total += 1
            rr = retail.call({"cmd": "hittest", "x": x, "y": y})
            mr = mag.call({"cmd": "hittest", "x": x, "y": y})
            rid = norm_hex(rr.get("id")) if rr.get("ok") else "ERR"
            mid = norm_hex(mr.get("id")) if mr.get("ok") else "ERR"
            if rid != mid:
                mismatches.append({"x": x, "y": y, "retailId": rid, "magId": mid})
    out_path = os.path.join(out_dir, f"{name}_hittest.json")
    os.makedirs(out_dir, exist_ok=True)
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump({"total": total, "mismatches": len(mismatches), "points": mismatches}, f, indent=2)
    print(f"[HITTEST {name}] {total - len(mismatches)}/{total} matched ({len(mismatches)} diffs) -> {out_path}")
    return mismatches


def run_steps(retail, mag, steps, out_dir, include_3d=False):
    summaries = []
    for step in steps:
        action = step["action"]
        target = step.get("target", "both")
        clients = []
        if target in ("both", "retail") and retail is not None:
            clients.append(retail)
        if target in ("both", "mag") and mag is not None:
            clients.append(mag)

        if action == "capture":
            summaries.append(capture_pair(retail, mag, step["name"], out_dir, include_3d=include_3d))
        elif action == "hittest_grid":
            run_hittest_grid(retail, mag, step["name"], out_dir, step_px=int(step.get("step", 24)))
        elif action == "sleep":
            time.sleep(float(step.get("seconds", 0.5)))
        elif action == "dump_state":
            os.makedirs(out_dir, exist_ok=True)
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
    write_run_summary(summaries, out_dir)
    return summaries


def reanalyze_dir(out_dir, include_3d=False):
    r_pngs = sorted(glob.glob(os.path.join(out_dir, "*_retail.png")))
    summaries = []
    for r_png in r_pngs:
        base = os.path.basename(r_png)
        name = base[:-len("_retail.png")]
        m_png = os.path.join(out_dir, f"{name}_mag.png")
        r_ui = os.path.join(out_dir, f"{name}_retail.ui.json")
        m_ui = os.path.join(out_dir, f"{name}_mag.ui.json")
        if all(os.path.exists(p) for p in (m_png, r_ui, m_ui)):
            summaries.append(analyze_pair(name, r_png, m_png, r_ui, m_ui, out_dir, include_3d=include_3d))
    write_run_summary(summaries, out_dir)
    return summaries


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
        {"action": "click_id", "id": "0x1000055A"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "06_panel_journal"},
        {"action": "click_id", "id": "0x1000019A"},
        {"action": "sleep", "seconds": 0.4},
        {"action": "capture", "name": "07_panel_map"},
        {"action": "click_id", "id": "0x1000019B"},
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
    parser.add_argument("--reanalyze", help="Re-run deep analysis on an existing capture directory without live bridges")
    parser.add_argument("--include-3d", action="store_true", help="Include 3D viewport pixels in hotspot detection")
    args = parser.parse_args()

    if args.reanalyze:
        reanalyze_dir(args.reanalyze, include_3d=args.include_3d)
        return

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
        s = capture_pair(retail, mag, args.capture, args.out, include_3d=args.include_3d)
        write_run_summary([s], args.out)
        return

    if args.steps:
        with open(args.steps, "r", encoding="utf-8") as f:
            steps = json.load(f)
        run_steps(retail, mag, steps, args.out, include_3d=args.include_3d)
        return

    if args.scenario:
        run_steps(retail, mag, SCENARIOS[args.scenario], args.out, include_3d=args.include_3d)
        return

    print("Nothing requested; specify --scenario, --steps, --capture, --reanalyze, or --cmd.")


if __name__ == "__main__":
    main()
