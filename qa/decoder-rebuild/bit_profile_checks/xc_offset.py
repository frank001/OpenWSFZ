"""How many XC population rows fall inside the prior's window at the code's 0.6 s conversion and at lean's 0.7 s. Counts only. A ceiling: inside the window is not decoded."""
import collections, sys
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile_xc as X
S, AC = X.S, X.AC
wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
live = AC.parse_all_txt(S.G + r"\owsfz\ALL.TXT")
keys = {S.key(r) for r in live}
by = collections.defaultdict(list)
for r in X.read_rows(r"D:\Projects\claude\_qa-scratch\bit-profile\xc-rows.csv"):
    by[(r["ts"], AC.normalize_hash_tokens(r["message"]))].append(r)
c = collections.Counter()
for a in S.classify(wsx, live):
    if a["matched"]:
        continue
    r, msg = wsx[a["i"]], a["key"][1]
    if "<" in r["message"] or (r["ts"], msg) in by or not any((X.shift(r["ts"], 15*n), msg) in keys for n in X.AGES):
        continue
    for n in X.AGES:
        fed = [x for x in by.get((X.shift(r["ts"], 15*n), msg), []) if x["batch"] in (1, 2)]
        if fed:
            p = fed[0]
            if abs(r["freq_hz"] - p["freq"]) <= 3.0 + 1e-9:
                i6 = abs(r["dt"] - (p["dt"] - 0.6)) <= 0.12 + 1e-9
                i7 = abs(r["dt"] - (p["dt"] - 0.7)) <= 0.12 + 1e-9
                c["freq ok: inside at 0.6 %d, at 0.7 %d" % (i6, i7)] += 1
            else:
                c["freq outside"] += 1
            break
    else:
        c["no fed prior"] += 1
print(dict(c))
