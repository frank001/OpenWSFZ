"""Sensitivity (not a class change): the spec's BURST null places wrong BITS uniformly; this one shuffles each row's per-SYMBOL error counts over the 58 data symbols, so the
within-symbol clustering is kept and only the time order is removed. Counts only."""
import collections, json, os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B
os.chdir(B.OUT)   # reads rows-v2.json and summary-v2.json written by bit_profile.py
saved = {r["i"]: r for r in json.load(open("rows-v2.json"))}
rows, _ = B.load_population()
rows.sort(key=lambda r: r["stamp"])
last = wf = None
res = collections.defaultdict(collections.Counter)
for r in rows:
    s = saved[r["i"]]
    if s["E"] < 10:
        if s["set"] == "TW":
            g = "G5" if s["group"] == "G5" else "G3+G4" if s["group"] in ("G3", "G4") else "other"
            for gg in (g, "all"):
                res[gg]["class NEAR"] += 1
                res[gg]["spec class NEAR"] += 1
        continue
    if r["stamp"] != last:
        last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
    m = B.extract(wf, r["f"] + s["df"] * B.STEP_HZ, r["t"] + s["dt"] * B.STEP_S)
    e, k, wrong = B.errors(m, [np.array(c, dtype=bool) for c in r["cws"]])
    assert e == s["E"]
    per = wrong.reshape(58, 3).sum(axis=1)
    rng = np.random.default_rng(B.SEED_BNULL + r["i"])
    perm = per[np.argsort(rng.random((2000, 58)), axis=1)]
    c = np.concatenate((np.zeros((2000, 1), dtype=np.int64), np.cumsum(perm, axis=1)), axis=1)
    v = np.sort((c[:, 15:] - c[:, :-15]).max(axis=1) / e)
    p95 = float(v[int(0.95 * 1999)])
    g = s["set"] if s["set"] != "TW" else "G5" if s["group"] == "G5" else "G3+G4" if s["group"] in ("G3", "G4") else "other"
    th = json.load(open("summary-v2.json"))["thresholds"]
    if s["set"] == "TW":
        for gg in (g, "all"):
            res[gg]["class " + B.classify_row(dict(s, Bnull95=p95), th)] += 1
            res[gg]["spec class " + B.classify_row(s, th)] += 1
    res[g]["n E>=10"] += 1
    res[g]["spec BURST (B > bit null)"] += s["B"] > s["Bnull95"] and s["E"] < 69
    res[g]["symbol-null BURST"] += s["B"] > p95 and s["E"] < 69
    res[g]["B > bit null, any E"] += s["B"] > s["Bnull95"]
    res[g]["B > symbol null, any E"] += s["B"] > p95
for g, c in res.items():
    print(g, dict(c))
tw = [r for r in saved.values() if r["set"] == "TW" and r["group"] == "G5"]
edge = sum(abs(r["df"]) == 2 or abs(r["dt"]) == 2 for r in tw)
print("G5 best point on the edge of the 25-point square:", edge, "of", len(tw), "; NOSIGNAL among them", sum((abs(r["df"]) == 2 or abs(r["dt"]) == 2) and r["E"] >= 69 for r in tw), "of", sum(r["E"] >= 69 for r in tw))
print("G5 round of the position:", dict(collections.Counter(r["round"] for r in tw)))
