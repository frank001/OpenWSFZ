"""#328 replay summary. Reads the per-cycle and per-row files; prints and writes aggregates only (HK-037)."""
import csv, statistics, sys
from collections import defaultdict

base = sys.argv[1]


def load(arm):
    cycles = {r["stamp"]: r for r in csv.DictReader(open(f"{base}/{arm}-cycles.csv"))}
    rows = defaultdict(dict)
    for r in csv.DictReader(open(f"{base}/{arm}-rows.csv")):
        rows[r["stamp"]].setdefault(r["textSha"], (int(r["freqHz"]), float(r["dt"]), int(r["batch"])))
    return cycles, rows


oc, orow = load("old")
nc, nrow = load("new")
assert oc.keys() == nc.keys(), "the two builds did not run the same cycles"
stamps = sorted(oc)
n = len(stamps)


def at_edge(row):  # published DT: a signal starts at about DT - 0.16 s and lasts 12.64 s
    return row[1] < 0.16 or row[1] > 2.52


def pct(v, p):
    s = sorted(v)
    return s[min(len(s) - 1, int(round(p * (len(s) - 1))))]


old_n = sum(len(orow[s]) for s in stamps)
new_n = sum(len(nrow[s]) for s in stamps)
print(f"cycles {n}")
print(f"decodes (distinct texts per cycle): old {old_n} ({old_n / n:.2f}/cycle), new {new_n} ({new_n / n:.2f}/cycle), "
      f"difference {new_n - old_n:+d} ({(new_n - old_n) / old_n * 100:+.2f} %)")
for lo, hi in ((0, 29), (30, 39), (40, 49), (50, 999)):
    sel = [s for s in stamps if lo <= len(orow[s]) <= hi]
    if sel:
        a = sum(len(orow[s]) for s in sel)
        b = sum(len(nrow[s]) for s in sel)
        print(f"  old density {lo}-{hi if hi < 999 else '+'}: {len(sel)} cycles, old {a / len(sel):.2f}, new {b / len(sel):.2f}, {(b - a) / a * 100:+.2f} %")

for name, mine, other in (("new only", nrow, orow), ("old only", orow, nrow)):
    only = [(s, k, v) for s in stamps for k, v in mine[s].items() if k not in other[s]]
    own_edge = sum(1 for _, _, v in only if at_edge(v))
    near = 0
    for s, k, v in only:
        neighbours = [x for src in (orow[s], nrow[s]) for kk, x in src.items() if kk != k and at_edge(x)]
        if not at_edge(v) and any(abs(x[0] - v[0]) <= 50 for x in neighbours):
            near += 1
    early = sum(1 for _, _, v in only if v[1] < -1.44)
    batch = defaultdict(int)
    for _, _, v in only:
        batch[v[2]] += 1
    t = len(only)
    share = lambda x: f"{x} ({x / t * 100:.0f} %)" if t else "0"
    print(f"{name}: {t} rows; itself at an edge {share(own_edge)}; not at an edge but within 50 Hz of an edge row {share(near)}; "
          f"starts earlier than -1.6 s {share(early)}; by batch {dict(sorted(batch.items()))}")

cyc_gain = [len(nrow[s]) - len(orow[s]) for s in stamps]
print(f"cycles with more decodes {sum(1 for x in cyc_gain if x > 0)}, fewer {sum(1 for x in cyc_gain if x < 0)}, equal {sum(1 for x in cyc_gain if x == 0)}")
for arm, rows in (("old", orow), ("new", nrow)):
    e = sum(1 for s in stamps for v in rows[s].values() if at_edge(v))
    tot = sum(len(rows[s]) for s in stamps)
    print(f"{arm}: rows at an edge {e} of {tot} ({e / tot * 100:.2f} %)")

for arm, c in (("old", oc), ("new", nc)):
    f = lambda k: [float(c[s][k]) for s in stamps]
    wall, cand = f("wallMs"), f("candidates")
    print(f"{arm}: wall ms median {statistics.median(wall):.0f} / P90 {pct(wall, .9):.0f} / max {max(wall):.0f}; "
          f"fitNone/cycle {sum(f('fitNone')) / n:.3f}; fit_edge/cycle {sum(f('fitEdge')) / n:.3f}; "
          f"round-0 candidates median {statistics.median(cand):.0f} / max {max(cand):.0f}, cycles at max {sum(1 for x in cand if x == max(cand))}; "
          f"abandoned {sum(f('abandoned')):.0f}; lean lines {sorted(set(f('leanLines')))}")
