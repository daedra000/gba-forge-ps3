#!/usr/bin/env python3
"""Compiles launcher/lang/<code>.txt into src/lang_data.c (the translations go inside the EBOOT).
A line is "English<TAB>translation"; "\\n" is a new line; "#" starts a comment line. A translation
whose printf conversions (%s, %d...) aren't the English's, in the same order, is left out (it
would read the wrong arguments) and reported. A key that isn't in en.txt is reported too.
    python3 -I launcher/tools/make_lang.py
    python3 -I launcher/tools/make_lang.py --out DIR/lang_data.c     (elsewhere: the tests, leaving src alone)"""
import os, re, sys

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# --keys: lang/en.txt from every tr("...") and N_("...") in src (the list to translate)
if "--keys" in sys.argv:
    lit = re.compile(r'(?:\btr|\bN_)\(\s*"((?:[^"\\]|\\.)*)"\s*\)')
    found = []
    for root, _, fs in os.walk(os.path.join(here, "src")):
        if "thirdparty" in root: continue
        for f in sorted(fs):
            if f.endswith(".c") and f != "lang_data.c":
                for m in lit.finditer(open(os.path.join(root, f), encoding="utf-8").read()):
                    k = m.group(1).encode().decode("unicode_escape").encode("latin-1").decode("utf-8")
                    if k not in found: found.append(k)
    with open(os.path.join(here, "lang", "en.txt"), "w", encoding="utf-8") as o:
        o.write("# The launcher's English: the strings to translate (tools/make_lang.py --keys).\n")
        o.write("# Each language's file: \"English<TAB>translation\" a line; keep %s, %d... in the same order.\n")
        for k in found: o.write(k.replace("\n", "\\n") + "\t" + k.replace("\n", "\\n") + "\n")
    print(f"wrote lang/en.txt: {len(found)} strings")
    sys.exit(0)
langdir = os.path.join(here, "lang")
spec = re.compile(r"%[-+ #0-9.*]*[lhzjt]*([a-zA-Z%])")		# (a * width or precision is an argument too)

def specs(s): return [m.group(0) for m in spec.finditer(s) if m.group(1) != "%"]
# (control characters escaped too: a stray tab or CR can't end up raw inside a C string)
def c_str(s): return '"' + "".join("\\\\" if c == "\\" else '\\"' if c == '"' else "\\n" if c == "\n" else c if ord(c) >= 32 else "\\%03o" % ord(c) for c in s) + '"'

def read(path):
    pairs = []
    # (utf-8-sig and CRLF: a file saved by a Windows editor reads the same)
    for n, line in enumerate(open(path, encoding="utf-8-sig").read().replace("\r\n", "\n").split("\n"), 1):
        if not line.strip() or line.startswith("#"): continue
        if "\t" not in line: print(f"{os.path.basename(path)}:{n}: no tab", file=sys.stderr); continue
        en, tx = line.split("\t", 1)
        pairs.append((en.replace("\\n", "\n"), tx.replace("\\n", "\n")))
    return pairs

keys = {en for en, _ in read(os.path.join(langdir, "en.txt"))}
problems = 0
out = ["// made by tools/make_lang.py from lang/*.txt; don't edit", '#include "lang.h"', ""]
codes = []
for f in sorted(os.listdir(langdir)):
    code = f[:-4]
    if not f.endswith(".txt") or code == "en": continue
    good = []
    for en, tx in read(os.path.join(langdir, f)):
        if en not in keys:
            print(f"{f}: not an English string the launcher uses: {en[:60]!r}", file=sys.stderr); problems += 1; continue
        if specs(en) != specs(tx):
            print(f"{f}: conversions differ, left out: {en[:60]!r}", file=sys.stderr); problems += 1; continue
        good.append((en, tx))
    missing = keys - {en for en, _ in good}
    if missing: print(f"{f}: {len(missing)} of {len(keys)} untranslated (English shows)", file=sys.stderr)
    name = "tx_" + code.replace("-", "_")
    out.append(f"static const char *const {name}[] = {{")
    for en, tx in good: out.append(f"\t{c_str(en)}, {c_str(tx)},")
    out.append("};")
    codes.append((code, name, len(good)))
out.append("const lang_data_t lang_data[] = {")
for code, name, n in codes: out.append(f'\t{{"{code}", {name}, {n}}},')
out.append("};")
out.append(f"const int lang_data_count = {len(codes)};")
dest = sys.argv[sys.argv.index("--out") + 1] if "--out" in sys.argv[:-1] else os.path.join(here, "src", "lang_data.c")
open(dest, "w", encoding="utf-8").write("\n".join(out) + "\n")
print(f"wrote {os.path.relpath(dest, here) if dest.startswith(here) else dest}: {len(codes)} languages, {len(keys)} strings" + (f", {problems} problems" if problems else ""))
