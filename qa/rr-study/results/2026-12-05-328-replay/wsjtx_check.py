"""#328: how many of the replay's rows does WSJT-X's live log of the same cycles also list?
HK-037: message text is hashed inside the function that reads ALL.TXT; only counts are printed."""
import csv, hashlib, os, re, sys
from collections import defaultdict

base, alltxt_root = sys.argv[1], sys.argv[2]
line_rx = re.compile(r"^(\d{6}_\d{6})\s+[\d.]+\s+Rx\s+FT8\s+-?\d+\s+-?[\d.]+\s+(\d+)\s+(.*?)\s*$")
marker_rx = re.compile(r"(\s+(\?\s*)?a\d{1,2}|\s+\?)$")


def load(arm):
    d = defaultdict(dict)
    for r in csv.DictReader(open(f"{base}/{arm}-rows.csv")):
        d[r["stamp"]].setdefault(r["textSha"], (int(r["freqHz"]), float(r["dt"])))
    return d


def sha(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:16].upper()


def wsjtx(root, stamps):
    d, files, markers = defaultdict(set), 0, 0
    for folder, _, names in os.walk(root):
        for name in names:
            if name.lower() != "all.txt":
                continue
            files += 1
            with open(os.path.join(folder, name), encoding="utf-8", errors="replace") as h:
                for line in h:
                    m = line_rx.match(line)
                    if m and m.group(1) in stamps:
                        text = marker_rx.sub("", m.group(3)).strip()
                        markers += text != m.group(3)
                        d[m.group(1)].add(sha(text))
    return d, files, markers


old, new = load("old"), load("new")
stamps = set(old) | set(new)
w, files, markers = wsjtx(alltxt_root, stamps)
print(f"WSJT-X: {files} ALL.TXT file(s); cycles covered {len(w)} of {len(stamps)}; rows {sum(len(v) for v in w.values())}; "
      f"({sum(len(v) for v in w.values()) / max(1, len(w)):.1f}/cycle); lines with a trailing marker {markers}")
edge = lambda r: r[1] < 0.16 or r[1] > 2.52


def group(s, k, v):
    if edge(v):
        return "at an edge"
    near = any(abs(x[0] - v[0]) <= 50 for src in (old[s], new[s]) for kk, x in src.items() if kk != k and edge(x))
    return "next to an edge row" if near else "elsewhere"


for name, rows, other, want_in_other in (("found by both builds", new, old, True), ("new only", new, old, False), ("old only", old, new, False)):
    tot, hit = defaultdict(int), defaultdict(int)
    for s in sorted(stamps):
        for k, v in rows[s].items():
            if (k in other[s]) != want_in_other:
                continue
            for g in ("all", group(s, k, v)):
                tot[g] += 1
                hit[g] += k in w.get(s, ())
    print(f"{name}: " + "; ".join(f"{g} {hit[g]} of {tot[g]} also in WSJT-X ({hit[g] / tot[g] * 100:.0f} %)"
                                  for g in ("all", "at an edge", "next to an edge row", "elsewhere") if tot[g]))
