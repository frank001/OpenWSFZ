#!/usr/bin/env python3
"""FG-LOSS part 3 (Architect request 2026-11-29, Captain: "let qa do the 10-minute test"): lattice-neighbour test on the 46 round-0 L-TRIED decodes (original audio, native tier B as lean runs it).
Lattice: FINE-GRID's search grid, 1.5625 Hz x 0.04 s, origin 0 Hz / 0 s in the candidate convention: f = (min_bin + freq_offset + freq_sub/freq_osr)/symbol_period (native/ftz_decoder/ftz_decoder.c:1394, 1434; coherent_fallback.c:25-26),
with freq_osr = time_osr = 4 and symbol period 0.16 s; min_bin is an integer, so every lattice f is a multiple of 6.25/4 and every t a multiple of 0.16/4. Checked here against the 50,568 H20 candidate rows (snap error printed).
xn's own candidates (osr 2: 3.125 Hz x 0.08 s) are therefore lattice points of the fine grid too.
  (A) the 8 lattice neighbours of xn's position, reported as the 4 axis points (+-1 step in f or in t; the "4 nearest" once xn's own point (start (i), 29/46) is excluded) and the 4 diagonals, per point;
  (B) the 8 lattice neighbours (+-1 step in f and/or t) of fgF's nearest failed candidate: the implementable predicate; best-of-8, FALSE_T, which neighbour, cost;
  (B-NOISE) the same 8 neighbours of each of the 2,000 K2-LLR-LAB NOISE candidates: FALSE_N.
HK-037: truth is a payload boolean computed inside; nothing else leaves.   python -I fg_loss_lattice.py [--workers 14]"""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import argparse
import ctypes as C
import json
import statistics
import sys
import time
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import k2_llr_lab2 as M  # noqa: E402
import fg_loss as FG  # noqa: E402
L, sp = M.L, M.L.sp

STEP_F, STEP_T = 6.25 / 4, 0.16 / 4
SNAP_TOL_F, SNAP_TOL_T = 0.02, 0.002
NEIGH8 = [(a, b) for a in (-1, 0, 1) for b in (-1, 0, 1) if (a, b) != (0, 0)]
AXIS4 = [(-1, 0), (1, 0), (0, -1), (0, 1)]
DIAG4 = [(-1, -1), (-1, 1), (1, -1), (1, 1)]
assert STEP_F == 1.5625 and STEP_T == 0.04 and len(NEIGH8) == 8


def snap(f, t):
    kf, kt = int(round(f / STEP_F)), int(round(t / STEP_T))
    return kf, kt, abs(f - kf * STEP_F), abs(t - kt * STEP_T)


def tierb(pcm, f, t, ctx):
    res = L.B1.SetsResult()
    raw = (C.c_double * (5 * 174))()
    t0 = time.process_time()
    rc = L._G["dll"].ft8_coherent_fallback_sets_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), L.PCM_LEN, float(f), float(t), 0, C.byref(res), raw)
    cpu = time.process_time() - t0
    if rc != 0:
        return {"fault": 1, "cpu": cpu}
    mask = 0
    for o in [res.v3] + list(res.sets):
        if o.bp_rc == 0 and o.bp_crc_ok == 1:
            mask |= ctx.cls(o.a91)
    return {"fault": 0, "cpu": cpu, "mask": mask, "edge": int(res.edge), "est": [res.est_df_hz, res.est_dt_s]}


def work(task):
    kind, rec, wav_dir, truth, others, starts = task
    if "dec" not in L._G:
        L._init()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    ctx = M.Ctx(truth, others, kind == "NOISE")
    out = []
    for lab, f, t in starts:
        r = tierb(pcm, f, t, ctx)
        r["lab"] = lab
        out.append(r)
    return {"kind": kind, "slice": rec["slice"], "stamp": rec["stamp"], "j": rec.get("j"), "starts": out}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--workers", type=int, default=14)
    a = ap.parse_args()
    rows = json.load(open(os.path.join(FG.OUT, "fg_loss_rows.json")))
    sel = [r for r in rows if r["cls"] == "L-TRIED" and r["xn_round"] == 0]
    assert len(sel) == 46
    runs = {name: FG.load_run("fgF", name, n) for name, n in FG.SLICES}
    L._init()
    dec0 = L._G["dec"]
    tasks, snaps, targets_meta = [], [], []
    for name, _n in FG.SLICES:
        part = [r for r in sel if r["slice"] == name]
        if not part:
            continue
        wav_dir = os.path.join(sp.ART, sp.SL[name][1], "owsfz", "wav")
        ci = M.cycle_info(os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT"), {r["stamp"] for r in part}, dec0)
        for r in part:
            xf, xt = r["pos"]
            frows = [x for x in runs[name]["prb"].get(r["stamp"], []) if x[sp.R_KIND] == sp.KIND_CAND and x[sp.R_KEPT] == 1 and x[sp.R_ROUND] == 0 and FG.near(x[sp.R_F], x[sp.R_T], xf, xt) and x[sp.R_OUT] in sp.FAILED]
            nearest = min(frows, key=lambda x: abs(x[sp.R_F] - xf))
            kx = snap(xf, xt)
            kg = snap(nearest[sp.R_F], nearest[sp.R_T])
            snaps += [("xn", kx[2], kx[3]), ("fgF_failed", kg[2], kg[3])]
            me = next(d for d in ci[r["stamp"]] if d["idx"] == r["j"])
            truth = (me["payload"], me["rr73"])
            others = [(d["payload"], d["rr73"], abs(d["f"] - me["f"])) for d in ci[r["stamp"]] if d["idx"] != r["j"] and d["payload"] is not None]
            starts = [("A%+d,%+d" % ab, (kx[0] + ab[0]) * STEP_F, (kx[1] + ab[1]) * STEP_T) for ab in AXIS4 + DIAG4]
            starts += [("B%+d,%+d" % ab, (kg[0] + ab[0]) * STEP_F, (kg[1] + ab[1]) * STEP_T) for ab in NEIGH8]
            starts += [("C_fgF_failed_itself", kg[0] * STEP_F, kg[1] * STEP_T), ("X_xn_own", kx[0] * STEP_F, kx[1] * STEP_T)]
            targets_meta.append({"stamp": r["stamp"], "slice": name, "xn_out": r["xn_out"], "xn_pos": (xf, xt), "failed_pos": (nearest[sp.R_F], nearest[sp.R_T]), "snap_xn": (kx[0], kx[1]), "snap_fg": (kg[0], kg[1]),
                                 "b_unsat": nearest[sp.R_BUNS], "a_unsat": nearest[sp.R_AUNS], "bcode": nearest[sp.R_BCODE]})
            tasks.append(("TGT", r, wav_dir, truth, others, starts))
    # NOISE: the stage-1 draw (2,000), the 8 neighbours of each candidate
    drawn, info = M.population()
    for rec in drawn["NOISE"]:
        kg = snap(rec["f"], rec["t"])
        snaps.append(("noise", kg[2], kg[3]))
        starts = [("B%+d,%+d" % ab, (kg[0] + ab[0]) * STEP_F, (kg[1] + ab[1]) * STEP_T) for ab in NEIGH8]
        tasks.append(("NOISE", rec, info[rec["slice"]]["wav_dir"], None, [], starts))
    sn = {k: (round(max(x[1] for x in snaps if x[0] == k), 4), round(max(x[2] for x in snaps if x[0] == k), 5)) for k in {x[0] for x in snaps}}
    print("max snap error (Hz, s) by kind:", sn)
    assert all(v[0] <= SNAP_TOL_F and v[1] <= SNAP_TOL_T for v in sn.values()), sn
    t0 = time.time()
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work, tasks, chunksize=2))
    wall = time.time() - t0
    json.dump({"rows": res, "wall_s": wall, "snap_max": sn}, open(os.path.join(FG.OUT, "fg_loss_lattice_rows.json"), "w"))
    TEXT, NEIGH, FALSE = M.TEXT, M.NEIGH, M.FALSE
    tg = [x for x in res if x["kind"] == "TGT"]
    nz = [x for x in res if x["kind"] == "NOISE"]
    rep = {"n_targets": len(tg), "n_noise": len(nz), "wall_s": round(wall, 1), "snap_max": sn}

    def per(prefixes, lab_filter):
        out = {}
        labs = sorted({s["lab"] for x in tg for s in x["starts"] if lab_filter(s["lab"])})
        for lab in labs:
            v = [(x, s) for x in tg for s in x["starts"] if s["lab"] == lab and not s["fault"]]
            out[lab] = {"RESCUED": sum(1 for _, s in v if s["mask"] & TEXT), "NEIGHBOUR": sum(1 for _, s in v if s["mask"] & NEIGH), "FALSE_T": sum(1 for _, s in v if s["mask"] & FALSE),
                        "edge": sum(s["edge"] for _, s in v), "n": len(v)}
        return out

    def best(lab_filter):
        ok = [x for x in tg if any(s["mask"] & TEXT for s in x["starts"] if lab_filter(s["lab"]) and not s["fault"])]
        ft = [x for x in tg if any(s["mask"] & FALSE for s in x["starts"] if lab_filter(s["lab"]) and not s["fault"])]
        nb = [x for x in tg if any(s["mask"] & NEIGH for s in x["starts"] if lab_filter(s["lab"]) and not s["fault"])]
        return {"targets_rescued": len(ok), "targets_with_FALSE_T": len(ft), "targets_with_NEIGHBOUR_decode": len(nb)}
    isA, isAx, isB, isC = (lambda l: l.startswith("A")), (lambda l: l[0] == "A" and l[1:] in ("-1,+0", "+1,+0", "+0,-1", "+0,+1")), (lambda l: l.startswith("B")), (lambda l: l.startswith("C"))
    rep["A_axis4"] = {"best_of_4": best(isAx), "per_point": {k: v for k, v in per(None, isA).items() if isAx(k)}}
    rep["A_diag4"] = {"best_of_4": best(lambda l: isA(l) and not isAx(l)), "per_point": {k: v for k, v in per(None, isA).items() if not isAx(k)}}
    rep["A_all8"] = best(isA)
    rep["B_fgF_failed_8_neighbours"] = {"best_of_8": best(isB), "per_neighbour": per(None, isB)}
    rep["C_fgF_failed_itself"] = per(None, isC)
    rep["X_xn_own_point"] = per(None, lambda l: l == "X_xn_own")
    # snapped against raw positions: xn's own point and the failed candidate; same-lattice offsets of xn's point from the failed candidate (steps)
    dsteps = [(m["snap_xn"][0] - m["snap_fg"][0], m["snap_xn"][1] - m["snap_fg"][1]) for m in targets_meta]
    rep["xn_minus_fgF_failed_in_lattice_steps"] = {"f_steps": {str(k): sum(1 for d in dsteps if d[0] == k) for k in sorted({d[0] for d in dsteps})}, "t_steps": {str(k): sum(1 for d in dsteps if d[1] == k) for k in sorted({d[1] for d in dsteps})}}
    # FALSE_T targets: do they overlap with rescued ones?
    fb = [x for x in tg if any(s["mask"] & FALSE for s in x["starts"] if isB(s["lab"]) and not s["fault"])]
    rep["B_FALSE_T_targets_also_rescued_by_B"] = sum(1 for x in fb if any(s["mask"] & TEXT for s in x["starts"] if isB(s["lab"]) and not s["fault"]))
    # a gate: share of ALL failed kept round-0 candidates whose best tier-B unsat is <= the 46's p50 / p90
    bu = sorted(m["b_unsat"] for m in targets_meta if m["bcode"] == 4 and m["b_unsat"] >= 0)
    allb = []
    for name, n in FG.SLICES:
        run = runs[name]
        allb += [x[sp.R_BUNS] for s in run["stamps"] for x in run["prb"].get(s, []) if x[sp.R_KIND] == sp.KIND_CAND and x[sp.R_KEPT] == 1 and x[sp.R_ROUND] == 0 and x[sp.R_OUT] in sp.FAILED and x[sp.R_BCODE] == 4 and x[sp.R_BUNS] >= 0]
    resc = {i for i, x in enumerate(tg) if any(s["mask"] & TEXT for s in x["starts"] if isB(s["lab"]) and not s["fault"])}
    bu_resc = sorted(targets_meta[i]["b_unsat"] for i in resc if targets_meta[i]["bcode"] == 4 and targets_meta[i]["b_unsat"] >= 0)
    q = lambda v, p: v[int(p * (len(v) - 1))] if v else None
    rep["gate"] = {"b_unsat_of_46_failed_cands": {"p10": q(bu, .1), "median": q(bu, .5), "p90": q(bu, .9), "max": max(bu)}, "b_unsat_of_the_B_rescued": {"n": len(bu_resc), "median": q(bu_resc, .5), "p90": q(bu_resc, .9), "max": max(bu_resc) if bu_resc else None},
                   "all_failed_round0_cands_with_B_ran": len(allb), "share_all_le_p90_of_rescued": round(sum(1 for v in allb if v <= q(bu_resc, .9)) / len(allb), 3), "share_all_le_max_of_rescued": round(sum(1 for v in allb if v <= max(bu_resc)) / len(allb), 3)}
    # union of the failed candidate and its 8 neighbours
    rep["B_plus_itself_best_of_9"] = best(lambda l: isB(l) or isC(l))
    # which neighbour rescued (per target, label list)
    rep["B_which_neighbour"] = {}
    for x in tg:
        labs = [s["lab"] for s in x["starts"] if isB(s["lab"]) and not s["fault"] and s["mask"] & TEXT]
        for lab in labs:
            rep["B_which_neighbour"][lab] = rep["B_which_neighbour"].get(lab, 0) + 1
    rep["B_rescued_by_n_neighbours"] = {str(k): sum(1 for x in tg if sum(1 for s in x["starts"] if isB(s["lab"]) and not s["fault"] and s["mask"] & TEXT) == k) for k in range(9)}
    # NOISE
    nfalse = [x for x in nz if any(s["mask"] & FALSE for s in x["starts"] if not s["fault"])]
    nfs = sum(1 for x in nz for s in x["starts"] if not s["fault"] and s["mask"] & FALSE)
    rep["B_NOISE"] = {"targets": len(nz), "starts": sum(len(x["starts"]) for x in nz), "FALSE_N_targets": len(nfalse), "FALSE_N_starts": nfs, "faults": sum(s["fault"] for x in nz for s in x["starts"]),
                      "by_neighbour": {lab: sum(1 for x in nz for s in x["starts"] if s["lab"] == lab and not s["fault"] and s["mask"] & FALSE) for lab in sorted({s["lab"] for x in nz for s in x["starts"]})}}
    cpu = [s["cpu"] for x in tg + nz for s in x["starts"] if not s["fault"]]
    rep["cost"] = {"tier_b_calls_total": len(cpu), "cpu_s_per_call_mean": round(statistics.mean(cpu), 4), "cpu_s_per_call_median": round(statistics.median(cpu), 4), "cpu_s_per_call_p90": round(sorted(cpu)[int(.9 * (len(cpu) - 1))], 4),
                   "calls_per_failed_candidate_B": 8, "cpu_s_per_failed_candidate_B": round(8 * statistics.mean(cpu), 3)}
    # failed kept candidates per cycle in fgF's runs (what the predicate would apply to), and today's CPU per cycle
    perc = {}
    for name, n in FG.SLICES:
        run = runs[name]
        nf = sum(1 for s in run["stamps"] for x in run["prb"].get(s, []) if x[sp.R_KIND] == sp.KIND_CAND and x[sp.R_KEPT] == 1 and x[sp.R_OUT] in sp.FAILED)
        nf0 = sum(1 for s in run["stamps"] for x in run["prb"].get(s, []) if x[sp.R_KIND] == sp.KIND_CAND and x[sp.R_KEPT] == 1 and x[sp.R_OUT] in sp.FAILED and x[sp.R_ROUND] == 0)
        perc[name] = {"failed_kept_cands_per_cycle": round(nf / len(run["stamps"]), 1), "round0_failed_per_cycle": round(nf0 / len(run["stamps"]), 1),
                      "cpu_s_per_cycle_today": run["arm"].get("cpu_s_per_cycle"), "extra_cpu_s_per_cycle_if_B_on_all": round(8 * statistics.mean(cpu) * nf / len(run["stamps"]), 1)}
    rep["cost"]["per_slice_fgF"] = perc
    json.dump(rep, open(os.path.join(FG.OUT, "fg_loss_lattice.json"), "w"), indent=1)
    print(json.dumps(rep, indent=1))


if __name__ == "__main__":
    main()
