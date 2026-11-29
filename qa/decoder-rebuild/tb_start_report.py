#!/usr/bin/env python3
"""TB-START report: checks C9-C11 and the false-decode reference first, then S1, S2, S3 and the reading rule. Aggregates only (HK-037)."""
from __future__ import annotations

import json
import os
import statistics
import sys
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import tb_start as T  # noqa: E402

M = T.M
TEXT, NEIGH, FALSE = M.TEXT, M.NEIGH, M.FALSE
OUT = T.OUT
ARMS = ("E0", "E1", "E2", "E3")


def q(v, p):
    v = sorted(x for x in v if x is not None)
    return round(v[int(p * (len(v) - 1))], 4) if v else None


def dist(v):
    v = [x for x in v if x is not None]
    return {"n": len(v), "p10": q(v, .1), "median": q(v, .5), "p90": q(v, .9)} if v else {"n": 0}


def cls(df_n, dt_n, df_s, dt_s, tooth):
    if abs(df_n - df_s) <= T.SAME_DF and abs(dt_n - dt_s) <= T.SAME_DT + 1e-9:
        return "SAME"
    d = abs(df_n - df_s)
    if tooth is not None:
        for k in (1, 2):
            if abs(d - k * tooth) <= T.TOOTH_TOL:
                return "TOOTH"
    return "FAR"


def main(tag=""):
    D = json.load(open(os.path.join(OUT, "tb_start_rows%s.json" % tag)))
    rows = D["rows"]
    by = defaultdict(list)
    for r in rows:
        by[r["kind"]].append(r)
    rep = {"wall_s": D["wall_s"], "n": {k: len(v) for k, v in by.items()}}

    def st(r, lab):
        s = r["starts"][lab]
        return s if not s["native"].get("fault") else None
    # ------------------------------------------------------------------ checks
    dec = [st(r, "P") for r in by["DEC"] if st(r, "P")]
    tooth_vals = [s["tooth_local"] for s in dec if s["tooth_local"] is not None]
    tooth_med = statistics.median(tooth_vals) if tooth_vals else None
    c9_ok = tooth_med is not None and abs(tooth_med - T.TOOTH_THEORY_HZ) <= T.C9_TOL * T.TOOTH_THEORY_HZ
    rep["C9"] = {"theory_Hz": round(T.TOOTH_THEORY_HZ, 4), "DEC_median_spacing_Hz": round(tooth_med, 4) if tooth_med else None, "DEC_n_with_lobe": len(tooth_vals), "DEC_n": len(dec), "dist": dist(tooth_vals),
                 "within_10pct": bool(c9_ok), "pass": bool(c9_ok)}
    same_arg = [(s["py_native_argmax"][0] == s["native"]["est"][0] and abs(s["py_native_argmax"][1] - s["native"]["est"][1]) < 1e-9) for s in dec]
    rep["C10"] = {"DEC_equal": sum(same_arg), "DEC_n": len(same_arg), "share": round(sum(same_arg) / len(same_arg), 4), "pass": sum(same_arg) / len(same_arg) >= T.C10_MIN}
    # C11: E0 against native V3-only outcome
    def resc(s, which):
        return bool((s["arms"]["E0"]["mask"] if which == "E0" else s["native"]["v3"]) & TEXT)
    c11 = {}
    for lab in ("X", "F"):
        v = [st(r, lab) for r in by["P46"] if st(r, lab)]
        a, b = sum(1 for s in v if resc(s, "E0")), sum(1 for s in v if resc(s, "nat"))
        c11["P46_" + lab] = {"E0": a, "native_V3": b, "native_tier_B_all_sets": sum(1 for s in v if s["native"]["all"] & TEXT), "diff": abs(a - b), "pass": abs(a - b) <= T.C11_P46,
                             "per_target_disagree": sum(1 for s in v if resc(s, "E0") != resc(s, "nat"))}
    a, b = sum(1 for s in dec if resc(s, "E0")), sum(1 for s in dec if resc(s, "nat"))
    c11["DEC"] = {"E0": a, "native_V3": b, "diff": abs(a - b), "diff_share_of_500": round(abs(a - b) / max(1, len(dec)), 4), "pass": abs(a - b) <= T.C11_DEC * len(dec), "per_target_disagree": sum(1 for s in dec if resc(s, "E0") != resc(s, "nat"))}
    rep["C11"] = c11
    # false-decode reference BEFORE any bar
    ref = {}
    for lab in ("X", "F"):
        v = [st(r, lab) for r in by["P46"] if st(r, lab)]
        ref["P46_" + lab] = {arm: {"FALSE_T": sum(1 for s in v if s["arms"][arm]["mask"] & FALSE), "NEIGHBOUR": sum(1 for s in v if s["arms"][arm]["mask"] & NEIGH)} for arm in ARMS}
        ref["P46_" + lab]["native_tierB_all"] = {"FALSE_T": sum(1 for s in v if s["native"]["all"] & FALSE), "NEIGHBOUR": sum(1 for s in v if s["native"]["all"] & NEIGH)}
        ref["P46_" + lab]["native_V3"] = {"FALSE_T": sum(1 for s in v if s["native"]["v3"] & FALSE), "NEIGHBOUR": sum(1 for s in v if s["native"]["v3"] & NEIGH)}
    nz = [st(r, "P") for r in by["NOISE"] if st(r, "P")]
    ref["NOISE"] = {"n": len(nz), **{arm: sum(1 for s in nz if s["arms"][arm]["mask"] & FALSE) for arm in ARMS}, "native_V3": sum(1 for s in nz if s["native"]["v3"] & FALSE), "native_tierB_all": sum(1 for s in nz if s["native"]["all"] & FALSE)}
    rep["false_decode_reference"] = ref
    rep["checks_ok"] = {"C9": rep["C9"]["pass"], "C10": rep["C10"]["pass"], "C11": all(v["pass"] for v in c11.values())}
    tooth = tooth_med if c9_ok else None

    # ------------------------------------------------------------------ S1
    s1 = {}
    for lab in ("X", "F"):
        v = [(r, st(r, lab)) for r in by["P46"] if st(r, lab)]
        c = Counter(cls(s["py_native_argmax"][0], s["py_native_argmax"][1], s["fine_argmax"][0], s["fine_argmax"][1], tooth) for _, s in v)
        resc_ = [(r, s) for r, s in v if s["native"]["all"] & TEXT]
        fail_ = [(r, s) for r, s in v if not s["native"]["all"] & TEXT]
        cr = Counter(cls(s["py_native_argmax"][0], s["py_native_argmax"][1], s["fine_argmax"][0], s["fine_argmax"][1], tooth) for _, s in resc_)
        cf = Counter(cls(s["py_native_argmax"][0], s["py_native_argmax"][1], s["fine_argmax"][0], s["fine_argmax"][1], tooth) for _, s in fail_)
        s1[lab] = {"n": len(v), "classes_all": dict(c), "rescued_n": len(resc_), "classes_rescued": dict(cr), "failed_n": len(fail_), "classes_failed": dict(cf),
                   "peak_ratio_native_over_fine": dist([s["peak_native"] / s["peak_fine"] for _, s in v]),
                   "fine_minus_native_df_abs": dist([abs(s["fine_argmax"][0] - s["py_native_argmax"][0]) for _, s in v])}
    rep["S1"] = s1
    # F against X's fine surface (absolute positions)
    px = {(r["slice"], r["stamp"], r["j"]): r for r in by["P46"]}
    same_surface, f_vs_x, dfabs, dtabs = 0, Counter(), [], []
    for r in by["P46"]:
        x, f = st(r, "X"), st(r, "F")
        if not x or not f:
            continue
        xa = (x["f0"] + x["fine_argmax"][0], x["t0"] + x["fine_argmax"][1])
        fa = (f["f0"] + f["fine_argmax"][0], f["t0"] + f["fine_argmax"][1])
        dfabs.append(abs(xa[0] - fa[0])); dtabs.append(abs(xa[1] - fa[1]))
        same_surface += (abs(xa[0] - fa[0]) <= T.SAME_DF and abs(xa[1] - fa[1]) <= T.SAME_DT + 1e-9)
        fn = (f["f0"] + f["py_native_argmax"][0], f["t0"] + f["py_native_argmax"][1])
        f_vs_x[cls(fn[0] - xa[0], fn[1] - xa[1], 0.0, 0.0, tooth)] += 1
    rep["S1_F_vs_X"] = {"n": len(dfabs), "fine_argmax_same_peak_X_vs_F": same_surface, "abs_df_between_fine_argmax": dist(dfabs), "abs_dt_between_fine_argmax": dist(dtabs), "F_native_argmax_against_X_fine": dict(f_vs_x)}
    for kind in ("DEC", "NOISE", "K2"):
        v = [st(r, "P") for r in by[kind] if st(r, "P")]
        rep["S1_" + kind] = {"n": len(v), "classes": dict(Counter(cls(s["py_native_argmax"][0], s["py_native_argmax"][1], s["fine_argmax"][0], s["fine_argmax"][1], tooth) for s in v)),
                             "peak_ratio": dist([s["peak_native"] / s["peak_fine"] for s in v])}
    # mechanism rule
    f1 = s1["F"]["classes_failed"]
    x1 = s1["X"]["classes_rescued"]
    f_fail_ts = (f1.get("TOOTH", 0) + f1.get("FAR", 0)) / max(1, s1["F"]["failed_n"])
    x_same = x1.get("SAME", 0) / max(1, s1["X"]["rescued_n"])
    rep["mechanism_rule"] = {"C9": rep["C9"]["pass"], "F_failures_TOOTH_or_FAR_share": round(f_fail_ts, 3), "X_rescues_SAME_share": round(x_same, 3), "confirmed": bool(rep["C9"]["pass"] and f_fail_ts >= 0.7 and x_same >= 0.7)}

    # ------------------------------------------------------------------ S2
    s2 = {}
    for lab in ("X", "F"):
        v = [st(r, lab) for r in by["P46"] if st(r, lab) and "s2" in st(r, lab)]
        offs = sorted(v[0]["s2"])
        s2[lab] = {"per_offset_rescued": {o: sum(1 for s in v if s["s2"][o] != -1 and s["s2"][o] & TEXT) for o in offs}, "best_of_10": sum(1 for s in v if any(s["s2"][o] != -1 and s["s2"][o] & TEXT for o in offs)),
                   "per_offset_FALSE_T": {o: sum(1 for s in v if s["s2"][o] != -1 and s["s2"][o] & FALSE) for o in offs}, "n": len(v)}
    rep["S2"] = s2

    # ------------------------------------------------------------------ S3
    def tab(v, mask_of):
        return {"n": len(v), "RESCUED": sum(1 for s in v if mask_of(s) & TEXT), "NEIGHBOUR": sum(1 for s in v if mask_of(s) & NEIGH), "FALSE_T": sum(1 for s in v if mask_of(s) & FALSE)}
    s3 = {}
    for lab in ("X", "F"):
        v = [st(r, lab) for r in by["P46"] if st(r, lab)]
        s3["P46_" + lab] = {arm: tab(v, lambda s, a=arm: s["arms"][a]["mask"]) for arm in ARMS}
        s3["P46_" + lab]["native_V3"] = tab(v, lambda s: s["native"]["v3"])
        s3["P46_" + lab]["native_tierB"] = tab(v, lambda s: s["native"]["all"])
    for kind in ("DEC", "K2", "ISO"):
        v = [st(r, "P") for r in by[kind] if st(r, "P") and r["has_truth"]]
        s3[kind] = {arm: tab(v, lambda s, a=arm: s["arms"][a]["mask"]) for arm in ARMS}
        s3[kind]["native_V3"] = tab(v, lambda s: s["native"]["v3"])
        s3[kind]["native_tierB"] = tab(v, lambda s: s["native"]["all"])
    s3["NOISE"] = {arm: {"n": len(nz), "FALSE_N": sum(1 for s in nz if s["arms"][arm]["mask"] & FALSE)} for arm in ARMS}
    s3["NOISE"]["native_V3"] = {"n": len(nz), "FALSE_N": ref["NOISE"]["native_V3"]}
    s3["NOISE"]["native_tierB"] = {"n": len(nz), "FALSE_N": ref["NOISE"]["native_tierB_all"]}
    rep["S3"] = s3
    # K2 side result: E1-E3 minus E0 (only with truth)
    rep["K2_side"] = {arm: s3["K2"][arm]["RESCUED"] - s3["K2"]["E0"]["RESCUED"] for arm in ("E1", "E2", "E3")}
    rep["K2_side"]["E0"] = s3["K2"]["E0"]["RESCUED"]
    rep["K2_side"]["n_truth"] = s3["K2"]["E0"]["n"]
    # lever rule
    lever = {}
    e0x_ft = s3["P46_X"]["E0"]["FALSE_T"]
    e0_fn = s3["NOISE"]["E0"]["FALSE_N"]
    e0_dec = s3["DEC"]["E0"]["RESCUED"]
    for arm in ("E2", "E3"):
        a = s3["P46_F"][arm]
        lever[arm] = {"F_rescued": a["RESCUED"], "ge25": a["RESCUED"] >= 25, "F_FALSE_T": a["FALSE_T"], "FALSE_T_le_E0X_plus2": a["FALSE_T"] <= e0x_ft + 2, "E0_at_X_FALSE_T": e0x_ft,
                      "NOISE_FALSE_N": s3["NOISE"][arm]["FALSE_N"], "FALSE_N_le_E0_plus2": s3["NOISE"][arm]["FALSE_N"] <= e0_fn + 2, "E0_FALSE_N": e0_fn,
                      "DEC_rescued": s3["DEC"][arm]["RESCUED"], "DEC_ge_E0_minus5": s3["DEC"][arm]["RESCUED"] >= e0_dec - 5, "E0_DEC": e0_dec}
        lever[arm]["LEVER"] = bool(lever[arm]["ge25"] and lever[arm]["FALSE_T_le_E0X_plus2"] and lever[arm]["FALSE_N_le_E0_plus2"] and lever[arm]["DEC_ge_E0_minus5"])
    rep["lever_rule"] = lever

    # ------------------------------------------------------------------ ORACLE (all 79 true tones): where the signal actually is
    def vs_true(s, which):
        a = s["py_native_argmax"] if which == "native" else s["fine_argmax"]
        d, dt = abs(a[0] - s["oracle_argmax"][0]), abs(a[1] - s["oracle_argmax"][1])
        if d <= T.SAME_DF and dt <= T.SAME_DT + 1e-9:
            return "TRUE_TOOTH_SAME"
        if tooth is not None:
            for k in (1, 2, 3):
                if abs(d - k * tooth) <= T.TOOTH_TOL:
                    return "OTHER_TOOTH"
        return "FAR"
    orc = {}
    for lab, kind in (("X", "P46"), ("F", "P46"), ("P", "DEC"), ("P", "K2")):
        v = [(r, st(r, lab)) for r in by[kind] if st(r, lab) and "oracle_argmax" in st(r, lab)]
        key = "%s_%s" % (kind, lab if kind == "P46" else "P")
        res_ = [(r, s) for r, s in v if s["native"]["all"] & TEXT]
        fai_ = [(r, s) for r, s in v if not s["native"]["all"] & TEXT]
        o = {"n": len(v), "native_argmax_vs_true_all": dict(Counter(vs_true(s, "native") for _, s in v)), "fine_argmax_vs_true_all": dict(Counter(vs_true(s, "fine") for _, s in v)),
             "native_vs_true_rescued": dict(Counter(vs_true(s, "native") for _, s in res_)), "native_vs_true_failed": dict(Counter(vs_true(s, "native") for _, s in fai_)),
             "rescued_n": len(res_), "failed_n": len(fai_),
             "true_df_abs_error_of_native_argmax_Hz": dist([abs(s["py_native_argmax"][0] - s["oracle_argmax"][0]) for _, s in v]),
             "sync_grid_sample_at_true_over_peak_rescued": dist([s["sync_grid_sample_at_true"] for _, s in res_]), "sync_grid_sample_at_true_over_peak_failed": dist([s["sync_grid_sample_at_true"] for _, s in fai_]),
             "sync_height_at_true_over_peak": dist([s["sync_at_oracle_df"] for _, s in v]), "grid_offset_of_true_from_nearest_sample_Hz": dist([abs(s["grid_offset_of_true"]) for _, s in v])}
        orc[key] = o
    rep["oracle"] = orc
    xs, fs_ = {}, []
    for r in by["P46"]:
        x, f = st(r, "X"), st(r, "F")
        if x and f and "oracle_argmax" in x and "oracle_argmax" in f:
            fs_.append(abs((x["f0"] + x["oracle_argmax"][0]) - (f["f0"] + f["oracle_argmax"][0])))
    rep["oracle"]["P46_true_position_X_vs_F_abs_df"] = dist(fs_)
    # grid phase of the TRUE frequency relative to each start's 0.1 Hz grid, rescued vs failed (P46)
    for lab in ("X", "F"):
        v = [(r, st(r, lab)) for r in by["P46"] if st(r, lab) and "oracle_argmax" in st(r, lab)]
        ph = lambda s: round(((s["oracle_argmax"][0]) % 0.1), 3)
        rep["oracle"]["P46_%s_true_df_mod_0.1_rescued_vs_failed" % lab] = {"rescued": dist([ph(s) for _, s in v if s["native"]["all"] & TEXT]), "failed": dist([ph(s) for _, s in v if not s["native"]["all"] & TEXT]),
                                                                          "rescued_by_phase_bin": {b: sum(1 for _, s in v if s["native"]["all"] & TEXT and int(ph(s) * 100) // 2 == b) for b in range(5)}, "all_by_phase_bin": {b: sum(1 for _, s in v if int(ph(s) * 100) // 2 == b) for b in range(5)}}

    # the ceiling: decode at the oracle position
    ceil = {}
    for lab, kind in (("X", "P46"), ("F", "P46"), ("P", "DEC"), ("P", "K2")):
        v = [(r, st(r, lab)) for r in by[kind] if st(r, lab) and "oracle_arm" in st(r, lab)]
        key = "%s_%s" % (kind, lab if kind == "P46" else "P")
        ceil[key] = {"n": len(v), "oracle_position_V3": sum(1 for _, s in v if s["oracle_arm"]["mask"] & TEXT), "oracle_position_V3_plus_sets": sum(1 for _, s in v if s["oracle_arm"]["mask_all"] & TEXT),
                     "native_tierB": sum(1 for _, s in v if s["native"]["all"] & TEXT), "FALSE_T_oracle_sets": sum(1 for _, s in v if s["oracle_arm"]["mask_all"] & FALSE)}
        if kind == "P46":
            fail_same = [(r, s) for r, s in v if not s["native"]["all"] & TEXT and vs_true(s, "native") == "TRUE_TOOTH_SAME"]
            ceil[key]["native_failed_but_argmax_on_true_position"] = len(fail_same)
            ceil[key]["of_which_oracle_position_decodes"] = sum(1 for _, s in fail_same if s["oracle_arm"]["mask_all"] & TEXT)
            ceil[key]["native_failed_other"] = sum(1 for r, s in v if not s["native"]["all"] & TEXT) - len(fail_same)
            ceil[key]["of_which_oracle_position_decodes_other"] = sum(1 for r, s in v if not s["native"]["all"] & TEXT and vs_true(s, "native") != "TRUE_TOOTH_SAME" and s["oracle_arm"]["mask_all"] & TEXT)
    rep["oracle_ceiling"] = ceil
    # ------------------------------------------------------------------ S3 with the sets walk (Python port; checked against native tier B first)
    def tab2(v, mk):
        return {"n": len(v), "RESCUED": sum(1 for s in v if mk(s) & TEXT), "NEIGHBOUR": sum(1 for s in v if mk(s) & NEIGH), "FALSE_T": sum(1 for s in v if mk(s) & FALSE)}
    s3s = {}
    c11s = {}
    for lab in ("X", "F"):
        v = [st(r, lab) for r in by["P46"] if st(r, lab)]
        s3s["P46_" + lab] = {arm: tab2(v, lambda s, a=arm: s["arms"][a]["mask_all"]) for arm in ARMS}
        c11s["P46_" + lab] = {"E0_sets": s3s["P46_" + lab]["E0"]["RESCUED"], "native_tierB": sum(1 for s in v if s["native"]["all"] & TEXT), "per_target_disagree": sum(1 for s in v if bool(s["arms"]["E0"]["mask_all"] & TEXT) != bool(s["native"]["all"] & TEXT))}
        c11s["P46_" + lab]["pass"] = abs(c11s["P46_" + lab]["E0_sets"] - c11s["P46_" + lab]["native_tierB"]) <= T.C11_P46
    for kind in ("DEC", "K2", "ISO"):
        v = [st(r, "P") for r in by[kind] if st(r, "P") and r["has_truth"]]
        s3s[kind] = {arm: tab2(v, lambda s, a=arm: s["arms"][a]["mask_all"]) for arm in ARMS}
        if kind == "DEC":
            c11s["DEC"] = {"E0_sets": s3s["DEC"]["E0"]["RESCUED"], "native_tierB": sum(1 for s in v if s["native"]["all"] & TEXT), "per_target_disagree": sum(1 for s in v if bool(s["arms"]["E0"]["mask_all"] & TEXT) != bool(s["native"]["all"] & TEXT))}
            c11s["DEC"]["pass"] = abs(c11s["DEC"]["E0_sets"] - c11s["DEC"]["native_tierB"]) <= T.C11_DEC * len(v)
    s3s["NOISE"] = {arm: {"n": len(nz), "FALSE_N": sum(1 for s in nz if s["arms"][arm]["mask_all"] & FALSE)} for arm in ARMS}
    rep["S3_sets"] = s3s
    rep["C11_sets"] = c11s
    lev2 = {}
    e0x_ft2, e0_fn2, e0_dec2 = s3s["P46_X"]["E0"]["FALSE_T"], s3s["NOISE"]["E0"]["FALSE_N"], s3s["DEC"]["E0"]["RESCUED"]
    for arm in ("E1", "E2", "E3"):
        a = s3s["P46_F"][arm]
        lev2[arm] = {"F_rescued": a["RESCUED"], "ge25": a["RESCUED"] >= 25, "F_FALSE_T": a["FALSE_T"], "FALSE_T_le_E0X_plus2": a["FALSE_T"] <= e0x_ft2 + 2, "E0_sets_at_X_FALSE_T": e0x_ft2, "NOISE_FALSE_N": s3s["NOISE"][arm]["FALSE_N"],
                     "FALSE_N_le_E0_plus2": s3s["NOISE"][arm]["FALSE_N"] <= e0_fn2 + 2, "DEC_rescued": s3s["DEC"][arm]["RESCUED"], "DEC_ge_E0_minus5": s3s["DEC"][arm]["RESCUED"] >= e0_dec2 - 5, "E0_sets_DEC": e0_dec2, "E0_sets_at_X_rescued": s3s["P46_X"]["E0"]["RESCUED"]}
        lev2[arm]["LEVER"] = bool(lev2[arm]["ge25"] and lev2[arm]["FALSE_T_le_E0X_plus2"] and lev2[arm]["FALSE_N_le_E0_plus2"] and lev2[arm]["DEC_ge_E0_minus5"])
    rep["lever_rule_sets"] = lev2
    rep["K2_side_sets"] = {arm: s3s["K2"][arm]["RESCUED"] - s3s["K2"]["E0"]["RESCUED"] for arm in ("E1", "E2", "E3")}
    rep["K2_side_sets"]["E0"] = s3s["K2"]["E0"]["RESCUED"]

    # ------------------------------------------------------------------ S4 decode against df offset from the TRUE position
    def runs(bits):
        out, c = [], 0
        for b in bits:
            if b:
                c += 1
            elif c:
                out.append(c); c = 0
        if c:
            out.append(c)
        return out
    prof = {}
    for name, kind, lab in (("P46_X", "P46", "X"), ("DEC_every5th", "DEC", "P")):
        tg = [st(r, lab)["profile"] for r in by[kind] if st(r, lab) and "profile" in st(r, lab)]
        offs = sorted(tg[0], key=float)
        out = {"n": len(tg), "offsets": offs}
        for wname, wi in (("sets", 1), ("V3", 0)):
            bits = [[bool(p_[o][wi] & TEXT) for o in offs] for p_ in tg]
            anyd = [b for b in bits if any(b)]
            sp_ = sorted(sum(b) * 0.02 for b in anyd)
            out[wname] = {"decoded_per_offset": [sum(b[i] for b in bits) for i in range(len(offs))], "decode_somewhere": len(anyd), "span_Hz_median_p10_p90": [round(sp_[len(sp_) // 2], 2), round(sp_[len(sp_) // 10], 2), round(sp_[int(.9 * (len(sp_) - 1))], 2)] if sp_ else None,
                          "runs_per_decoding_target_median": statistics.median(len(runs(b)) for b in anyd) if anyd else None}
        prof[name] = out
    rep["profile"] = prof
    # native cost
    cpu = [s["native"]["cpu"] for r in rows for s in r["starts"].values() if not s["native"].get("fault")]
    rep["native_cost"] = {"calls": len(cpu), "mean_cpu_s": round(statistics.mean(cpu), 5)}
    json.dump(rep, open(os.path.join(OUT, "tb_start_report%s.json" % tag), "w"), indent=1)
    return rep


if __name__ == "__main__":
    r = main(sys.argv[1] if len(sys.argv) > 1 else "")
    print(json.dumps({k: r[k] for k in ("checks_ok", "C11", "mechanism_rule", "lever_rule", "C11_sets", "oracle_ceiling", "lever_rule_sets", "K2_side", "K2_side_sets")}, indent=1))
