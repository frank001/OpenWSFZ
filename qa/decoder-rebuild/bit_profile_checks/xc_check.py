"""Two sanity checks on the XC classes. Counts only; text is compared, never printed."""
import collections, csv, sys
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile_xc as X
S, AC = X.S, X.AC
wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
rep = X.read_rows(r"D:\Projects\claude\_qa-scratch\bit-profile\xc-rows.csv")
by = {(r["ts"], AC.normalize_hash_tokens(r["message"])): r for r in rep}
d = collections.defaultdict(list)
for r in wsx:
    o = by.get((r["ts"], AC.normalize_hash_tokens(r["message"])))
    if o:
        d[o["batch"]].append(round(o["dt"] - r["dt"], 1))
for b, v in sorted(d.items()):
    c = collections.Counter(v); v.sort()
    print("batch", b, "n", len(v), "our dt - wsjtx dt: median", v[len(v)//2], "shares", {k: round(n/len(v), 3) for k, n in sorted(c.items()) if n/len(v) > .02})
acc = collections.Counter(); n = 0
for r in csv.DictReader(open(r"D:\Projects\claude\_qa-scratch\bit-profile\xc-xc.tsv"), delimiter="\t"):
    if r["kind"] == "0" and float(r["sstar"]) >= X.T_E and float(r["sp"]) >= X.T_P:
        acc[round(float(r["offS"]), 2)] += 1; n += 1
print("accepted templates", n, "argmax dt offset from the prior (s): shares", {k: round(v/n, 3) for k, v in sorted(acc.items()) if v/n > .02})
live = AC.parse_all_txt(S.G + r"\owsfz\ALL.TXT"); keys = {S.key(r) for r in live}
ann = S.classify(wsx, live)
c = collections.Counter()
for a in ann:
    if a["matched"]:
        continue
    r = wsx[a["i"]]
    for n_ in (2, 4):
        if (X.shift(r["ts"], 15*n_), a["key"][1]) in keys:
            c["30or60 total"] += 1
            c["30or60 no '<'"] += "<" not in r["message"]
            break
print(dict(c), {k: round(100*v/len(wsx), 3) for k, v in c.items()})
