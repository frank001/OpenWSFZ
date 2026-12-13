"""#328: a closer look at rows WSJT-X does not list in the same cycle. Counts and numbers only (HK-037)."""
import sys, statistics
from collections import defaultdict

sys.argv = [sys.argv[0], sys.argv[1], sys.argv[2]]
exec(open(f"{sys.argv[1]}/wsjtx_check.py").read().split('old, new = load("old"), load("new")')[0])


def whole_night(root):
    """sha -> set of stamps, over the whole WSJT-X log."""
    d = defaultdict(set)
    for folder, _, names in os.walk(root):
        for name in names:
            if name.lower() == "all.txt":
                with open(os.path.join(folder, name), encoding="utf-8", errors="replace") as h:
                    for line in h:
                        m = line_rx.match(line)
                        if m:
                            d[sha(marker_rx.sub("", m.group(3)).strip())].add(m.group(1))
    return d


old, new = load("old"), load("new")
stamps = set(old) | set(new)
same, _, _ = wsjtx(sys.argv[2], stamps)
night = whole_night(sys.argv[2])


def report(name, picked):
    n = len(picked)
    if not n:
        return
    in_cycle = sum(k in same.get(s, ()) for s, k, _ in picked)
    elsewhere = sum(k not in same.get(s, ()) and k in night for s, k, _ in picked)
    never = n - in_cycle - elsewhere
    print(f"{name}: {n} rows; WSJT-X lists the text in the same cycle {in_cycle}, only in another cycle of the night {elsewhere}, never {never}")


early = lambda v: v[1] < -1.44
head = lambda v: v[1] < 0.16
tail = lambda v: v[1] > 2.52
newonly = [(s, k, v) for s in sorted(stamps) for k, v in new[s].items() if k not in old[s]]
shared = [(s, k, v) for s in sorted(stamps) for k, v in new[s].items() if k in old[s]]
report("found by both", shared)
report("new only", newonly)
report("  new only, starts earlier than -1.6 s", [r for r in newonly if early(r[2])])
report("  new only, starts early but later than -1.6 s", [r for r in newonly if head(r[2]) and not early(r[2])])
report("  new only, ends past the window", [r for r in newonly if tail(r[2])])
report("  new only, wholly inside", [r for r in newonly if not head(r[2]) and not tail(r[2])])
report("found by both, ends past the window", [r for r in shared if tail(r[2])])
report("found by both, starts before the window", [r for r in shared if head(r[2])])
e = [r for r in newonly if early(r[2])]
if e:
    dts = sorted(r[2][1] for r in e)
    print(f"the earlier-than-1.6-s rows: DT min {dts[0]} median {statistics.median(dts)} max {dts[-1]}; distinct frequencies (10 Hz bins) {len({r[2][0] // 10 for r in e})}; distinct texts {len({r[1] for r in e})}")
    # does the same build print the same text again in this slice?
    allnew = defaultdict(set)
    for s in stamps:
        for k in new[s]:
            allnew[k].add(s)
    print(f"  of those, text also printed by the new build in another cycle of the slice: {sum(len(allnew[k]) > 1 for _, k, _ in e)} of {len(e)}")
