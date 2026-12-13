"""#328: order of the paths over time for the 14 early rows. Times and tags only (HK-037)."""
import csv, sys
b = sys.argv[1]
old = {(r["stamp"], r["textSha"]) for r in csv.DictReader(open(f"{b}/old-rows.csv"))}
run = list(csv.DictReader(open(f"{b}/prov/run-rows.csv")))
early = [r for r in run if float(r["dt"]) < -1.44 and (r["stamp"], r["textSha"]) not in old]
name = {"0": "ordinary", "1": "residual", "2": "coherent-fallback", "3": "cross-cycle-template"}
for r in early:
    print(r["stamp"][7:], name[r["path"]], "apKind=" + r["apKind"], "batch", r["batch"], "DT", r["dt"])
