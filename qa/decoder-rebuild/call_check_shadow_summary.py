"""Counts only. Shadow-on run: the cross-cycle stage's live and shadow detections, and whether publishing is unchanged against the retry-OFF run of the same settings."""
import collections, csv, json, re, sys
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import start_cut_floor as C
rows = list(csv.DictReader(open("shadow-xcline.csv", newline="")))
tot, out = collections.Counter(), collections.Counter()
for r in rows:
    out[r["outcome"]] += 1
    for k, v in r.items():
        if k not in ("stamp", "outcome") and v:
            tot[k] += int(v)
a = C.read("shadow-rows.csv")
b = C.read(r"D:\Projects\claude\_qa-scratch\start-cut\runs\OFF-rows.csv")
ka, kb = (collections.Counter((C.key(r), r["batch"]) for r in x) for x in (a, b))
done = re.findall(r"done: \d+ cycles, warnings\+errors=\d+", open("shadow.log", errors="replace").read())
res = {"cycles": len(rows), "harness": done, "outcomes": dict(out), "totals": dict(tot), "shadow_per_live_detection": round(tot["shadowDetected"] / tot["detected"], 5),
       "live_detections_per_template": round(tot["detected"] / tot["testedLive"], 5), "shadow_detections_per_template": round(tot["shadowDetected"] / tot["testedShadow"], 6),
       "published_rows": len(a), "retry_off_rows": len(b), "identical": sum((ka & kb).values())}
print(json.dumps(res, indent=1))
json.dump(res, open("shadow-summary.json", "w"), indent=1)
