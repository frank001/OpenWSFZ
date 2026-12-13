#!/usr/bin/env python3
"""STRONG-MISS (lean) analysis (Architect spec qa/rr-study/2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md, parts B and C).

  python -I sm_lean_analyze.py c0                      # populations G1-G5, CTL; prints the C0 check against the spec's desk counts
  python -I sm_lean_analyze.py classes [--ows P] [--wsx P]   # C0 + V1/V2 + classes B-LIVE / B-CAPTURE / B-DECODER per group and CTL

HK-037 / NFR-021: message text is read here and never printed or written. Output = counts only. The replay rows (text-bearing .tsv) stay under
D:\\Projects\\claude\\_qa-scratch\\strong-miss-lean\\runs and are read by this code only.

Match key = anova_common.match_pairs' key (ts, normalize_hash_tokens(message)), consumed as a multiset in WSJT-X file order. The predicates are the spec's section 2.1, as code.
"""
import collections
import json
import os
import random
import sys

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\endurance")
import anova_common as AC  # noqa: E402

G = r"D:\Projects\claude\OpenWSFZ\artefacts\20261205_2153_endurance_run-gathered"
SC = r"D:\Projects\claude\_qa-scratch\strong-miss-lean"
OWS_ROWS = SC + r"\runs\R-OWS-rows.csv"      # tab-separated, text-bearing (the harness names it .csv)
WSX_ROWS = SC + r"\runs\R-WSX-rows.csv"
OUT = SC + r"\out"

STRONG_DB = -10          # spec 2.1: strong = wsx.snr > -10
NEIGHBOUR_DB = 15        # d15: a WSJT-X row in the same cycle at least this much stronger
G3_HZ, G4_HZ = 50, 250   # G3 < 50 Hz; G4 50 to < 250 Hz; G5 >= 250 Hz
CTL_SEED, CTL_N = 20261206, 2000
DESK = {"strong": 60531, "missed": 2547, "G1": 184, "G2": 242, "G3": 527, "G4": 510, "G5": 1084, "ctl_pool": 57984}   # the spec's desk counts (inherited constants, asserted as reported)
V1_REPRO, V1_EXTRA, V2_CTL = 0.99, 0.01, 0.97                                                                      # spec 2.3, sources named there
assert DESK["strong"] - DESK["missed"] == DESK["ctl_pool"]   # 57,984 = ALL strong matched rows (the spec calls them "plain"; 3,414 of them are hashed G2). The control draws from the plain G3/G4/G5 ones only (54,570 on this night).


def key(r):
    return (r["ts"], AC.normalize_hash_tokens(r["message"]))


def read_tsv(path):
    rows = []
    with open(path, encoding="utf-8", errors="replace") as fh:       # read by code only (HK-037)
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) < 6 or c[0] == "stamp":
                continue
            rows.append({"ts": c[0], "snr": float(c[3]), "freq_hz": float(c[1]), "message": c[5]})
    return rows


def classify(wsx, live):
    """Per WSJT-X row: missed (live), group. Returns (rows annotated in file order, counts)."""
    avail = collections.Counter(key(r) for r in live)
    by_ts = collections.defaultdict(list)
    for i, r in enumerate(wsx):
        by_ts[r["ts"]].append(i)
    ann = []
    for i, r in enumerate(wsx):
        k = key(r)
        matched = avail[k] > 0
        if matched:
            avail[k] -= 1
        t = r["message"]
        g1 = ";" in t
        g2 = (not g1) and "<" in t
        d15 = float("inf")
        for j in by_ts[r["ts"]]:
            if j != i and wsx[j]["snr"] >= r["snr"] + NEIGHBOUR_DB:
                d15 = min(d15, abs(wsx[j]["freq_hz"] - r["freq_hz"]))
        if g1:
            grp = "G1"
        elif g2:
            grp = "G2"
        elif d15 < G3_HZ:
            grp = "G3"
        elif d15 < G4_HZ:
            grp = "G4"
        else:
            grp = "G5"
        ann.append({"i": i, "strong": r["snr"] > STRONG_DB, "matched": matched, "grp": grp, "key": k})
    return ann


def ctl_sample(ann):
    pool = [a for a in ann if a["strong"] and a["matched"] and a["grp"] in ("G3", "G4", "G5")]
    n = len(pool)
    strata = {g: [a for a in pool if a["grp"] == g] for g in ("G3", "G4", "G5")}
    quota = {g: CTL_N * len(v) / n for g, v in strata.items()}
    take = {g: int(q) for g, q in quota.items()}
    for g in sorted(quota, key=lambda g: quota[g] - take[g], reverse=True)[: CTL_N - sum(take.values())]:
        take[g] += 1
    rng = random.Random(CTL_SEED)
    out = []
    for g in ("G3", "G4", "G5"):
        out += rng.sample(strata[g], take[g])
    return out, len(pool), take


def main():
    mode = sys.argv[1]
    wsx_all = AC.parse_all_txt(G + r"\wsjt-x\ALL.TXT")
    live_all = AC.parse_all_txt(G + r"\owsfz\ALL.TXT")
    cyc = [s[:13] for s in open(SC + r"\cycles_both.txt").read().split() if s]
    cycset = set(cyc)
    res = {"wsx_rows_all": len(wsx_all), "live_rows_all": len(live_all)}
    for label, wsx, live in (("all_rows", wsx_all, live_all),
                             ("cycle_window", [r for r in wsx_all if r["ts"] in cycset], [r for r in live_all if r["ts"] in cycset])):
        ann = classify(wsx, live)
        st = [a for a in ann if a["strong"]]
        cnt = collections.Counter(a["grp"] for a in st if not a["matched"])
        pool = sum(1 for a in st if a["matched"] and a["grp"] in ("G3", "G4", "G5"))
        res[label] = {"wsx_rows": len(wsx), "live_rows": len(live), "strong": len(st), "missed": sum(1 for a in st if not a["matched"]),
                      "G1": cnt["G1"], "G2": cnt["G2"], "G3": cnt["G3"], "G4": cnt["G4"], "G5": cnt["G5"], "ctl_pool_strong_matched_plain": pool,
                      "g1_all_snr": sum(1 for a in ann if a["grp"] == "G1")}
    for label in ("all_rows", "cycle_window"):
        res[label]["C0_equals_desk"] = all(res[label][k] == DESK[k] for k in ("strong", "missed", "G1", "G2", "G3", "G4", "G5"))
    print(json.dumps(res, indent=1))
    if mode == "c0":
        return
    assert res["all_rows"]["C0_equals_desk"], "C0 not reproduced on the full ALL.TXT files: report the difference before any class is read"
    use = "all_rows"
    wsx = wsx_all if use == "all_rows" else [r for r in wsx_all if r["ts"] in cycset]
    live = live_all if use == "all_rows" else [r for r in live_all if r["ts"] in cycset]
    ann = classify(wsx, live)
    ows = read_tsv(OWS_ROWS)
    wsr = read_tsv(WSX_ROWS)
    # V1: the replay reproduces live (multiset, same key)
    lv = collections.Counter(key(r) for r in live)
    rp = collections.Counter(key(r) for r in ows)
    repro = sum(min(c, rp[k]) for k, c in lv.items())
    extra = sum(max(0, c - lv[k]) for k, c in rp.items())
    v1 = {"live_rows": len(live), "reproduced": repro, "repro_frac": round(repro / len(live), 5), "extra": extra, "extra_frac": round(extra / len(live), 5),
          "PASS": repro / len(live) >= V1_REPRO and extra / len(live) <= V1_EXTRA}
    # classes: each target consumes R-OWS then R-WSX multisets in WSJT-X file order
    av_o, av_w = collections.Counter(key(r) for r in ows), collections.Counter(key(r) for r in wsr)
    cls = {}
    for a in ann:
        k = a["key"]
        in_o = av_o[k] > 0
        if in_o:
            av_o[k] -= 1
        in_w = av_w[k] > 0
        if in_w:
            av_w[k] -= 1
        cls[a["i"]] = "B-LIVE" if in_o else ("B-CAPTURE" if in_w else "B-DECODER")
    tab = {g: collections.Counter(cls[a["i"]] for a in ann if a["strong"] and not a["matched"] and a["grp"] == g) for g in ("G1", "G2", "G3", "G4", "G5")}
    ctl, pool, take = ctl_sample(ann)
    ctab = collections.Counter(cls[a["i"]] for a in ctl)
    # CTL decode rates on each capture (the control's reproduction rates)
    c_ows = sum(1 for a in ctl if cls[a["i"]] == "B-LIVE") / len(ctl)
    out = {"basis": use, "V1": v1, "V2": {"ctl_n": len(ctl), "pool": pool, "strata": take, "decoded_in_R_OWS": round(c_ows, 5), "PASS": c_ows >= V2_CTL},
           "classes_missed_strong": {g: dict(c) | {"n": sum(c.values())} for g, c in tab.items()}, "ctl_classes": dict(ctab),
           "wsx_cycles": len(cycset), "n_rows": {"R_OWS": len(ows), "R_WSX": len(wsr)}}
    os.makedirs(OUT, exist_ok=True)
    json.dump(out, open(OUT + r"\b_classes.json", "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
