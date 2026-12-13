#!/usr/bin/env python3
"""STRONG-RESCUE: tables from rescue-rows.jsonl (spec 1155 sections 3 and 4). Numbers in, numbers out.

  python -I bit_profile_rescue_report.py
"""
import collections
import csv
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B          # noqa: E402
import bit_profile_f1 as F       # noqa: E402
import bit_profile_f1_sync as Y  # noqa: E402
import bit_profile_rescue as R   # noqa: E402

CYCLES = 2910


def main():
    recs = [json.loads(l) for l in open(os.path.join(B.OUT, "rescue-rows.jsonl"))]
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    tw = [r for r in recs if r["set"] == "TW"]
    nw = [r for r in recs if r["set"] == "NW"]
    g5 = [r for r in tw if saved[r["i"]]["group"] == "G5"]
    assert (len(tw), len(g5), len(nw)) == (1545, 724, R.N_NW)
    g34 = [r for r in tw if saved[r["i"]]["group"] in ("G3", "G4")]

    arms = {}
    for m in R.METRICS:
        for dec in R.DECODERS:
            for j, (s, p, lim) in enumerate(R.SUBSETS):
                if dec == "BP" and lim is not None:
                    continue                                                    # the gate applies to OSD only
                key = m + "|" + dec
                get = lambda r: r["arms"][key]["res"][j]
                att_nw = sum(get(r)[3] for r in nw)
                false_nw = sum(get(r)[0] == 3 for r in nw)
                arms["%s|%s|%s|%s|%s" % (m, dec, s, p, "-" if dec == "BP" else lim or "nolimit")] = {
                    "g5_true": sum(get(r)[0] == 1 for r in g5), "tw_true": sum(get(r)[0] == 1 for r in tw), "g34_true": sum(get(r)[0] == 1 for r in g34),
                    "g5_false": sum(get(r)[0] == 3 for r in g5), "g5_real_other": sum(get(r)[0] == 2 for r in g5),
                    "tw_false": sum(get(r)[0] == 3 for r in tw), "tw_real_other": sum(get(r)[0] == 2 for r in tw),
                    "nw_false": false_nw, "nw_real": sum(get(r)[0] == 2 for r in nw), "nw_attempts": att_nw,
                    "nw_false_per_attempt": false_nw / att_nw, "nw_upper_if_zero": 3 / att_nw if false_nw == 0 else None,
                    "g5_ne_gate_extra": sum(get(r)[0] == 0 for r in g5) and None}

    # live scale: failed candidates on the kept probe
    fail = collections.Counter()
    scores_fail = {"round0": [], "all": []}
    by_stamp = collections.defaultdict(list)
    with open(os.path.join(B.S.SC, "runs", "P-OWS-probe.tsv"), newline="") as fh:
        for q in csv.DictReader(fh, delimiter="\t"):
            if q["kind"] != "2" or q["acode"] in ("0", "1") or q["outcome"] in ("12", "13"):
                continue                                                        # tier A ran and failed
            sc = int(q["score"])
            scores_fail["all"].append(sc)
            if q["round"] == "0":
                scores_fail["round0"].append(sc)
            by_stamp[q["stamp"]].append((float(q["freq"]), float(q["time"]), sc))

    # per G5 row: class (symbol null), first sync block missing, candidate sync score
    rows, _ = B.load_population()
    rows.sort(key=lambda r: r["stamp"])
    th = json.load(open(os.path.join(B.OUT, "summary-v2.json")))["thresholds"]
    cut = json.load(open(os.path.join(B.OUT, "f1-sync-summary.json")))["cut_dB"][0]
    info, last, wf = {}, None, None
    for r in rows:
        s = saved[r["i"]]
        if r["set"] != "TW" or s["group"] != "G5":
            continue
        if r["stamp"] != last:
            last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
        f, t = r["f"] + s["df"] * B.STEP_HZ, r["t"] + s["dt"] * B.STEP_S
        e, k, wrong = B.errors(B.extract(wf, f, t), [np.array(c, dtype=bool) for c in r["cws"]])
        per = wrong.reshape(B.DATA_SYMS, 3).sum(axis=1)
        cls = B.classify_row(dict(s, Bnull95=F.symbol_null_p95(per, e, B.SEED_BNULL + r["i"]) if e >= B.MIN_E_PROFILE else None), th)
        own, _f = Y.blocks_db(wf, f, t)
        have = [v for v in own if v is not None]
        sc = [c for ff, tt, c in by_stamp.get(r["stamp"], []) if abs(ff - r["f"]) < 0.02 and abs(tt - r["t"]) < 0.002]
        info[r["i"]] = {"cls": cls, "first_missing": own[0] is None or max(have) - own[0] > cut, "score": max(sc) if sc else None, "snr": r["snr"]}
    scores = sorted(v["score"] for v in info.values() if v["score"] is not None)
    p10 = scores[int(0.10 * (len(scores) - 1))]
    live = {name: {"all_failed": len(v), "strong_only": sum(1 for x in v if x >= p10)} for name, v in scores_fail.items()}

    ver = json.load(open(os.path.join(B.OUT, "rescue-verify.json")))
    us = {k: v["median"] for k, v in ver["us_per_attempt_noise"].items()}
    best = sorted((k for k in arms if k.split("|")[4] in ("24", "-")), key=lambda k: (-arms[k]["g5_true"], arms[k]["nw_false_per_attempt"], arms[k]["nw_attempts"]))[:3]
    scale = {}
    for k in best:
        a = arms[k]
        per_cand = a["nw_attempts"] / R.N_NW
        cpu_us = us["BP (DLL)"] + (us["desk OSD, orders 1 and 2 (numpy)"] if k.split("|")[1] != "BP" else 0)
        scale[k] = {"attempts_per_failed_candidate": round(per_cand, 1)}
        for rnd, v in live.items():
            for which, n in v.items():
                att = n * per_cand
                scale[k][rnd + " " + which] = {"attempts_per_night": int(att), "expected_false_per_night": round(a["nw_false_per_attempt"] * att, 1),
                                               "upper_if_zero_false": None if a["nw_false"] else round(3 / a["nw_attempts"] * att, 1),
                                               "cpu_s_per_cycle_desk_code": round(cpu_us * 1e-6 * att / CYCLES, 2)}

    # the best arm, broken down
    bk = best[0].split("|")
    j = R.SUBSETS.index((bk[2], bk[3], None if bk[4] == "-" else int(bk[4])))
    if bk[1] == "BP":
        j = R.SUBSETS.index((bk[2], bk[3], None))
    hit = lambda r: r["arms"][bk[0] + "|" + bk[1]]["res"][j][0] == 1
    br = {}
    for name, fn in (("snr", lambda v: "-10..-5" if v["snr"] <= -5 else "-5..0" if v["snr"] <= 0 else "0..5" if v["snr"] <= 5 else ">5"),
                     ("class", lambda v: v["cls"]), ("first_block_missing", lambda v: str(v["first_missing"]))):
        t = collections.defaultdict(lambda: [0, 0])
        for r in g5:
            c = t[fn(info[r["i"]])]
            c[1] += 1
            c[0] += hit(r)
        br[name] = {k: {"true": v[0], "n": v[1]} for k, v in sorted(t.items())}
    for a in arms.values():
        a.pop("g5_ne_gate_extra")
    nh = collections.defaultdict(list)
    for m in R.METRICS:
        for dec in ("OSD1", "OSD2"):
            jj = R.SUBSETS.index(("b2", "81", None))
            for r in g5:
                c = r["arms"][m + "|" + dec]["res"][jj]
                if c[0] == 1 and c[1] >= 0:
                    nh[m + "|" + dec].append((c[1], c[2]))
    out = {"arms": arms, "live": {"sync_p10_of_G5_targets": p10, "failed_candidates": live, "best_three_at_24": scale}, "best_arm": best[0], "best_arm_breakdown": br,
           "nhard_of_true_osd_accepts_b2_81_nolimit": {k: {"n": len(v), "median_gate": B.pct([x[0] for x in v], .5), "p95_gate": B.pct([x[0] for x in v], .95),
                                                            "median_non_erased": B.pct([x[1] for x in v], .5)} for k, v in nh.items() if v}}
    json.dump(out, open(os.path.join(B.OUT, "rescue-summary.json"), "w"), indent=1)
    print("%-28s %7s %7s %6s %8s %10s %9s" % ("arm (metric|dec|start|pos|nhard)", "G5 true", "TW true", "TW fls", "NW false", "NW attempts", "per 1e6"))
    for k, a in arms.items():
        print("%-28s %7d %7d %6d %8d %10d %9.1f" % (k, a["g5_true"], a["tw_true"], a["tw_false"], a["nw_false"], a["nw_attempts"], 1e6 * a["nw_false_per_attempt"]))
    print(json.dumps({k: out[k] for k in ("live", "best_arm", "best_arm_breakdown", "nhard_of_true_osd_accepts_b2_81_nolimit")}, indent=1))


if __name__ == "__main__":
    main()
