#!/usr/bin/env python3
"""TB-START (spec arch/tb-start 8c1b7722, docs/decoder-rebuild/spec-tb-start.md): why is tier B knife-edge in its start frequency?  Offline, original audio, no src/native change, no replay.

Python surface = QA's clean-room reference of native cf_surface_accumulate (coherent_fallback.c:256-300), the objective of fine_sync.objective_surface generalised to ANY df grid:
  S(df, dt) = | sum over the 21 Costas symbols of  X_p(df, dt)[tone_p] |,  X_p = DFT_tone of the baseband at carrier f0 times exp(-j 2 pi df i / 2000), i the ABSOLUTE decimated sample index (the comb).
S1  fine surface (df +-2 Hz in 0.005 Hz x the native 49 dt steps) against the native 0.1 Hz grid argmax; classes SAME / TOOTH / FAR; F's native argmax against X's fine one.
S2  native ft8_coherent_fallback_sets_at from F + 0.00 .. 0.09 Hz (10 starts) and the same from X.
S3  estimator swap then V3 LLRs (the C3-validated Python V3 at the new position) then BP-only (ft8_ldpc_decode_llrs, osd_depth -1, 50 iterations, as lean's tier B):
    E0 native estimate (control), E1 fine argmax (oracle), E2 native argmax then +-0.05 Hz in 0.005 steps at dt +-1 step, E3 native surface at 0.05 Hz steps.
HK-037: truth is a payload boolean computed inside; only numbers leave.
  python -I tb_start.py --run [--workers 14] ;  python -I tb_start.py --report"""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
os.environ.setdefault("OPENBLAS_NUM_THREADS", "1")
os.environ.setdefault("MKL_NUM_THREADS", "1")
import argparse
import ctypes as C
import json
import statistics
import sys
import time
from collections import Counter
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import k2_llr_lab2 as M  # noqa: E402
import fg_loss as FG  # noqa: E402
L, sp, CE, FS = M.L, M.L.sp, M.CE, M.FS
OUT = os.path.join(sp.SC, "tb-start")
REPO_JSON = os.path.join(HERE, "..", "rr-study", "results", "2026-11-26-lc-base", "tb_start.json")

# ---- inherited constants (assertions)
SPS, RATE = 320, 2000
DT_STEPS, DT_STEP_S = FS.DT_STEPS, 0.005
SYNC = FS.SYNC_SYMBOLS
SYMS = np.array(sorted(SYNC))
TONES = np.array([SYNC[int(s)] for s in SYMS])
N_IDX = np.arange(SPS)
DF_FINE = np.round(np.arange(-400, 401) * 0.005, 10)               # 801 points
FINE_NATIVE_IDX = np.arange(0, 801, 20)                             # the native 0.1 Hz grid is every 20th fine point
FINE_E3_IDX = np.arange(0, 801, 10)                                 # 0.05 Hz steps
STEP_F, STEP_T = 6.25 / 4, 0.16 / 4
TOOTH_THEORY_HZ = 1.0 / (36 * 0.16)                                 # 1 / 5.76 s from kCostasStart = {0, 36, 72} (coherent_fallback.c:80)
assert len(SYMS) == 21 and len(DT_STEPS) == 49 and len(DF_FINE) == 801 and abs(DF_FINE[FINE_NATIVE_IDX[0]] + 2.0) < 1e-9 and np.allclose(DF_FINE[FINE_NATIVE_IDX], FS.DF_GRID)
assert abs(TOOTH_THEORY_HZ - 0.17361) < 1e-4 and len(FINE_E3_IDX) == 81 and len(FINE_NATIVE_IDX) == 41
C9_TOL, C10_MIN, C11_P46, C11_DEC = 0.10, 0.98, 2, 0.01
SAME_DF, SAME_DT, TOOTH_TOL = 0.05, 0.005, 0.03
LOBE_MIN = 0.60                                                     # a GRATING lobe counts if its height is >= 60 % of the main peak (the 3-element array has 1/3-height sidelobes midway; those are not teeth)
_E = {}


def surface(bb, t0, dfs, syms=None, tones=None):
    """|acc|[n_df, 49]: the native objective on the given df grid (default: the 21 Costas symbols; ORACLE: all 79 with their true tones)."""
    syms = SYMS if syms is None else syms
    tones = TONES if tones is None else tones
    key = len(dfs), float(dfs[0]), float(dfs[-1])
    if key not in _E:
        _E[key] = np.exp(-2j * np.pi * np.outer(dfs, N_IDX) / RATE)
    E = _E[key]
    s0 = int(round(t0 * RATE)) + CE.TIME_ORIGIN_CORRECTION_SAMPLES_2K
    starts = s0 + DT_STEPS * 10
    idx = starts[:, None, None] + syms[None, :, None] * SPS + N_IDX[None, None, :]
    front, back = max(0, -int(idx.min())), max(0, int(idx.max()) - (len(bb) - 1))
    bbp = np.zeros(len(bb) + front + back, dtype=np.complex128)
    bbp[front:front + len(bb)] = bb
    seg = bbp[idx + front]
    ref = CE._DFT_MAT[:, tones].T
    y = (seg * ref[None, :, :]).reshape(-1, SPS)
    x = (y @ E.T).reshape(len(starts), len(syms), len(dfs))
    abs_pos = (starts[:, None] + syms[None, :] * SPS).astype(np.float64)
    phase = np.exp(-2j * np.pi * dfs[None, None, :] * abs_pos[:, :, None] / RATE)
    return np.abs((x * phase).sum(axis=1)).T


def argmax2(a):
    i, k = np.unravel_index(int(np.argmax(a)), a.shape)
    return int(i), int(k)


def tierb_native(pcm, f, t, ctx):
    res = L.B1.SetsResult()
    raw = (C.c_double * (5 * 174))()
    t0 = time.process_time()
    rc = L._G["dll"].ft8_coherent_fallback_sets_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), L.PCM_LEN, float(f), float(t), 0, C.byref(res), raw)
    cpu = time.process_time() - t0
    if rc != 0:
        return {"fault": 1}
    mv3 = ctx.cls(res.v3.a91) if (res.v3.bp_rc == 0 and res.v3.bp_crc_ok == 1) else 0
    mall = mv3
    for o in list(res.sets):
        if o.bp_rc == 0 and o.bp_crc_ok == 1:
            mall |= ctx.cls(o.a91)
    return {"fault": 0, "v3": mv3, "all": mall, "est": [res.est_df_hz, res.est_dt_s], "edge": int(res.edge), "cpu": cpu}


def decode_v3(P, ctx, f, t):
    llr = M.v3_from_X(P.X(f, t))
    r = L._G["dec"].ldpc_decode_llrs([float(x) for x in llr], max_iters=50, osd_depth=-1)
    if r["rc"] != 0 or r["crc_ok"] != 1 or r["a91"] is None:
        return 0
    return ctx.cls(r["a91"])


def decode_sets(P, ctx, f, t):
    """V3 only (mask_v3) and V3 + the four sets (mask_all), BP only, from the Python reference at (f, t). The sets are QA's Python port (not C3-validated): E0-sets is checked against native tier B first."""
    X = P.X(f, t)
    v3 = M.v3_from_X(X)
    Sx = M.sets_from_X(X, v3)
    mv3 = mall = 0
    for n, llr in Sx.items():
        r = L._G["dec"].ldpc_decode_llrs([float(x) for x in llr], max_iters=50, osd_depth=-1)
        if r["rc"] != 0 or r["crc_ok"] != 1 or r["a91"] is None:
            continue
        c = ctx.cls(r["a91"])
        mall |= c
        if n == "V3":
            mv3 |= c
    return mv3, mall


def tooth_local(col, df_star_idx):
    """Distance (Hz) from the main tooth to the nearest other local maximum of the df profile at dt* with height >= LOBE_MIN x peak; None if none."""
    pk = col[df_star_idx]
    d = []
    for i in range(1, len(col) - 1):
        if i != df_star_idx and col[i] >= col[i - 1] and col[i] > col[i + 1] and col[i] >= LOBE_MIN * pk:
            d.append(abs(DF_FINE[i] - DF_FINE[df_star_idx]))
    return min(d) if d else None


def one_start(pcm, ctx, P, f0, t0, do_s2, tones79=None, do_profile=False):
    bb = CE.downconvert_decimate(pcm, f0)
    S = surface(bb, t0, DF_FINE)                                    # [801, 49]
    Sn = S[FINE_NATIVE_IDX]                                         # the native grid
    i_n, k_n = argmax2(Sn)
    i_f, k_f = argmax2(S)
    nat = tierb_native(pcm, f0, t0, ctx)
    out = {"f0": f0, "t0": t0,
           "py_native_argmax": [float(FS.DF_GRID[i_n]), float(DT_STEPS[k_n] * DT_STEP_S)], "fine_argmax": [float(DF_FINE[i_f]), float(DT_STEPS[k_f] * DT_STEP_S)],
           "peak_native": float(Sn[i_n, k_n]), "peak_fine": float(S[i_f, k_f]), "tooth_local": tooth_local(S[:, k_f], i_f), "native": nat}
    if nat.get("fault"):
        return out
    # estimator arms (df offsets and dt in seconds, relative to the start)
    arms = {"E0": tuple(nat["est"]), "E1": (float(DF_FINE[i_f]), float(DT_STEPS[k_f] * DT_STEP_S))}
    lo, hi = max(0, FINE_NATIVE_IDX[i_n] - 10), min(800, FINE_NATIVE_IDX[i_n] + 10)
    ks = [k for k in (k_n - 1, k_n, k_n + 1) if 0 <= k < 49]
    sub = S[lo:hi + 1][:, ks]
    a, b = argmax2(sub)
    arms["E2"] = (float(DF_FINE[lo + a]), float(DT_STEPS[ks[b]] * DT_STEP_S))
    s3 = S[FINE_E3_IDX]
    a, b = argmax2(s3)
    arms["E3"] = (float(DF_FINE[FINE_E3_IDX[a]]), float(DT_STEPS[b] * DT_STEP_S))
    out["arms"] = {}
    for k, v in arms.items():
        mv3, mall = decode_sets(P, ctx, f0 + v[0], t0 + v[1])
        out["arms"][k] = {"est": list(v), "mask": mv3, "mask_all": mall}
    if tones79 is not None:                                           # the oracle surface: all 79 true tones, same grid: where the SIGNAL actually is
        So = surface(bb, t0, DF_FINE, np.arange(79), np.frombuffer(tones79, dtype=np.uint8).astype(int))
        io, ko = argmax2(So)
        out["oracle_argmax"] = [float(DF_FINE[io]), float(DT_STEPS[ko] * DT_STEP_S)]
        out["oracle_peak"] = float(So[io, ko])
        out["sync_at_oracle_df"] = float(S[io, ko]) / float(S[i_f, k_f])                       # the Costas-only surface's height at the true position, relative to its own peak
        near = int(FINE_NATIVE_IDX[np.argmin(np.abs(DF_FINE[FINE_NATIVE_IDX] - DF_FINE[io]))])
        out["sync_grid_sample_at_true"] = float(S[near, ko]) / float(S[i_f, k_f])               # the best native-grid sample near the true df, relative to the sync peak
        out["grid_offset_of_true"] = float(DF_FINE[io] - DF_FINE[near])
        mv3o, mallo = decode_sets(P, ctx, f0 + float(DF_FINE[io]), t0 + float(DT_STEPS[ko] * DT_STEP_S))
        if do_profile:                                                                           # S4: does tier B decode as a function of the df offset from the TRUE position (dt at the oracle's)?
            fo, to = f0 + float(DF_FINE[io]), t0 + float(DT_STEPS[ko] * DT_STEP_S)
            out["profile"] = {"%.2f" % d: list(decode_sets(P, ctx, fo + d, to)) for d in np.round(np.arange(-0.40, 0.4001, 0.02), 2)}
        out["oracle_arm"] = {"mask": mv3o, "mask_all": mallo}                                    # tier B's decoder at the oracle position: the ceiling of any position fix
    if do_s2:
        out["s2"] = {"%.2f" % (k * 0.01): tierb_native(pcm, f0 + k * 0.01, t0, ctx).get("all", -1) for k in range(10)}
    return out


def work(task):
    kind, rec, wav_dir, truth, others, starts, do_s2, tones79 = task
    if "dec" not in L._G:
        M._init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    ctx = M.Ctx(truth, others, kind == "NOISE")
    P = M.Pos(pcm)
    res = {"kind": kind, "slice": rec["slice"], "stamp": rec["stamp"], "j": rec.get("j"), "snr": rec.get("snr"), "has_truth": truth is not None, "starts": {}}
    for lab, f0, t0 in starts:
        res["starts"][lab] = one_start(pcm, ctx, P, f0, t0, do_s2, tones79, do_profile=(kind == "P46" and lab == "X") or (kind == "DEC" and (rec.get("j") or 0) % 5 == 0))
    return res


def snap(f, t):
    return int(round(f / STEP_F)), int(round(t / STEP_T))


def build_tasks():
    rows = json.load(open(os.path.join(FG.OUT, "fg_loss_rows.json")))
    sel = [r for r in rows if r["cls"] == "L-TRIED" and r["xn_round"] == 0]
    assert len(sel) == 46
    runs = {name: FG.load_run("fgF", name, n) for name, n in FG.SLICES}
    L._init()
    dec0 = L._G["dec"]
    tasks = []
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
            kx, kg = snap(xf, xt), snap(nearest[sp.R_F], nearest[sp.R_T])
            me = next(d for d in ci[r["stamp"]] if d["idx"] == r["j"])
            truth = (me["payload"], me["rr73"])
            others = [(d["payload"], d["rr73"], abs(d["f"] - me["f"])) for d in ci[r["stamp"]] if d["idx"] != r["j"] and d["payload"] is not None]
            rr = dict(r)
            rr["snr"] = r["snr"]
            tasks.append(("P46", rr, wav_dir, truth, others, [("X", kx[0] * STEP_F, kx[1] * STEP_T), ("F", kg[0] * STEP_F, kg[1] * STEP_T)], True, me["tones"]))
    drawn, info = M.population()
    allt = M.make_tasks(drawn, info, ("ORIG",), dec0)
    for kind, rec, wav_dir, cyc, _conds in allt:
        me = next((d for d in cyc if d["idx"] == rec["j"]), None) if kind != "NOISE" else None
        truth = (me["payload"], me["rr73"]) if (me is not None and me["payload"] is not None) else None
        others = [(d["payload"], d["rr73"], abs(d["f"] - me["f"])) for d in cyc if me is not None and d["idx"] != rec["j"] and d["payload"] is not None]
        tasks.append((kind, rec, wav_dir, truth, others, [("P", float(rec["f"]), float(rec["t"]))], False, (me["tones"] if (me is not None and me["tones"] is not None and kind in ("DEC", "K2", "ISO")) else None)))
    return tasks


def run(a):
    os.makedirs(OUT, exist_ok=True)
    tasks = build_tasks()
    if a.limit:
        keep = {}
        tasks = [t for t in tasks if keep.setdefault(t[0], 0) < a.limit and not keep.__setitem__(t[0], keep[t[0]] + 1)]
    t0 = time.time()
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work, tasks, chunksize=1))
    wall = time.time() - t0
    json.dump({"rows": res, "wall_s": wall}, open(os.path.join(OUT, "tb_start_rows%s.json" % a.tag), "w"))
    print("targets", len(res), "wall_s", round(wall, 1), Counter(r["kind"] for r in res))


def timing(n=40):
    """Cost per call of the estimator surface in this Python reference, and the native tier-B call: relative cost of E2 and E3 against the native 41-point grid."""
    L._init()
    M._init2()
    drawn, info = M.population()
    pcms = []
    for r in drawn["DEC"][:n]:
        pcms.append((L.load_pcm(info[r["slice"]]["wav_dir"], r["stamp"]), r["f"], r["t"]))
    res = {}
    grids = {"native_41": FS.DF_GRID, "E3_81": np.round(np.arange(-40, 41) * 0.05, 10), "E2_refine_21": np.round(np.arange(-10, 11) * 0.005, 10), "fine_801": DF_FINE}
    for name, g in grids.items():
        ts = []
        for pcm, f, t in pcms:
            bb = CE.downconvert_decimate(pcm, f)
            t0 = time.perf_counter()
            surface(bb, t, g)
            ts.append(time.perf_counter() - t0)
        res[name] = statistics.median(ts)
    nat = []
    ctx = M.Ctx(None, [], True)
    for pcm, f, t in pcms:
        nat.append(tierb_native(pcm, f, t, ctx).get("cpu", 0))
    out = {"python_surface_median_s": {k: round(v, 5) for k, v in res.items()}, "ratio_to_native_41": {k: round(v / res["native_41"], 2) for k, v in res.items()},
           "E2_python_total_over_native_41": round((res["native_41"] + res["E2_refine_21"]) / res["native_41"], 2), "E3_python_total_over_native_41": round(res["E3_81"] / res["native_41"], 2),
           "native_tierB_call_mean_cpu_s": round(statistics.mean(nat), 5), "n": len(pcms),
           "model_note": "native cf_surface_accumulate cost per df point is the same for every df (ramp over 3 regions + 21 prefix sums), so E3 (81 points) = 1.98x and E2 (41 + 21 refinement points) = 1.51x the native surface cost; the surface's share of a native tier-B call is not separately measurable without src"}
    os.makedirs(OUT, exist_ok=True)
    json.dump(out, open(os.path.join(OUT, "tb_start_timing.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--timing", action="store_true")
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--report", action="store_true")
    ap.add_argument("--limit", type=int, default=0)
    ap.add_argument("--workers", type=int, default=14)
    ap.add_argument("--tag", default="")
    a = ap.parse_args()
    if a.timing:
        timing()
    if a.run:
        run(a)
    if a.report:
        import tb_start_report
        tb_start_report.main(a.tag)


if __name__ == "__main__":
    main()
