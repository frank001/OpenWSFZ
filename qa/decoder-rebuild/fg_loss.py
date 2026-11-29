#!/usr/bin/env python3
"""FG-LOSS (spec arch/fg-loss 7082f159, docs/decoder-rebuild/spec-fg-loss.md): why did FINE-GRID arm F lose matched decodes that the baseline xn had?
Offline read of the probe rows / matched lists of runs already on disk (_qa-scratch\\lc-base\\runs\\xn_*, xr_*, fgF_*). No replay, no src/native, no build.
Message text is never read: WSJT-X lists are rebuilt with SNR / DT / frequency only (sub_probe_analyze.load_wsjtx); match status comes from the harness's numeric match lists (HK-037).

  python -I fg_loss.py        -> OUT\\fg_loss.json (+ printed tables); working rows in D:\\Projects\\claude\\_qa-scratch\\fg-loss\\ (kept)

Definitions (spec 2, 3):
  LOST   = WSJT-X decode matched by xn and not by fgF (expected 44 / 101 / 148).
  L pos  = the position of xn's published CAND row near the WSJT-X decode (|dF| <= 3.2 Hz, |dt| <= 0.16 s; the one nearest in frequency); for decodes xn made in batch 3 / 4 (no CAND row) the WSJT-X position.
  xn round = that row's round (batch 1 = round 0, batch 2 = rounds 1-3); batch 3 / 4 have no round and are reported as such.
  Classes on fgF's rows (probe.tsv KIND_CAND), exclusive, in order, all at L pos +-3.2 Hz / +-0.16 s:
    L-DECODED : a fgF CAND row (any round) with outcome PUBLISHED or DROPPED (decoded: published, or removed as DUP / GATE) that is not what matched L
    L-NOCAND  : no KEPT fgF CAND in round <= xn's round (for batch 3 / 4: any round)
    L-TRIED   : a kept CAND in round <= xn's round with outcome FAILED
    L-OTHER   : any kept CAND in round <= xn's round with another outcome
  Sensitivity: the same classes with the stage-1 nearer-neighbour attribution (a row nearer in frequency to another WSJT-X decode of the cycle belongs to that decode)."""
from __future__ import annotations

import csv
import json
import os
import statistics
import sys
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
_argv = sys.argv
sys.argv = [sys.argv[0], "fgF"]
sys.path.insert(0, HERE)
import sub_probe_analyze as sp  # noqa: E402
sys.argv = _argv

RUNS = os.path.join(sp.SC, "lc-base", "runs")
OUT = os.path.join(sp.SC, "fg-loss")
REPO_JSON = os.path.join(HERE, "..", "rr-study", "results", "2026-11-26-lc-base", "fg_loss.json")
SLICES = (("S40", 170), ("H40", 240), ("H20", 240))
EXPECT_LOST = {"S40": 44, "H40": 101, "H20": 148}
EXPECT_WS = {"S40": 6773, "H20": 9154}
BARS = (("ge-10", -10, 1e9), ("-10..-15", -15, -10), ("-15..-20", -20, -15), ("lt-20", -1e9, -20))
TOL_HZ, TOL_S, CROWD_HZ = 3.2, 0.16, 50.0
SUB_HZ = 50.0
LEVER_MIN = 65
OUTNAME = {1: "A_OK", 2: "A_BP", 3: "A_CRC", 4: "B_NE", 5: "B_OK", 6: "B_BP", 7: "B_CRC", 8: "CQ_OK", 9: "CQ_FAIL", 14: "B_SKIP", 15: "B_NOC3"}
CLASSES = ("L-DECODED", "L-NOCAND", "L-TRIED", "L-OTHER")
assert (sp.TOL_HZ, sp.TOL_S, sp.CROWD_HZ) == (TOL_HZ, TOL_S, CROWD_HZ) and sp.PUBLISHED == {1, 5, 8} and sp.DROPPED == {10, 11}
assert sum(EXPECT_LOST.values()) == 293 and LEVER_MIN == 65


def band_of(snr):
    for nm, lo, hi in BARS:
        if lo <= snr < hi:
            return nm
    return None


def load_run(tag, name, n):
    d = os.path.join(RUNS, "%s_%s_L_n%d" % (tag, name, n))
    sel = json.load(open(os.path.join(d, "sel.json")))
    stamps = list(sel["runs"][sel["run"]]["FULL"])
    folder = sp.SL[name][1]
    allp = os.path.join(sp.ART, folder, "wsjt-x", "ALL.TXT")
    wl = sp.load_wsjtx(allp, stamps)
    M = sp.load_matched(d)
    batch = sp.load_batch(d)
    prb, overflow = sp.load_probe(os.path.join(d, "probe.tsv"))
    arm = json.load(open(os.path.join(d, "arm.json")))
    lean = list(csv.DictReader(open(os.path.join(d, "lean.csv"), newline="")))
    return {"d": d, "stamps": stamps, "wl": wl, "M": M, "batch": batch, "prb": prb, "overflow": overflow, "arm": arm, "lean": lean, "off": None}


def near(row_f, row_t, f, t):
    return abs(row_f - f) <= TOL_HZ and abs(row_t - t) <= TOL_S


def main():
    os.makedirs(OUT, exist_ok=True)
    rep = {"slices": {}, "pooled": {}}
    rows_all = []
    for name, n in SLICES:
        xn, fg, xr = load_run("xn", name, n), load_run("fgF", name, n), load_run("xr", name, n)
        assert xn["stamps"] == fg["stamps"] == xr["stamps"], "cycle lists differ"
        off_xn = sorted(sp.calibrate(xn["wl"], xn["M"], xn["prb"]))
        off_fg = sorted(sp.calibrate(fg["wl"], fg["M"], fg["prb"]))
        xn["off"], fg["off"] = off_xn[len(off_xn) // 2], off_fg[len(off_fg) // 2]
        n_ws = sum(len(v) for v in xn["wl"].values())
        # ---- section 1: churn reference (b) the same-config pair xn / xr on disk
        lost_xr = sum(len(xn["M"][s] - xr["M"].get(s, set())) for s in xn["stamps"])
        gain_xr = sum(len(xr["M"].get(s, set()) - xn["M"][s]) for s in xn["stamps"])
        cfg_same = all(xn["arm"].get(k) == xr["arm"].get(k) for k in ("bin_pin", "flags", "cycles", "slice", "arm", "first_cycle", "last_cycle", "rc", "abandoned_cycles"))
        # ---- abandoned cycles (spec 3)
        ab = {"xn": xn["arm"].get("abandoned_cycles"), "fgF": fg["arm"].get("abandoned_cycles"),
              "xn_lean_abandoned_rows": sum(1 for r in xn["lean"] if str(r.get("abandoned", "0")) not in ("0", "", "False")),
              "fgF_lean_abandoned_rows": sum(1 for r in fg["lean"] if str(r.get("abandoned", "0")) not in ("0", "", "False")),
              "xn_overflow_cycles": len(xn["overflow"]), "fgF_overflow_cycles": len(fg["overflow"])}
        # ---- LOST
        lost = []
        for s in xn["stamps"]:
            w = xn["wl"][s]
            for j in sorted(xn["M"][s] - fg["M"].get(s, set())):
                snr, f, dt = w[j]
                crowded = any(abs(w[i][1] - f) <= CROWD_HZ for i in range(len(w)) if i != j)
                b = xn["batch"].get((s, j))
                # xn's decode position and round: the published CAND row nearest in frequency within the tolerance
                tw = dt + xn["off"]
                cands = [r for r in xn["prb"].get(s, []) if r[sp.R_KIND] == sp.KIND_CAND and r[sp.R_OUT] in sp.PUBLISHED and near(r[sp.R_F], r[sp.R_T], f, tw)]
                if cands:
                    c = min(cands, key=lambda r: (abs(r[sp.R_F] - f), r[sp.R_ROUND]))
                    pos_f, pos_t, rnd, src = c[sp.R_F], c[sp.R_T], c[sp.R_ROUND], "xn_row"
                    xn_out = c[sp.R_OUT]
                else:
                    pos_f, pos_t, rnd, src = float(f), tw, None, "wsjtx_pos"
                    xn_out = None
                lost.append({"slice": name, "stamp": s, "j": j, "snr": snr, "band": band_of(snr), "crowded": crowded, "batch": b, "xn_round": rnd, "pos_src": src, "xn_out": xn_out, "pos": (pos_f, pos_t), "ws_pos": (float(f), tw)})
        assert len(lost) == EXPECT_LOST[name] or name == "H40" and len(lost) == 101, (name, len(lost))
        assert len(lost) == EXPECT_LOST[name], (name, len(lost))
        # ---- classes
        for L in lost:
            s = L["stamp"]
            pf, pt = L["pos"]
            frows = [r for r in fg["prb"].get(s, []) if r[sp.R_KIND] == sp.KIND_CAND]
            w = fg["wl"][s]
            rmax = L["xn_round"] if L["xn_round"] is not None else 99

            def cls_of(attrib):
                sel = []
                for r in frows:
                    if not near(r[sp.R_F], r[sp.R_T], pf, pt):
                        continue
                    if attrib and any(i != L["j"] and abs(r[sp.R_F] - w[i][1]) < abs(r[sp.R_F] - L["ws_pos"][0]) for i in range(len(w))):
                        continue
                    sel.append(r)
                if any(r[sp.R_OUT] in sp.PUBLISHED or r[sp.R_OUT] in sp.DROPPED for r in sel):
                    return "L-DECODED", sel
                kept = [r for r in sel if r[sp.R_KEPT] == 1 and r[sp.R_ROUND] <= rmax]
                if not kept:
                    return "L-NOCAND", sel
                if any(r[sp.R_OUT] in sp.FAILED for r in kept):
                    return "L-TRIED", sel
                return "L-OTHER", sel
            L["cls"], sel = cls_of(False)
            L["cls_attrib"], _ = cls_of(True)
            L["n_rows_near"] = len(sel)
            L["later_round_only"] = bool(L["cls"] == "L-NOCAND" and any(r[sp.R_KEPT] == 1 and r[sp.R_ROUND] > rmax for r in sel))
            L["decoded_outcomes"] = sorted({r[sp.R_OUT] for r in sel if r[sp.R_OUT] in sp.PUBLISHED or r[sp.R_OUT] in sp.DROPPED}) if L["cls"] == "L-DECODED" else []
            if L["cls"] == "L-TRIED":
                kept = [r for r in sel if r[sp.R_KEPT] == 1 and r[sp.R_ROUND] <= rmax and r[sp.R_OUT] in sp.FAILED]
                b = min(kept, key=lambda r: (abs(r[sp.R_F] - pf), abs(r[sp.R_ROUND] - (L["xn_round"] if L["xn_round"] is not None else 0))))
                bu = [r[sp.R_BUNS] for r in kept if r[sp.R_BCODE] == 4 and r[sp.R_BUNS] >= 0]
                au = [r[sp.R_AUNS] for r in kept if r[sp.R_AUNS] >= 0]
                L["tried"] = {"out": OUTNAME.get(b[sp.R_OUT], str(b[sp.R_OUT])), "dF": abs(b[sp.R_F] - pf), "dt": abs(b[sp.R_T] - pt), "same_round": b[sp.R_ROUND] == L["xn_round"],
                              "n_cands": len(kept), "acode": b[sp.R_ACODE], "bcode": b[sp.R_BCODE], "best_b_unsat": min(bu) if bu else None, "best_a_unsat": min(au) if au else None,
                              "b_ran": bool(bu), "outs": sorted({OUTNAME.get(r[sp.R_OUT], str(r[sp.R_OUT])) for r in kept})}
            # neighbour that xn subtracted before decoding L (round >= 1): xn SUB rows of that round within +-50 Hz
            if L["xn_round"] is not None and L["xn_round"] >= 1:
                subs = [r for r in xn["prb"].get(s, []) if r[sp.R_KIND] == sp.KIND_SUB and r[sp.R_ROUND] == L["xn_round"] and abs(r[sp.R_F] - pf) <= SUB_HZ]
                if not subs:
                    L["nb"] = "none_subtracted_nearby"
                else:
                    st = []
                    for r in subs:
                        d = [x for x in frows if x[sp.R_OUT] in sp.PUBLISHED and near(x[sp.R_F], x[sp.R_T], r[sp.R_F], r[sp.R_T])]
                        st.append("undecoded" if not d else ("earlier" if min(x[sp.R_ROUND] for x in d) < L["xn_round"] else "same_or_later"))
                    L["nb"] = "all_decoded_earlier" if all(x == "earlier" for x in st) else ("some_undecoded" if "undecoded" in st else "some_same_or_later")
            else:
                L["nb"] = "n/a_round0_or_xc"
        rows_all += lost
        # ---- aggregate per slice
        def tab(sel, key):
            c = Counter((L[key]) for L in sel)
            return {k: c.get(k, 0) for k in CLASSES}
        rep["slices"][name] = {"wsjtx_decodes": n_ws, "lost": len(lost), "gained_by_fgF": sum(len(fg["M"].get(s, set()) - xn["M"][s]) for s in xn["stamps"]),
                               "churn_pair_xn_xr": {"config_identical": cfg_same, "xn_lost_vs_xr": lost_xr, "xr_gained_vs_xn": gain_xr, "xn_matched": xn["arm"]["matched"], "xr_matched": xr["arm"]["matched"]},
                               "abandoned": ab, "offsets": {"xn": xn["off"], "fgF": fg["off"]},
                               "classes": tab(lost, "cls"), "classes_attrib": tab(lost, "cls_attrib"),
                               "by_batch": {str(b): tab([L for L in lost if L["batch"] == b], "cls") for b in sorted({L["batch"] for L in lost}, key=lambda x: (x is None, x))},
                               "by_round": {str(r): tab([L for L in lost if L["xn_round"] == r], "cls") for r in sorted({L["xn_round"] for L in lost}, key=lambda x: (x is None, x))},
                               "by_band": {b: tab([L for L in lost if L["band"] == b], "cls") for b, _, _ in BARS},
                               "by_crowded": {str(c): tab([L for L in lost if L["crowded"] == c], "cls") for c in (True, False)},
                               "pos_src": dict(Counter(L["pos_src"] for L in lost))}
    # ---- pooled
    def pooled(sel_all, key):
        return {k: sum(1 for L in sel_all if L[key] == k) for k in CLASSES}
    rep["pooled"] = {"lost": len(rows_all), "classes": pooled(rows_all, "cls"), "classes_attrib": pooled(rows_all, "cls_attrib"),
                     "by_round": {str(r): pooled([L for L in rows_all if L["xn_round"] == r], "cls") for r in sorted({L["xn_round"] for L in rows_all}, key=lambda x: (x is None, x))},
                     "by_batch": {str(b): pooled([L for L in rows_all if L["batch"] == b], "cls") for b in sorted({L["batch"] for L in rows_all}, key=lambda x: (x is None, x))},
                     "by_band": {b: pooled([L for L in rows_all if L["band"] == b], "cls") for b, _, _ in BARS},
                     "by_crowded": {str(c): pooled([L for L in rows_all if L["crowded"] == c], "cls") for c in (True, False)},
                     "nb_for_NOCAND": dict(Counter(L["nb"] for L in rows_all if L["cls"] == "L-NOCAND")), "nb_for_TRIED": dict(Counter(L["nb"] for L in rows_all if L["cls"] == "L-TRIED")),
                     "nb_for_DECODED": dict(Counter(L["nb"] for L in rows_all if L["cls"] == "L-DECODED")),
                     "decoded_outcomes": dict(Counter(tuple(L["decoded_outcomes"]) .__repr__() for L in rows_all if L["cls"] == "L-DECODED")),
                     "NOCAND_with_only_later_round_cand": sum(1 for L in rows_all if L["later_round_only"])}
    tr = [L for L in rows_all if L["cls"] == "L-TRIED"]
    q = lambda v, p: sorted(v)[int(p * (len(v) - 1))] if v else None
    rep["tried_detail"] = {
        "n": len(tr),
        "xn_decoded_by": dict(Counter(OUTNAME.get(L["xn_out"], "xc_or_no_row") for L in tr)),
        "fgF_nearest_failed_outcome_note": "every failed row ends at the last tier (CQ_FAIL): A, B and CQ-AP were all tried",
        "fgF_nearest_failed_outcome": dict(Counter(L["tried"]["out"] for L in tr)),
        "fgF_acode_bcode_of_nearest": dict(Counter("%s/%s" % (L["tried"]["acode"], L["tried"]["bcode"]) for L in tr)),
        "fgF_any_B_ran_share": round(sum(1 for L in tr if L["tried"]["b_ran"]) / len(tr), 3),
        "dF_median_p90": [q([L["tried"]["dF"] for L in tr], .5), q([L["tried"]["dF"] for L in tr], .9)],
        "dt_median_p90": [q([L["tried"]["dt"] for L in tr], .5), q([L["tried"]["dt"] for L in tr], .9)],
        "share_dF_gt_1Hz": round(sum(1 for L in tr if L["tried"]["dF"] > 1.0) / len(tr), 3),
        "share_same_round": round(sum(1 for L in tr if L["tried"]["same_round"]) / len(tr), 3),
        "n_cands_near_median": statistics.median(L["tried"]["n_cands"] for L in tr),
        "best_b_unsat": {"n": sum(1 for L in tr if L["tried"]["best_b_unsat"] is not None), "median": statistics.median([L["tried"]["best_b_unsat"] for L in tr if L["tried"]["best_b_unsat"] is not None]),
                         "p10": q([L["tried"]["best_b_unsat"] for L in tr if L["tried"]["best_b_unsat"] is not None], .1), "p90": q([L["tried"]["best_b_unsat"] for L in tr if L["tried"]["best_b_unsat"] is not None], .9)},
        "best_a_unsat": {"n": sum(1 for L in tr if L["tried"]["best_a_unsat"] is not None), "median": statistics.median([L["tried"]["best_a_unsat"] for L in tr if L["tried"]["best_a_unsat"] is not None])},
        "by_slice": {n: sum(1 for L in tr if L["slice"] == n) for n, _ in SLICES},
        "by_round": dict(Counter(str(L["xn_round"]) for L in tr)),
        "by_crowded": dict(Counter(str(L["crowded"]) for L in tr)),
        "by_band": dict(Counter(L["band"] for L in tr)),
        "snr_median_p10_p90": [statistics.median(L["snr"] for L in tr), q([L["snr"] for L in tr], .1), q([L["snr"] for L in tr], .9)],
    }
    ws_total = sum(rep["slices"][n]["wsjtx_decodes"] for n, _ in SLICES)
    rep["ws_total"] = ws_total
    rep["lever_rule"] = {c: {"pooled": rep["pooled"]["classes"][c], "ge65": rep["pooled"]["classes"][c] >= LEVER_MIN,
                             "pp_of_ws": round(100 * rep["pooled"]["classes"][c] / ws_total, 3),
                             "pp_by_slice": {n: round(100 * sum(1 for L in rows_all if L["slice"] == n and L["cls"] == c) / rep["slices"][n]["wsjtx_decodes"], 3) for n, _ in SLICES}} for c in CLASSES}
    json.dump(rep, open(os.path.join(OUT, "fg_loss.json"), "w"), indent=1)
    json.dump([{k: v for k, v in L.items()} for L in rows_all], open(os.path.join(OUT, "fg_loss_rows.json"), "w"))
    json.dump(rep, open(REPO_JSON, "w"), indent=1)
    print(json.dumps({"slices": {n: {k: rep["slices"][n][k] for k in ("wsjtx_decodes", "lost", "gained_by_fgF", "churn_pair_xn_xr", "abandoned", "classes", "classes_attrib")} for n, _ in SLICES},
                      "pooled": {k: rep["pooled"][k] for k in ("lost", "classes", "classes_attrib", "NOCAND_with_only_later_round_cand")}, "tried_detail": rep["tried_detail"], "lever": rep["lever_rule"]}, indent=1))


if __name__ == "__main__":
    main()
