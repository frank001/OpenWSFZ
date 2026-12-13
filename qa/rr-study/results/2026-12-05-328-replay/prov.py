"""#328: AP provenance of the new-only early rows. Counts only (HK-037)."""
import csv, sys
from collections import Counter
b = sys.argv[1]
load = lambda p: list(csv.DictReader(open(p)))
old, first, run = load(f"{b}/old-rows.csv"), load(f"{b}/new-rows.csv"), load(f"{b}/prov/run-rows.csv")
key = lambda r: (r["stamp"], r["textSha"], r["freqHz"], r["dt"], r["batch"])
print(f"repeat vs first new run: {len(run)} and {len(first)} rows; identical (time, text, freq, DT, batch): {Counter(map(key, run)) == Counter(map(key, first))}")
had = {(r["stamp"], r["textSha"]) for r in old}
newonly = [r for r in run if (r["stamp"], r["textSha"]) not in had]
tags = lambda rows: dict(Counter((f"apKind={r['apKind']}", f"path={r['path']}", f"batch={r['batch']}") for r in rows))
early = [r for r in newonly if float(r["dt"]) < -1.44]
print(f"new-only rows earlier than -1.6 s: {len(early)}")
for k, v in sorted(tags(early).items()):
    print("  ", *k, "->", v)
print("all new-only rows by apKind:", dict(Counter(r["apKind"] for r in newonly)), "by path:", dict(Counter(r["path"] for r in newonly)))
print("all rows of the run by apKind:", dict(Counter(r["apKind"] for r in run)), "by path:", dict(Counter(r["path"] for r in run)))
