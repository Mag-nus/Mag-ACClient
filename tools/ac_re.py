"""
White-box audit helper for acclient-AI-RE (11.4186 PDB-named acclient-src + 11.6096 EoR delta).

Usage:
    py tools/ac_re.py find <pattern>
    py tools/ac_re.py inventory <module_or_glob...> [--all] [--ids]
    py tools/ac_re.py show <module> [func_pattern] [--include-plumbing] [--out FILE]
    py tools/ac_re.py eor <symbol_or_va>

Resolves acclient-AI-RE from --re-dir, $ACCLIENT_RE_DIR, or the sibling folder
"../Asheron's Call client Reverse-engineering Notes/acclient-AI-RE-main".
"""

import argparse
import os
import re
import sys
from pathlib import Path

HOOK_TOKENS = (
    "ListenToElementMessage",
    "ListenToGlobalMessage",
    "RecvNotice_",
    "OnAction",
    "OnKey",
    "OnMouse",
    "OnActivate",
    "OnDeactivate",
    "OnResize",
    "OnMove",
    "OnLostFocus",
    "OnGainFocus",
    "UseTime",
    "Draw",
    "Update",
    "SetAttributes",
    "PostInit",
    "InitializePage",
    "Initialize",
    "Init",
    "Start",
    "End",
    "Close",
    "Cleanup",
    "Reset",
    "HitTest",
)

PLUMBING_TOKENS = (
    "vector_deleting_destructor",
    "scalar_deleting_destructor",
    "DynamicCast",
    "GetUIElementType",
    "::Register(",
    "::Register()",
    "::Create(",
    "AutoGrowHashTable",
    "HashTable<",
    "IntrusiveHashTable",
    "SmartArray<",
    "LongHash<",
    "DArray<",
    "List<",
    "PackableList<",
    "PStringBase<",
    "TResult",
    "Interface::",
    "Turbine_RefCount",
    "ReferenceCountTemplate",
    "static_initializer",
    "dynamic_initializer",
    "atexit",
    "vftable",
    "_STL::",
    "DBObjGrabber<",
)

CRT_STUB_RE = re.compile(r"^(?:_E\d+_\d+|sub_[0-9A-Fa-f]+)$")
FUNC_HDR_RE = re.compile(
    r"^//-----\s*\(([0-9A-Fa-f]{8})\)\s*-+(?:\s*//\s*acclient\.c:(\d+))?"
)
SIG_NAME_RE = re.compile(r"([A-Za-z_~][A-Za-z0-9_~<>]*::[A-Za-z0-9_~]+|\b_E\d+_\d+|\bsub_[0-9A-Fa-f]+)\s*(?:@<[a-z0-9]+>)?\s*\(")
HEX_ID_RE = re.compile(r"\b0x((?:10|06|21|23|0E|0e|02|03|04|05|08|0A|0a|20|22|25|26|31|32|34|40)[0-9A-Fa-f]{6})\b")
DEC_UI_ID_RE = re.compile(r"\b(26843\d{4}|26844\d{4}|55364\d{4}|58720\d{4}|10066\d{4}|10067\d{4}|10068\d{4}|10069\d{4})\b")


def resolve_re_dir(explicit: str | None) -> Path:
    candidates = []
    if explicit:
        candidates.append(Path(explicit))
    env = os.environ.get("ACCLIENT_RE_DIR")
    if env:
        candidates.append(Path(env))
    repo_root = Path(__file__).resolve().parent.parent
    candidates.append(repo_root.parent / "Asheron's Call client Reverse-engineering Notes" / "acclient-AI-RE-main")
    for c in candidates:
        if (c / "2013-09 11.4186" / "acclient-src" / "src").is_dir():
            return c
    sys.exit("Could not locate acclient-AI-RE-main. Pass --re-dir or set ACCLIENT_RE_DIR.")


def load_eor_delta(re_dir: Path) -> set[str]:
    diff_doc = re_dir / "2015-10 11.6096" / "docs" / "13-client-differences-2013-vs-2015.md"
    changed: set[str] = {
        "CPhysicsObj::track_object_collision",
        "CPhysicsObj::report_collision_end",
    }
    if not diff_doc.is_file():
        return changed
    text = diff_doc.read_text(encoding="utf-8", errors="replace")
    sec5 = text.split("## 5. The 46 changed functions", 1)
    if len(sec5) < 2:
        return changed
    body = sec5[1].split("\n## 6.", 1)[0]
    for m in re.finditer(r"^\|\s*`([^`]+)`\s*\|", body, re.MULTILINE):
        name = m.group(1).strip()
        if "::" in name:
            changed.add(name)
    return changed


def find_module_files(re_dir: Path, queries: list[str]) -> list[Path]:
    src_root = re_dir / "2013-09 11.4186" / "acclient-src" / "src"
    all_files = sorted(src_root.rglob("*.c"))
    matched: list[Path] = []
    seen: set[Path] = set()
    for q in queries:
        q_norm = q.replace("\\", "/").lower()
        q_stem = q_norm[:-2] if q_norm.endswith(".c") else q_norm
        exact = [
            f for f in all_files
            if f.relative_to(src_root).as_posix().lower() == q_norm or f.stem.lower() == q_stem
        ]
        hits = exact if exact else [
            f for f in all_files
            if ("*" in q_norm and f.match(q)) or (q_norm in f.relative_to(src_root).as_posix().lower())
        ]
        for f in hits:
            if f not in seen:
                seen.add(f)
                matched.append(f)
    return matched


def parse_functions(path: Path) -> list[dict]:
    lines = path.read_text(encoding="latin-1").splitlines()
    starts: list[tuple[int, str, str]] = []
    for idx, line in enumerate(lines):
        m = FUNC_HDR_RE.match(line)
        if m:
            starts.append((idx, m.group(1).upper(), m.group(2) or ""))

    funcs: list[dict] = []
    for i, (start_idx, va, orig_line) in enumerate(starts):
        end_idx = starts[i + 1][0] if i + 1 < len(starts) else len(lines)
        while end_idx > start_idx + 1 and not lines[end_idx - 1].strip():
            end_idx -= 1
        sig_line = ""
        for j in range(start_idx + 1, min(start_idx + 6, end_idx)):
            s = lines[j].strip()
            if s and not s.startswith("//"):
                sig_line = s
                break
        name_m = SIG_NAME_RE.search(sig_line)
        name = name_m.group(1).strip() if name_m else sig_line[:80]
        body_lines = lines[start_idx:end_idx]
        body_text = "\n".join(body_lines)
        ids = set()
        for hm in HEX_ID_RE.finditer(body_text):
            ids.add("0x" + hm.group(1).upper())
        for dm in DEC_UI_ID_RE.finditer(body_text):
            val = int(dm.group(1))
            if 0x06000000 <= val <= 0x26FFFFFF:
                ids.add(f"0x{val:08X}")
        funcs.append({
            "va": va,
            "orig_line": orig_line,
            "start_line": start_idx + 1,
            "end_line": end_idx,
            "line_count": end_idx - start_idx,
            "name": name,
            "sig": sig_line,
            "body": body_text,
            "ids": sorted(ids),
        })
    return funcs


def classify_func(func: dict) -> str:
    name = func["name"]
    sig = func["sig"]
    va_int = int(func["va"], 16)
    if CRT_STUB_RE.match(name) and (va_int >= 0x006C0000 or func["line_count"] <= 14):
        return "PLUMBING"
    for tok in PLUMBING_TOKENS:
        if tok in name or tok in sig:
            return "PLUMBING"
    # Bare constructors/destructors with tiny bodies are still worth seeing if non-trivial,
    # so only mark trivial <= 15-line ctors/dtors as plumbing.
    if "::" in name:
        cls, meth = name.rsplit("::", 1)
        cls_short = cls.rsplit("::", 1)[-1].split("<")[0]
        if (meth == cls_short or meth == "~" + cls_short) and func["line_count"] <= 15:
            return "PLUMBING"
    for tok in HOOK_TOKENS:
        if tok in name:
            return "HOOK"
    return "METHOD"


def cmd_find(args, re_dir: Path) -> None:
    files = find_module_files(re_dir, [args.pattern])
    src_root = re_dir / "2013-09 11.4186" / "acclient-src" / "src"
    for f in files:
        funcs = parse_functions(f)
        rel = f.relative_to(src_root).as_posix()
        non_plumb = sum(1 for fn in funcs if classify_func(fn) != "PLUMBING")
        print(f"{rel}  ({len(funcs)} total, {non_plumb} non-plumbing)")
    if not files:
        print("No matching modules.")


def cmd_inventory(args, re_dir: Path) -> None:
    files = find_module_files(re_dir, args.modules)
    if not files:
        sys.exit(f"No modules matched: {args.modules}")
    src_root = re_dir / "2013-09 11.4186" / "acclient-src" / "src"
    eor_delta = load_eor_delta(re_dir)

    grand_total = 0
    grand_non_plumb = 0
    grand_delta = 0

    for f in files:
        rel = f.relative_to(src_root).as_posix()
        funcs = parse_functions(f)
        plumb = []
        shown = []
        all_ids = set()
        for fn in funcs:
            kind = classify_func(fn)
            is_delta = fn["name"] in eor_delta
            if is_delta:
                grand_delta += 1
            fn["kind"] = kind
            fn["delta"] = is_delta
            all_ids.update(fn["ids"])
            if kind == "PLUMBING":
                plumb.append(fn)
            else:
                shown.append(fn)
        grand_total += len(funcs)
        grand_non_plumb += len(shown)

        print(f"=== {rel} ({len(funcs)} total | {len(shown)} behavioral | {len(plumb)} plumbing) ===")
        target_list = funcs if args.all else shown
        for fn in target_list:
            delta_tag = " [EOR-DELTA]" if fn["delta"] else ""
            id_tag = f"  ids={','.join(fn['ids'][:6])}{'...' if len(fn['ids']) > 6 else ''}" if args.ids and fn["ids"] else ""
            print(
                f"  [{fn['kind']:8}] 0x{fn['va']} L{fn['start_line']:4}-{fn['end_line']:4} "
                f"({fn['line_count']:3}L)  {fn['name']}{delta_tag}{id_tag}"
            )
        if not args.all and plumb:
            print(f"  (plumbing omitted: {len(plumb)} — pass --all to list)")
        if args.ids and all_ids:
            print(f"  Module DAT/UI IDs ({len(all_ids)}): {', '.join(sorted(all_ids))}")
        print()

    print(f"TOTAL: {len(files)} file(s), {grand_total} functions, {grand_non_plumb} behavioral, {grand_delta} EoR-delta.")


def cmd_show(args, re_dir: Path) -> None:
    files = find_module_files(re_dir, [args.module])
    if not files:
        sys.exit(f"No module matched: {args.module}")
    if len(files) > 1:
        exact = [f for f in files if f.stem.lower() == args.module.lower().removesuffix(".c")]
        if len(exact) == 1:
            files = exact
        else:
            sys.exit(f"Ambiguous module '{args.module}': {[f.stem for f in files[:10]]}")

    funcs = parse_functions(files[0])
    pat = args.func.lower() if args.func else None
    selected = []
    for fn in funcs:
        kind = classify_func(fn)
        if not args.include_plumbing and kind == "PLUMBING" and not pat:
            continue
        if pat and pat not in fn["name"].lower() and pat != fn["va"].lower():
            continue
        selected.append(fn)

    out_text = "\n\n".join(fn["body"] for fn in selected)
    if args.out:
        Path(args.out).write_text(out_text, encoding="utf-8")
        print(f"Wrote {len(selected)} function(s) ({len(out_text)} chars) to {args.out}")
    else:
        print(out_text)


def cmd_eor(args, re_dir: Path) -> None:
    tsv = re_dir / "2015-10 11.6096" / "docs" / "symbol_transplant_11.6096.tsv"
    c_path = re_dir / "2015-10 11.6096" / "acclient.c"
    q = args.query.lower().removeprefix("0x")
    hits = []
    with tsv.open("r", encoding="utf-8", errors="replace") as f:
        header = f.readline()
        for line in f:
            parts = line.rstrip("\n").split("\t")
            if len(parts) < 5:
                continue
            va15, va13, name, mod, conf = parts[:5]
            if q in name.lower() or q == va15.lower().removeprefix("0x") or q == va13.lower().removeprefix("0x"):
                hits.append((va15, va13, name, mod, conf))

    if not hits:
        sys.exit(f"No EoR 11.6096 symbol match for '{args.query}'")

    for va15, va13, name, mod, conf in hits[:20]:
        print(f"11.6096={va15}  11.4186={va13}  [{conf}]  {name}  ({mod})")
    if len(hits) > 1 and not args.first:
        print(f"\n({len(hits)} matches; pass a narrower name or --first to dump the body)")
        return

    target_va = hits[0][0].upper().removeprefix("0X").zfill(8)
    marker = f"//----- ({target_va})"
    buf = []
    capturing = False
    with c_path.open("r", encoding="latin-1") as f:
        for line in f:
            if capturing:
                if line.startswith("//----- ("):
                    break
                buf.append(line)
            elif line.startswith(marker):
                capturing = True
                buf.append(line)
    print()
    print("".join(buf).rstrip())


def main() -> None:
    parser = argparse.ArgumentParser(description="acclient-AI-RE white-box audit helper")
    parser.add_argument("--re-dir", default=None, help="Path to acclient-AI-RE-main")
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_find = sub.add_parser("find", help="Find retail .c modules by name")
    p_find.add_argument("pattern")

    p_inv = sub.add_parser("inventory", help="List all functions in one or more retail modules")
    p_inv.add_argument("modules", nargs="+")
    p_inv.add_argument("--all", action="store_true", help="Include plumbing functions")
    p_inv.add_argument("--ids", action="store_true", help="Show referenced DAT/UI hex IDs")

    p_show = sub.add_parser("show", help="Dump function bodies from a retail module")
    p_show.add_argument("module")
    p_show.add_argument("func", nargs="?", default=None)
    p_show.add_argument("--include-plumbing", action="store_true")
    p_show.add_argument("--out", default=None)

    p_eor = sub.add_parser("eor", help="Look up and dump an EoR 11.6096 function")
    p_eor.add_argument("query")
    p_eor.add_argument("--first", action="store_true")

    args = parser.parse_args()
    re_dir = resolve_re_dir(args.re_dir)
    if args.cmd == "find":
        cmd_find(args, re_dir)
    elif args.cmd == "inventory":
        cmd_inventory(args, re_dir)
    elif args.cmd == "show":
        cmd_show(args, re_dir)
    elif args.cmd == "eor":
        cmd_eor(args, re_dir)


if __name__ == "__main__":
    main()
