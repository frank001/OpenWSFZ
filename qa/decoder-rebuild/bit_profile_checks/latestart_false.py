"""What are the 'false' outputs? Counts only: all-zero payload (a decoder discards it) or not, per group and rule, at the probe position."""
import collections, json, sys
import numpy as np
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile as B
rows, _ = B.load_population()
rows.sort(key=lambda r: r["stamp"])
d = B.lib()
import bit_profile_latestart as L
gen = B.load_generator()
heard = collections.defaultdict(set)
for r in B.AC.parse_all_txt(B.S.G + r"\wsjt-x\ALL.TXT"):
    cw, why = B.codewords(d, gen, r["message"])
    for z in cw:
        heard[r["ts"]].add(tuple(int(v) for v in z[:77]))
c = collections.Counter()
real = L.decode
last = wf = None
def spy(d_, llr, erase, cws):
    x = llr.copy()
    for k in erase:
        x[3*k:3*k+3] = 0.0
    ok, bits = B.ldpc(d_, x)
    if ok and not (cws and any(bits[:77] == [int(v) for v in z[:77]] for z in cws)):
        c[(cur, "a message WSJT-X decoded that cycle" if tuple(bits[:77]) in heard[last] else "not in WSJT-X cycle list")] += 1
    return real(d_, llr, erase, cws)
L.decode = spy
saved = {r["i"]: r for r in json.load(open("rows-v2.json"))}
for r in rows:
    if r["set"] == "TW" and saved[r["i"]]["group"] != "G5":
        continue
    if r["stamp"] != last:
        last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
    cur = r["set"]
    L.attempt(d, wf, r["f"], r["t"], [] if cur == "NW" else [np.array(z, dtype=bool) for z in r["cws"]], None)
print({"%s %s" % k: v for k, v in c.items()}, "(every attempt of base, b1 and b2 counted)")
