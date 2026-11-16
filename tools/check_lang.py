#!/usr/bin/env python3
"""Checks translation files against their English lists:
  desktop/src/GBAForge/lang/<code>.txt  vs desktop/src/GBAForge/lang/en.txt  ({0} {1:0.#} placeholders)
  launcher/lang/<code>.txt              vs launcher/lang/en.txt              (%s %d, in order)
Every English line once, nothing extra, the same placeholders, a non-empty translation.
    python3 -I tools/check_lang.py [code ...]      (no codes: every file there)"""
import os, re, sys
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sets = [(os.path.join(root, "desktop", "src", "GBAForge", "lang"), re.compile(r"\{(\d+)(?:[,:][^}]*)?\}"), "set"),
        (os.path.join(root, "launcher", "lang"), re.compile(r"%[-+ #0-9.*]*[lhzjt]*([a-zA-Z%])"), "seq")]		# (launcher/tools/make_lang.py's)

def pairs(path):
    out = []
    for n, line in enumerate(open(path, encoding="utf-8").read().split("\n"), 1):
        if not line or line.startswith("#"): continue
        if line.count("\t") != 1: out.append((n, None, line)); continue
        out.append((n, *line.split("\t")))
    return out

codes = sys.argv[1:]
bad = 0
for d, holes, kind in sets:
    keys = [en for _, en, _ in pairs(os.path.join(d, "en.txt"))]
    targets = codes or sorted(f[:-4] for f in os.listdir(d) if f.endswith(".txt") and f != "en.txt")
    for code in targets:
        p = os.path.join(d, code + ".txt")
        where = os.path.relpath(p, root)
        if not os.path.exists(p): print(f"MISSING {where}"); bad += 1; continue
        seen = {}
        for n, en, tx in pairs(p):
            if en is None: print(f"{where}:{n}: not 'English<TAB>translation' (exactly one tab)"); bad += 1; continue
            if en not in keys: print(f"{where}:{n}: English not in the list: {en[:70]!r}"); bad += 1; continue
            if en in seen: print(f"{where}:{n}: twice: {en[:70]!r}"); bad += 1
            seen[en] = tx
            if not tx.strip(): print(f"{where}:{n}: empty translation"); bad += 1; continue
            if kind == "set": a = holes.findall(en); b = holes.findall(tx)
            else: a, b = ([m.group(0) for m in holes.finditer(t) if m.group(1) != "%"] for t in (en, tx))		# (whole: %5d isn't %d; %% isn't one)
            if (sorted(a) != sorted(b)) if kind == "set" else (a != b):
                print(f"{where}:{n}: placeholders {a} vs {b}: {en[:50]!r}"); bad += 1
        for k in keys:
            if k not in seen: print(f"{where}: untranslated: {k[:70]!r}"); bad += 1
        print(f"{where}: {len(seen)}/{len(keys)}")
print("OK" if bad == 0 else f"{bad} problems")
sys.exit(1 if bad else 0)
