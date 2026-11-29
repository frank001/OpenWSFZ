#!/usr/bin/env python3
"""K2-LLR-LAB stage 5 (spec 6b) report: controls C5-C8 first, then S50 / I90, the M1-M3 distributions, the WEAK / INTERFERED / NEITHER classes, ORES+ rescue (Table A format) and the repeat rate.
Aggregates only (HK-037).   python -I k2_llr_lab5_report.py [TAG]   reads OUT\\{TAG}_rows.json, checks5.json, stage5_repeat.json, stage2_rows.json (ORES reference), full_l1_rows.json (S50)."""
from __future__ import annotations

import json
import math
import os
import statistics
import sys
from collections import Counter, defaultdict

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import k2_llr_lab5 as K  # noqa: E402

M, L = K.M, K.L
OUT = K.OUT
TEXT, NEIGH, FALSE, UNKNOWN = M.TEXT, M.NEIGH, M.FALSE, M.UNKNOWN
BANDS = [b[0] for b in K.BANDS]
CONDS = ("ORIG", "ORES", "ORES+")


def q3(v):
    v = sorted(x for x in v if x is not None and not (isinstance(x, float) and math.isnan(x)))
    if not v:
        return None
    g = lambda p: round(v[int(p * (len(v) - 1))], 2)
    return {"n": len(v), "p10": g(.1), "median": g(.5), "p90": g(.9)}


def logistic_s50(xs, ys):
    """Newton fit of P(y=1) = 1/(1+exp(-(b0 + b1 x))). -> (S50 or None, b1)."""
    x = np.array(xs, float)
    y = np.array(ys, float)
    A = np.stack([np.ones_like(x), x], axis=1)
    b = np.zeros(2)
    for _ in range(100):
        p = 1 / (1 + np.exp(-(A @ b)))
        W = p * (1 - p) + 1e-9
        g = A.T @ (y - p) - 1e-6 * b
        H = (A.T * W) @ A + 1e-6 * np.eye(2)
        step = np.linalg.solve(H, g)
        b += step
        if np.abs(step).max() < 1e-9:
            break
    return (float(-b[0] / b[1]) if abs(b[1]) > 1e-9 else None), float(b[1])


def main(tag="stage5"):
    D = json.load(open(os.path.join(OUT, "%s_rows.json" % tag)))
    rows, meta = D["rows"], D["meta"]
    chk = json.load(open(os.path.join(OUT, "checks5.json")))
    rep = {"tag": tag, "wall_s": D["wall_s"], "meta": meta, "checks": {}}
    by = defaultdict(list)
    for r in rows:
        by[r["kind"]].append(r)
    rep["n"] = {k: len(v) for k, v in by.items()}

    # ---- controls
    C = rep["checks"]
    C["C5"] = chk["C5"]
    C["C6"] = chk["C6"]
    nothing = [r for r in rows if r["c7_nothing_extra"]]
    C["C7"] = {"n_targets_nothing_extra": len(nothing), "n_bit_identical": sum(1 for r in nothing if r["c7_equal"]), "pass": all(r["c7_equal"] for r in nothing)}
    dec = [r for r in by["DEC"] if "m|ORES+" in r and r["m|ORES+"]["snr_raw"] is not None]
    const = {}
    for name in L.EXPECT_K2:
        v = [r for r in dec if r["slice"] == name]
        const[name] = {"n": len(v), "const_dB": statistics.median(r["m|ORES+"]["snr_raw"] for r in v) - statistics.median(r["snr"] for r in v),
                       "const_local_dB": statistics.median(r["m|ORES+"]["snr_raw_loc"] for r in v if r["m|ORES+"]["snr_raw_loc"] is not None) - statistics.median(r["snr"] for r in v)}
    cs = [c["const_dB"] for c in const.values()]
    C["C8"] = {"const_by_slice": const, "range_dB": max(cs) - min(cs), "pass": (max(cs) - min(cs)) <= K.C8_TOL_DB}
    rep["controls_ok"] = {"C5": C["C5"]["pass"], "C6": C["C6"]["pass"], "C7": C["C7"]["pass"], "C8": C["C8"]["pass"]}

    def calib(r, cond, loc=False):
        m = r.get("m|" + cond)
        if not m:
            return None
        v = m["snr_raw_loc" if loc else "snr_raw"]
        return None if v is None else v - const[r["slice"]]["const_local_dB" if loc else "const_dB"]

    # ---- S50 from the stage-1 DEC rows (ORIG L1 text rescue; HK-038: today's population and build)
    l1 = json.load(open(os.path.join(OUT, "full_l1_rows.json")))
    d1 = [r for r in l1 if r["kind"] == "DEC" and not r["fault"] and "any_text" in r and r.get("r_snr") is not None]
    xs, ys = [r["r_snr"] for r in d1], [r["any_text"] for r in d1]
    s50_fit, b1 = logistic_s50(xs, ys)
    lowest = min(xs)
    band_share = {b: (lambda v: sum(v) / len(v) if v else None)([y for a, y in zip(xs, ys) if K.band_of(a) == b]) for b in BANDS}
    if all(v is None or v >= 0.5 for v in band_share.values()) or s50_fit is None or b1 <= 0 or s50_fit < lowest:
        s50, s50_note = float(lowest), "DEC's L1 rescue never falls below 50 %% in any SNR band: S50 is below the lowest DEC SNR (%d); WEAK uses that lowest SNR (conservative, as the spec says)" % lowest
    else:
        s50, s50_note = s50_fit, "logistic fit"
    rep["S50"] = {"value_dB": s50, "note": s50_note, "fit_S50": s50_fit, "slope_per_dB": b1, "n_DEC": len(d1), "rescue_share": sum(ys) / len(ys), "lowest_snr": lowest,
                  "rescue_share_by_band": {b: (lambda v: {"n": len(v), "share": round(sum(x[1] for x in v) / max(1, len(v)), 3)})([(a, y) for a, y in zip(xs, ys) if K.band_of(a) == b]) for b in BANDS}}

    # ---- extras (ORES+)
    rep["extras"] = {}
    for k, v in by.items():
        ne = Counter(min(r["n_extra"], 5) for r in v)
        rep["extras"][k] = {"n": len(v), "dist(0..5+)": [ne.get(i, 0) for i in range(6)], "share_ge1": round(sum(1 for r in v if r["n_extra"] >= 1) / len(v), 3), "unpackable_lean_total": sum(r["n_extra_unpackable"] for r in v)}
    k2ge = [r for r in by["K2"] if r["snr"] >= -10]
    rep["extras"]["K2_ge-10"] = {"n": len(k2ge), "share_ge1": round(sum(1 for r in k2ge if r["n_extra"] >= 1) / max(1, len(k2ge)), 3)}

    # ---- complete removal flag (every WSJT-X neighbour within +-60 Hz was packable)
    for r in rows:
        r["complete"] = r["ores_fits"] == r["ores_neigh_total"]
    rep["incomplete_share"] = {k: round(sum(1 for r in v if not r["complete"]) / len(v), 3) for k, v in by.items()}

    # ---- M1 / M2 / M3 distributions
    I90 = {}
    for b in BANDS:
        v = [r["m|ORES+"]["IS"] for r in by["DEC"] if "m|ORES+" in r and r["m|ORES+"]["IS"] is not None and K.band_of(r["snr"]) == b]
        I90[b] = round(sorted(v)[int(.9 * (len(v) - 1))], 2) if v else None
    rep["I90_DEC_ORES+"] = I90
    dist = {}
    for kind in ("K2", "ISO", "DEC"):
        for cond in CONDS:
            for b in BANDS:
                for scope in ("complete", "all"):
                    sel = [r for r in by[kind] if "m|" + cond in r and K.band_of(r["snr"]) == b and (scope == "all" or r["complete"])]
                    if not sel:
                        continue
                    key = "%s|%s|%s|%s" % (kind, cond, b, scope)
                    dist[key] = {"n": len(sel),
                                 "snr_meas": q3([calib(r, cond) for r in sel]),
                                 "dlabel": q3([None if calib(r, cond) is None else calib(r, cond) - r["snr"] for r in sel]),
                                 "dlabel_local": q3([None if calib(r, cond, True) is None else calib(r, cond, True) - r["snr"] for r in sel]),
                                 "IS": q3([r["m|" + cond]["IS"] for r in sel]),
                                 "IS_local": q3([r["m|" + cond]["IS_loc"] for r in sel]),
                                 "gt": q3([r["m|" + cond]["gt"] for r in sel]),
                                 "gt_thirds": [q3([r["m|" + cond]["gt3"][i] for r in sel]) for i in range(3)]}
    rep["distributions"] = dist
    ps = {}
    for name in L.EXPECT_K2:
        for kind in ("K2", "DEC"):
            for b in BANDS:
                sel = [r for r in by[kind] if r["slice"] == name and "m|ORES+" in r and K.band_of(r["snr"]) == b and r["complete"]]
                ps["%s|%s|%s" % (name, kind, b)] = {"dlabel": q3([None if calib(r, "ORES+") is None else calib(r, "ORES+") - r["snr"] for r in sel]), "IS": q3([r["m|ORES+"]["IS"] for r in sel])}
    rep["per_slice_ORES+"] = ps

    # ---- classes on ORES+
    def classify(r):
        m = r.get("m|ORES+")
        if not m:
            return "NO_TONES"                                  # T's text is unpackable: no true tones, nothing to measure
        sm = calib(r, "ORES+")
        if sm is None or sm < s50:                              # S - F <= 0 on average: SNR_meas is -inf, below any S50
            return "WEAK"
        b = K.band_of(r["snr"])
        if I90[b] is not None and (m["IS"] is not None and m["IS"] > I90[b]):
            return "INTERFERED"
        return "NEITHER"
    cls = {}
    for kind in ("K2", "ISO", "DEC"):
        for b in BANDS:
            for scope in ("complete", "all"):
                sel = [r for r in by[kind] if K.band_of(r["snr"]) == b and (scope == "all" or r["complete"])]
                if not sel:
                    continue
                c = Counter(classify(r) for r in sel)
                nd = sum(c[x] for x in ("WEAK", "INTERFERED", "NEITHER"))
                n_sig0 = sum(1 for r in sel if r.get("m|ORES+") and calib(r, "ORES+") is None)
                cls["%s|%s|%s" % (kind, b, scope)] = {"n": len(sel), "no_tones": c["NO_TONES"], "of_which_WEAK_by_S_le_F": n_sig0, **{x: c[x] for x in ("WEAK", "INTERFERED", "NEITHER")},
                                                      **{x + "_share": round(c[x] / nd, 3) if nd else None for x in ("WEAK", "INTERFERED", "NEITHER")}}
    rep["classes"] = cls

    # ---- rescue on ORES+ against ORES (stage 2 reference), Table A format
    drawn, info = M.population()
    order5 = [(k, r) for name in L.EXPECT_K2 for k in ("K2", "ISO", "DEC", "NOISE") for r in drawn[k] if r["slice"] == name]
    order2 = [(k, r) for k in ("K2", "ISO", "DEC", "NOISE") for name in L.EXPECT_K2 for r in drawn[k] if r["slice"] == name]
    assert len(order5) == len(rows)
    ref = {}
    s2 = json.load(open(os.path.join(OUT, "stage2_rows.json")))
    assert len(s2) == len(order2)
    for (k, r), row2 in zip(order2, s2):
        assert row2["kind"] == k and row2["stamp"] == r["stamp"], "stage 2 row order"
        ref[id(r)] = row2
    for (k, r), row5 in zip(order5, rows):
        assert row5["kind"] == k and row5["stamp"] == r["stamp"], "stage 5 row order"
        row5["_ref"] = ref[id(r)]
    fams = ("L1", "L3c_V3", "L3c_sets", "L3c_all")

    def classes_of(row, cond, fam):
        """-> (bp_mask, osd_mask) or None. L1 carries one class (BP walk)."""
        v = row.get(cond + "|" + fam)
        if v is None:
            return None
        if fam == "L1":
            c = v.get("cls", 0) if v.get("any_crc") else 0
            return c, c
        return v["bp"], v["osd"]

    def ores_plus(row, fam):
        x = classes_of(row, "ORES+", fam)
        return x if x is not None else classes_of(row["_ref"], "ORES", fam)         # no extra removed AND bit-identical audio => ORES+ == ORES; rows 'skipped' never occur (all are run)

    tab = {}
    for scope_name, pred in (("ge-10_complete", lambda r: r.get("snr") is not None and r["snr"] >= -10 and r["complete"]), ("ge-10_all", lambda r: r.get("snr") is not None and r["snr"] >= -10),
                             ("all_bands_complete", lambda r: r["complete"]), ("all", lambda r: True)):
        for cond in ("ORES", "ORES+"):
            for fam in fams:
                for kind in ("K2", "ISO", "DEC"):
                    sel = [r for r in by[kind] if pred(r) and r["has_truth"]]
                    cells = {}
                    for ci, col in enumerate(("bp", "osd")):
                        masks = [(ores_plus(r, fam) if cond == "ORES+" else classes_of(r["_ref"], "ORES", fam)) for r in sel]
                        masks = [m[ci] for m in masks if m is not None]
                        cells[col] = {"n_truth": len(masks), "RESCUED": sum(1 for m in masks if m & TEXT), "NEIGHBOUR": sum(1 for m in masks if m & NEIGH), "FALSE_T": sum(1 for m in masks if m & FALSE)}
                    tab["%s|%s|%s|%s" % (scope_name, cond, fam, kind)] = cells
                nz = by["NOISE"]
                nzm = [(ores_plus(r, fam) if cond == "ORES+" else classes_of(r["_ref"], "ORES", fam)) for r in nz]
                nzm = [m for m in nzm if m is not None]
                tab["%s|%s|%s|NOISE" % ("all", cond, fam)] = {col: {"n": len(nzm), "FALSE_N": sum(1 for m in nzm if m[ci] & FALSE)} for ci, col in enumerate(("bp", "osd"))}
    rep["tableA_ORESplus_vs_ORES"] = tab
    k2o = tab["ge-10_complete|ORES|L1|K2"]["bp"]["RESCUED"]
    k2p = tab["ge-10_complete|ORES+|L1|K2"]["bp"]["RESCUED"]
    rep["KL9_inputs"] = {"K2_ge-10_complete_L1_bp_ORES": k2o, "ORES+": k2p, "ratio": (k2p / k2o) if k2o else None, "n_truth": tab["ge-10_complete|ORES|L1|K2"]["bp"]["n_truth"]}
    # unsat
    rep["unsat_ORES+"] = {}
    for kind in ("K2", "ISO", "DEC", "NOISE"):
        v = [r["ORES+|L1"] for r in by[kind] if "ORES+|L1" in r]
        rep["unsat_ORES+"][kind] = {"v3": q3([x["v3_unsat"] for x in v if x["v3_unsat"] is not None]), "best5": q3([x["best5_unsat"] for x in v if x["best5_unsat"] is not None])}

    # ---- repeat rate
    rp = os.path.join(OUT, "stage5_repeat.json")
    if os.path.exists(rp):
        R = json.load(open(rp))
        out = {}
        for kind in ("K2", "ISO", "DEC"):
            for b in BANDS:
                v = [r for r in R if r["kind"] == kind and K.band_of(r["snr"]) == b]
                if not v:
                    continue
                s = [r for r in v if r["std"]]
                rr = [r for r in s if r["repeat"]]
                iso = [r["d_rep"] for r in rr if r["rep_crowded"] is False]
                crd = [r["d_rep"] for r in rr if r["rep_crowded"] is True]
                out["%s|%s" % (kind, b)] = {"n": len(v), "excluded_nonstandard": len(v) - len(s), "n_std": len(s), "repeat_rate": round(len(rr) / len(s), 3) if s else None,
                                            "d_rep_vs_isolated_repeat": q3(iso), "d_rep_vs_crowded_repeat": q3(crd)}
        rep["repeat"] = out
    json.dump(rep, open(os.path.join(OUT, "%s_report.json" % tag), "w"), indent=1)
    return rep


if __name__ == "__main__":
    r = main(sys.argv[1] if len(sys.argv) > 1 else "stage5")
    print(json.dumps({k: r[k] for k in ("controls_ok", "S50", "I90_DEC_ORES+", "extras", "KL9_inputs")}, indent=1))
