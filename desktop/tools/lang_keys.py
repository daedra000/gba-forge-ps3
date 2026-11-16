#!/usr/bin/env python3
"""Writes desktop/src/GBAForge/lang/en.txt: every string the app shows (the L.T("...") and
L.N(n, "...", "...") literals in src), "English<TAB>English" a line: the list to translate.
    python3 -I desktop/tools/lang_keys.py"""
import os, re

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = os.path.join(here, "src", "GBAForge")
lit = r'"((?:[^"\\]|\\.)*)"'
pat_t = re.compile(r'\bL\.T\(\s*' + lit)
pat_n = re.compile(r'\bL\.N\([^,]+,\s*' + lit + r'\s*,\s*' + lit)
found = []
def add(s):
    s = s.replace('\\"', '"').replace("\\\\", "\\")
    if s not in found: found.append(s)
for root, _, fs in os.walk(src):
    if os.sep + "bin" in root or os.sep + "obj" in root: continue
    for f in sorted(fs):
        if not f.endswith(".cs"): continue
        # (comments aren't shown: "// ...", "/// ..." lines dropped first)
        text = "\n".join(l for l in open(os.path.join(root, f), encoding="utf-8").read().split("\n") if not l.lstrip().startswith("//"))
        for m in pat_t.finditer(text): add(m.group(1))
        for m in pat_n.finditer(text): add(m.group(1)); add(m.group(2))
with open(os.path.join(src, "lang", "en.txt"), "w", encoding="utf-8") as o:
    o.write("# GBA Forge for PS3's English: the strings to translate (desktop/tools/lang_keys.py).\n")
    o.write("# Each language's file: \"English<TAB>translation\" a line; keep {0}, {1:0.#}... as they are.\n")
    for s in found:
        e = s.replace("\\n", "\\n")
        o.write(e + "\t" + e + "\n")
print(f"wrote lang/en.txt: {len(found)} strings")
