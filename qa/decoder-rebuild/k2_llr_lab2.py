#!/usr/bin/env python3
"""K2-LLR-LAB stage 2 (spec arch/k2-llr-lab 1d2402be): L3 (position), L4 (LLR shape), L5 (oracle residual), NEIGHBOUR split, NOISE best-of-5 control.
QA tooling: no src/ or native/ change. Python coherent reference (C3: rho = 1.0000 against native V3 on 59 DEC; est equal 59/59) evaluates V3 and the four sets AS-IS at any (F, T).

  python -I k2_llr_lab2.py --time N            time N targets (ORIG only)
  python -I k2_llr_lab2.py --run [--workers 12] [--limit N]

HK-037 / NFR-021: message text is read only inside cycle_info(); it returns tones (bytes), payload bit tuples and numbers, held in memory, never printed or written.
Outputs (numbers only) go to D:\\Projects\\claude\\_qa-scratch\\k2-llr-lab\\ (kept)."""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
os.environ.setdefault("OPENBLAS_NUM_THREADS", "1")
os.environ.setdefault("MKL_NUM_THREADS", "1")
import argparse
import ctypes as C
import json
import random
import statistics
import sys
import time
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import k2_llr_lab as L  # noqa: E402
import ms_metrics as MM  # noqa: E402
import coherent_extract as CE  # noqa: E402
import fine_sync as FS  # noqa: E402

CG, sp, OUT = L.CG, L.sp, L.OUT
# ---- inherited / frozen constants (assertions, not reminders)
NEIGH_HZ = 3.2                                               # spec ruling 2026-11-28: NEIGHBOUR = another WSJT-X decode of the cycle (band reported at 3.2 Hz)
SEARCH_DF = np.arange(-1.0, 1.0001, 0.25)                    # spec L3(c): +-1.0 Hz in 0.25 Hz steps (9)
SEARCH_DT = np.arange(-0.05, 0.0501, 0.01)                   # +-0.05 s in 0.01 s steps (11)
FG_DF = (np.arange(4) - 1.5) * (6.25 / 4)                    # L3(b): the 4x4 FINE-GRID sub-lattice (freq_osr 4: 1.5625 Hz, time_osr 4: 0.04 s), centred on the grid position
FG_DT = (np.arange(4) - 1.5) * (0.16 / 4)
ORES_HZ = 60.0
GRAY_MAP = list(CE.GRAY_MAP)
DATA_IDX = list(CE.DATA_SYM_IDX)
CLIP_SIGMAS = (2.0, 3.0)
assert len(SEARCH_DF) * len(SEARCH_DT) == 99 and len(FG_DF) * len(FG_DT) == 16 and GRAY_MAP == [0, 1, 3, 2, 5, 6, 4, 7] and len(DATA_IDX) == 58
TEXT, NEIGH, FALSE, UNKNOWN = 1, 2, 4, 8


# --------------------------------------------------------------------------------------------- reading function (HK-037)
def cycle_info(allp, stamps, dec):
    """-> {stamp: [ {idx, f, dt, snr, tones(bytes|None), payload(tuple|None), rr73(bool)} ]}  Text is encoded and dropped here."""
    want = set(stamps)
    out = {s: [] for s in want}
    cnt = defaultdict(int)
    dll = dec.dll
    with open(allp, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            s = line[:13]
            if s not in want:
                continue
            f = [x for x in line.split(" ") if x]
            if len(f) < 8 or f[2] != "Rx" or f[3] != "FT8":
                continue
            try:
                snr, dt, fr = int(f[4]), float(f[5]), int(f[6])
            except ValueError:
                continue
            j = cnt[s]
            cnt[s] += 1
            text = " ".join(f[7:]).strip()
            buf = (C.c_uint8 * 79)()
            rc = dll.ft8_encode_message(text.encode("ascii", errors="replace"), buf, 79)
            tones = bytes(buf) if rc == 79 else None
            cw = dec.true_codeword(text) if tones is not None else None
            out[s].append({"idx": j, "f": fr, "dt": dt, "snr": snr, "tones": tones, "payload": tuple(int(b) for b in cw[:CG.PAYLOAD_BITS]) if cw is not None else None,
                           "rr73": text.split()[-1:] == ["RR73"]})
    return out


# --------------------------------------------------------------------------------------------- Python reference at any position
def v3_from_X(X):
    v3 = np.zeros(174)
    for k, sym in enumerate(DATA_IDX):
        b0 = 3 * k
        v3[b0:b0 + 3] = CE._order1_llr(X, sym)
        for other in (sym - 1, sym + 1):
            if 0 <= other < CE.N_SYM:
                v3[b0:b0 + 3] += CE._order2_llr_contrib(X, sym, other)
        for a, b, c, sp_ in ((sym - 2, sym - 1, sym, 2), (sym - 1, sym, sym + 1, 1), (sym, sym + 1, sym + 2, 0)):
            if 0 <= a < CE.N_SYM and 0 <= c < CE.N_SYM:
                v3[b0:b0 + 3] += CE._order3_llr_contrib(X, a, b, c, sp_)
    return v3


class Pos:
    """X at (F, T) as-is, with the downconversion cached per F."""
    def __init__(self, pcm):
        self.pcm, self.bb = pcm, {}

    def X(self, F, T):
        key = round(float(F), 6)
        if key not in self.bb:
            self.bb[key] = CE.downconvert_decimate(self.pcm, key)
        start = int(round(float(T) * CE.RATE_FINE_HZ)) + CE.TIME_ORIGIN_CORRECTION_SAMPLES_2K
        return CE.correlate_symbols(self.bb[key], start)


def sets_from_X(X, v3=None):
    return {"V3": v3 if v3 is not None else v3_from_X(X), **{n: f(X) for n, f in MM.SETS.items()}}


# --------------------------------------------------------------------------------------------- decoding and classification
class Ctx:
    def __init__(self, truth, others, noise):
        self.truth, self.others, self.noise = truth, others, noise     # truth (payload, rr73) | None ; others [(payload, rr73, dF_to_T)] ; noise: bool

    def cls(self, a91):
        from ldpc_decode_ctypes import a91_to_bits
        got = list(a91_to_bits(bytes(a91), CG.PAYLOAD_BITS))
        if self.noise:
            return FALSE
        if self.truth is None:
            return UNKNOWN
        if L.payload_equal(self.truth, a91):
            return TEXT
        for pl, rr, _d in self.others:
            if L.payload_equal((pl, rr), a91):
                return NEIGH
        return FALSE


def bp_osd(llr):
    """One native call with OSD depth 2: path 0 = BP converged, path 1 = OSD. -> (path, crc_ok, a91, ldpc_errors)."""
    r = L._G["dec"].ldpc_decode_llrs([float(x) for x in llr], max_iters=50, osd_depth=2)
    return r["path"], r["crc_ok"], r["a91"], r["ldpc_errors"], r["rc"]


def bp_unsat(llr):
    r = L._G["dec"].ldpc_decode_llrs([float(x) for x in llr], max_iters=50, osd_depth=-1)
    return r["ldpc_errors"]


class Fam:
    """Per family: class bitmask per column (any attempt), best BP unsat, and the offsets of rescuing attempts."""
    def __init__(self):
        self.bp = 0
        self.osd = 0
        self.rescue = []


def attempt(fam, ctx, llr, meta=None):
    path, crc, a91, _e, rc = bp_osd(llr)
    if rc != 0 or crc != 1 or a91 is None:
        return
    c = ctx.cls(a91)
    if path == 0:
        fam.bp |= c
    fam.osd |= c
    if c == TEXT and meta is not None:
        fam.rescue.append(meta)


# --------------------------------------------------------------------------------------------- the per-target pipeline
def tier_b_est(pcm, f, t):
    est = FS.estimate(pcm, float(f), float(t))
    return f + est["est_df_hz"], FS.anchor_dt_for_step(t, est["dt_step"]), est


def t3_weight(v3, X):
    v = v3.copy()
    w = np.zeros(58)
    for k, sym in enumerate(DATA_IDX):
        p = np.abs(X[sym]) ** 2
        off = np.delete(p, int(np.argmax(p)))
        w[k] = 1.0 / max(float(np.median(off)), 1e-30)
    w /= max(float(np.median(w)), 1e-30)
    for k in range(58):
        v[3 * k:3 * k + 3] *= w[k]
    return v


def t4_erase(v3, X):
    v = v3.copy()
    n = 0
    for k, sym in enumerate(DATA_IDX):
        b = (v[3 * k:3 * k + 3] > 0).astype(int)
        tone = GRAY_MAP[int(b[0]) * 4 + int(b[1]) * 2 + int(b[2])]
        p = np.abs(X[sym]) ** 2
        if np.max(np.delete(p, tone)) > p[tone]:
            v[3 * k:3 * k + 3] = 0.0
            n += 1
    return v, n


def run_condition(pcm, rec, ctx, ws_center, cond, out):
    """All of L3 and L4 on one audio condition. out is filled under keys 'cond|family'."""
    P = Pos(pcm)
    f, t = float(rec["f"]), float(rec["t"])
    fams = defaultdict(Fam)
    # tier B's own estimate (the position L2 measured)
    fe, te, est = tier_b_est(pcm, f, t)
    Xe = P.X(fe, te)
    Se = sets_from_X(Xe)
    out[cond + "|est_v3_unsat"] = bp_unsat(Se["V3"])
    # L3(a) grid as-is
    Xg = P.X(f, t)
    Sg = sets_from_X(Xg)
    for n, v in Sg.items():
        attempt(fams["L3a_V3" if n == "V3" else "L3a_sets"], ctx, v, (0.0, 0.0))
        if n == "V3":
            attempt(fams["L3a_all"], ctx, v, (0.0, 0.0))
        else:
            attempt(fams["L3a_all"], ctx, v, (0.0, 0.0))
    # L3(b) 4x4 FINE-GRID sub-positions
    for df in FG_DF:
        for dt in FG_DT:
            X = P.X(f + df, t + dt)
            S = sets_from_X(X)
            meta = (float(f + df - fe), float(t + dt - te))
            for n, v in S.items():
                attempt(fams["L3b_V3" if n == "V3" else "L3b_sets"], ctx, v, meta)
                attempt(fams["L3b_all"], ctx, v, meta)
    # L3(c) search around the WSJT-X position (NOISE: its own grid position)
    cf, ct = ws_center
    best = (10 ** 9, None)
    for df in SEARCH_DF:
        for dt in SEARCH_DT:
            X = P.X(cf + df, ct + dt)
            v3 = v3_from_X(X)
            S = sets_from_X(X, v3)
            meta = (float(cf + df - fe), float(ct + dt - te))
            u = bp_unsat(v3)
            if u < best[0]:
                best = (u, (cf + df, ct + dt, X, v3))
            for n, v in S.items():
                attempt(fams["L3c_V3" if n == "V3" else "L3c_sets"], ctx, v, meta)
                attempt(fams["L3c_all"], ctx, v, meta)
    out[cond + "|L3c_best_v3_unsat"] = best[0]
    # L4 at tier B's own estimate and at L3(c)'s best-unsat position
    for pos_name, (X, v3, Fp, Tp) in (("est", (Xe, Se["V3"], fe, te)), ("best", (best[1][2], best[1][3], best[1][0], best[1][1]))):
        for sg in CLIP_SIGMAS:
            s = float(np.std(v3))
            attempt(fams["L4_%s_T1_%gs" % (pos_name, sg)], ctx, np.clip(v3, -sg * s, sg * s), (float(Fp - fe), float(Tp - te)))
        cl = _classic(pcm, Fp, Tp)
        if cl is not None:
            a = v3 / max(float(np.std(v3)), 1e-30)
            b = cl / max(float(np.std(cl)), 1e-30)
            attempt(fams["L4_%s_T2" % pos_name], ctx, a + b, (float(Fp - fe), float(Tp - te)))
        attempt(fams["L4_%s_T3" % pos_name], ctx, t3_weight(v3, X), (float(Fp - fe), float(Tp - te)))
        v4, n_er = t4_erase(v3, X)
        out[cond + "|T4_erased_" + pos_name] = n_er
        attempt(fams["L4_%s_T4" % pos_name], ctx, v4, (float(Fp - fe), float(Tp - te)))
    for k, fam in fams.items():
        out[cond + "|" + k] = {"bp": fam.bp, "osd": fam.osd, "dist": min((abs(m[0]) + abs(m[1]) / 0.1 for m in fam.rescue), default=None) if fam.rescue else None}
    # L1 (native, tier B as lean runs it) on this condition
    r = L.l1(pcm, f, t, None)
    out[cond + "|L1"] = {"v3_unsat": r.get("v3_unsat"), "best5_unsat": r.get("best5_unsat"), "any_crc": r.get("any_crc")}
    if not r.get("fault") and r.get("any_crc") and not ctx.noise:
        # classify via the native walk outcome: re-run to get the payload class
        out[cond + "|L1"]["cls"] = _l1_class(pcm, f, t, ctx)


def _l1_class(pcm, f, t, ctx):
    res = L.B1.SetsResult()
    raw = (C.c_double * 870)()
    L._G["dll"].ft8_coherent_fallback_sets_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), L.PCM_LEN, float(f), float(t), 0, C.byref(res), raw)
    c = 0
    for o in [res.v3] + list(res.sets):
        if o.bp_rc == 0 and o.bp_crc_ok == 1:
            c |= ctx.cls(o.a91)
    return c


def _classic(pcm, F, T):
    """The classic-A proxy: ft8_extract_llrs_at (classic's waterfall, no FINE-GRID/THIN) at (F, T)."""
    out = (C.c_float * 174)()
    rc = L._G["dll"].ft8_extract_llrs_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), L.PCM_LEN, C.c_float(F), C.c_float(T), out)
    return np.asarray(list(out), dtype=np.float64) if rc == 0 else None


def residual(pcm, fits):
    """ORES: ORIG minus every given WSJT-X decode (tones, dt, freq), fitted with the product fitter, sequential float32 subtraction (as sc_build.subtract_all)."""
    if not fits:
        return pcm
    d = L._G["dll"]
    re_, im_ = np.empty(L.PCM_LEN, np.float32), np.empty(L.PCM_LEN, np.float32)
    fp = C.POINTER(C.c_float)
    assert d.ft8_subfeas_compute_analytic(pcm.ctypes.data_as(fp), re_.ctypes.data_as(fp), im_.ctypes.data_as(fp)) == 0
    res = pcm.copy()
    for tones, dt, fr in fits:
        shat = np.empty(L.PCM_LEN, np.float32)
        t = (C.c_uint8 * 79).from_buffer_copy(tones)
        rc = d.ft8_subfeas_fit_signal(re_.ctypes.data_as(fp), im_.ctypes.data_as(fp), t, C.c_float(dt), C.c_float(fr), shat.ctypes.data_as(fp), None)
        if rc in (0, -3):
            res -= shat
    return res


def _init2():
    L._init()
    d = L._G["dll"]
    fp = C.POINTER(C.c_float)
    d.ft8_extract_llrs_at.restype = C.c_int
    d.ft8_extract_llrs_at.argtypes = [fp, C.c_int, C.c_float, C.c_float, fp]
    d.ft8_subfeas_compute_analytic.restype = C.c_int
    d.ft8_subfeas_compute_analytic.argtypes = [fp, fp, fp]
    d.ft8_subfeas_fit_signal.restype = C.c_int
    d.ft8_subfeas_fit_signal.argtypes = [fp, fp, C.POINTER(C.c_uint8), C.c_float, C.c_float, fp, C.c_void_p]
    d.ft8_subfeas_pool_configure.restype = None
    d.ft8_subfeas_pool_configure.argtypes = [C.c_int]
    d.ft8_subfeas_pool_configure(1)


def work2(task):
    kind, rec, wav_dir, cyc, conds = task
    if "dec" not in L._G:
        _init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    off = rec.get("off", 0.68)
    dec_list = cyc
    me = None
    if kind != "NOISE":
        me = next((d for d in dec_list if d["idx"] == rec["j"]), None)
    others = []
    if me is not None:
        others = [(d["payload"], d["rr73"], abs(d["f"] - me["f"])) for d in dec_list if d["idx"] != rec["j"] and d["payload"] is not None]
    truth = (me["payload"], me["rr73"]) if (me is not None and me["payload"] is not None) else None
    ctx = Ctx(truth, others, kind == "NOISE")
    ws_center = (rec["f"], rec["t"]) if kind == "NOISE" else (rec["ws_f"], rec["ws_t"])
    out = {"kind": kind, "slice": rec["slice"], "stamp": rec["stamp"], "has_truth": truth is not None}
    for k in ("snr", "ddf", "n_snr", "round", "min_round"):
        if k in rec:
            out[k] = rec[k]
    t0 = time.process_time()
    if "ORIG" in conds:
        run_condition(pcm, rec, ctx, ws_center, "ORIG", out)
    out["cpu_orig"] = time.process_time() - t0
    if "ORES" in conds:
        if kind == "NOISE":
            fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in dec_list if d["tones"] is not None and abs(d["f"] - rec["f"]) <= ORES_HZ]
            nf = sum(1 for d in dec_list if abs(d["f"] - rec["f"]) <= ORES_HZ)
        else:
            fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in dec_list if d["tones"] is not None and d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= ORES_HZ]
            nf = sum(1 for d in dec_list if d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= ORES_HZ)
        out["ores_fits"], out["ores_neigh_total"] = len(fits), nf
        res = residual(pcm, fits)
        run_condition(res, rec, ctx, ws_center, "ORES", out)
    return out


# --------------------------------------------------------------------------------------------- driver
def population(limit=None, per_kind=None):
    pop, info = L.build_population()
    drawn = L.draw(pop)
    if per_kind:
        rnd = random.Random(L.SEED)
        drawn = {k: rnd.sample(v, min(per_kind, len(v))) for k, v in drawn.items()}
    for k in drawn:
        for r in drawn[k]:
            r["off"] = info[r["slice"]]["off_median"]
    return drawn, info


def make_tasks(drawn, info, conds, dec):
    tasks = []
    cyc_cache = {}
    for kind in ("K2", "ISO", "DEC", "NOISE"):
        for name in L.EXPECT_K2:
            part = [r for r in drawn[kind] if r["slice"] == name]
            if not part:
                continue
            allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
            ci = cycle_info(allp, {r["stamp"] for r in part}, dec)
            for r in part:
                tasks.append((kind, r, info[name]["wav_dir"], ci[r["stamp"]], conds))
    return tasks


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--time", type=int, default=0)
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--per-kind", type=int, default=0)
    ap.add_argument("--workers", type=int, default=12)
    ap.add_argument("--conds", default="ORIG,ORES")
    ap.add_argument("--tag", default="stage2")
    ap.add_argument("--report", default="")
    a = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    if a.report:
        report_main(a.report)
        return
    drawn, info = population(per_kind=a.per_kind or (a.time or None))
    dec = L.LdpcDecodeLLRs(L.DLL, verify=True, expected_sha256=L.DLL_PIN, expected_shim_version=L._shim(), check_version=True)
    tasks = make_tasks(drawn, info, tuple(a.conds.split(",")), dec)
    t0 = time.time()
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work2, tasks, chunksize=1))
    wall = time.time() - t0
    json.dump(res, open(os.path.join(OUT, "%s_rows.json" % a.tag), "w"))
    cpu = defaultdict(list)
    for r in res:
        cpu[r["kind"]].append(r["cpu_orig"])
    print("targets", len(res), "wall_s", round(wall, 1), {k: round(statistics.mean(v), 2) for k, v in cpu.items()})


# --------------------------------------------------------------------------------------------- report
def _q(v):
    v = sorted(v)
    return {"n": len(v), "p25": v[int(.25 * (len(v) - 1))], "median": v[len(v) // 2], "p75": v[int(.75 * (len(v) - 1))]} if v else None


def report(res, info, l1_rows):
    """Table A and the controls. Numbers only."""
    rep = {}
    by = defaultdict(list)
    for r in res:
        by[r["kind"]].append(r)
    fam_keys = sorted({k.split("|", 1)[1] for r in res for k in r if "|" in k and isinstance(r[k], dict) and "bp" in r[k]})
    conds = sorted({k.split("|", 1)[0] for r in res for k in r if "|" in k})
    cyc = sum(i["cycles"] for i in info.values())
    cand = sum(i["kept_failed_cands"] for i in info.values())
    rep["n"] = {k: len(v) for k, v in by.items()}
    rep["n_truth"] = {k: sum(1 for r in v if r["has_truth"]) for k, v in by.items()}
    tabA = {}
    for cond in conds:
        for fam in fam_keys:
            key = cond + "|" + fam
            row = {}
            for kind in ("K2", "ISO", "DEC"):
                v = [r for r in by[kind] if key in r]
                tv = [r for r in v if r["has_truth"]]
                nt = [r for r in v if not r["has_truth"]]
                for col in ("bp", "osd"):
                    row["%s_%s" % (kind, col)] = {"n_truth": len(tv), "RESCUED": sum(1 for r in tv if r[key][col] & TEXT), "NEIGHBOUR": sum(1 for r in tv if r[key][col] & NEIGH),
                                                  "FALSE_T": sum(1 for r in tv if r[key][col] & FALSE), "UNKNOWN": sum(1 for r in nt if r[key][col] & UNKNOWN), "n_no_truth": len(nt)}
            nz = [r for r in by["NOISE"] if key in r]
            for col in ("bp", "osd"):
                row["NOISE_%s" % col] = {"n": len(nz), "FALSE_N": sum(1 for r in nz if r[key][col] & FALSE)}
            tabA[key] = row
    rep["tableA"] = tabA
    rule = {}
    for key, row in tabA.items():
        if not key.startswith("ORIG|"):
            continue
        for col in ("bp", "osd"):
            resc, ft, fn = row["K2_" + col]["RESCUED"], row["K2_" + col]["FALSE_T"], row["NOISE_" + col]["FALSE_N"]
            n_noise = max(1, row["NOISE_" + col]["n"])
            proj_false = fn / n_noise * cand / cyc
            proj_gain = resc / cyc
            rule[key + "|" + col] = {"RESCUED": resc, "i_resc>=65": resc >= 65, "FALSE_N": fn, "proj_false_per_cycle": round(proj_false, 3), "proj_gain_per_cycle": round(proj_gain, 3),
                                     "ii_false<=0.1gain": proj_false <= 0.1 * proj_gain, "FALSE_T": ft, "iii_falseT<=0.1resc": ft <= 0.1 * resc,
                                     "BUILD_CANDIDATE": bool(resc >= 65 and proj_false <= 0.1 * proj_gain and ft <= 0.1 * resc)}
    rep["reading_rule"] = rule
    bands = (("<3.2", 0, 3.2), ("3.2-6.4", 3.2, 6.4), ("6.4-12.5", 6.4, 12.5), ("12.5-25", 12.5, 25), ("25-50", 25, 50.01))
    rep["L3_by_dF"] = {}
    for key in tabA:
        if "|L3" not in key:
            continue
        sel = lambda lo, hi: [r for r in by["K2"] if r["has_truth"] and lo <= r["ddf"] < hi and key in r]
        rep["L3_by_dF"][key] = {nm: {"n": len(sel(lo, hi)), "RESCUED_bp": sum(1 for r in sel(lo, hi) if r[key]["bp"] & TEXT), "RESCUED_osd": sum(1 for r in sel(lo, hi) if r[key]["osd"] & TEXT)}
                                for nm, lo, hi in bands}
    rep["rescue_dist"] = {}
    for key in tabA:
        d = [r[key]["dist"] for k in ("K2", "ISO") for r in by[k] if key in r and r[key].get("dist") is not None]
        if d:
            rep["rescue_dist"][key] = {"n": len(d), "median": round(statistics.median(d), 2), "p90": round(sorted(d)[int(0.9 * (len(d) - 1))], 2)}
    rep["unsat"] = {}
    for cond in conds:
        for kind in ("K2", "ISO", "DEC", "NOISE"):
            v = [r for r in by[kind] if cond + "|L3c_best_v3_unsat" in r]
            rep["unsat"][cond + "|" + kind] = {"est_v3": _q([r[cond + "|est_v3_unsat"] for r in v]), "L3c_best_v3": _q([r[cond + "|L3c_best_v3_unsat"] for r in v]),
                                               "L1_v3": _q([r[cond + "|L1"]["v3_unsat"] for r in v if r[cond + "|L1"]["v3_unsat"] is not None]),
                                               "L1_best5": _q([r[cond + "|L1"]["best5_unsat"] for r in v if r[cond + "|L1"]["best5_unsat"] is not None])}
    nz = [r for r in l1_rows if r["kind"] == "NOISE" and not r["fault"]]
    k2 = [r for r in l1_rows if r["kind"] == "K2" and not r["fault"]]
    rep["noise_control"] = {"n_noise": len(nz), "v3": _q([r["v3_unsat"] for r in nz]), "best5": _q([r["best5_unsat"] for r in nz]),
                            "median_gap": statistics.median(r["v3_unsat"] - r["best5_unsat"] for r in nz),
                            "share_best5_le6_noise": round(100 * sum(1 for r in nz if r["best5_unsat"] <= 6) / len(nz), 1),
                            "share_best5_le6_K2": round(100 * sum(1 for r in k2 if r["best5_unsat"] <= 6) / len(k2), 1),
                            "K2_median_gap": statistics.median(r["v3_unsat"] - r["best5_unsat"] for r in k2)}
    rep["ores"] = {k: {"fits_median": statistics.median(r.get("ores_fits", 0) for r in v), "neigh_total_median": statistics.median(r.get("ores_neigh_total", 0) for r in v),
                       "unpackable_share": round(1 - sum(r.get("ores_fits", 0) for r in v) / max(1, sum(r.get("ores_neigh_total", 0) for r in v)), 3)}
                   for k, v in by.items() if v and "ores_fits" in v[0]}
    rep["T4_erased_median"] = {c + "|" + k: statistics.median(r[c + "|T4_erased_est"] for r in v) for c in conds for k, v in by.items() if v and (c + "|T4_erased_est") in v[0]}
    rep["cpu_orig_mean_s"] = {k: round(statistics.mean(r["cpu_orig"] for r in v), 2) for k, v in by.items() if v}
    return rep


def report_main(tag):
    res = json.load(open(os.path.join(OUT, "%s_rows.json" % tag)))
    l1 = json.load(open(os.path.join(OUT, "full_l1_rows.json")))
    _drawn, info = population()
    rep = report(res, info, l1)
    json.dump(rep, open(os.path.join(OUT, "%s_report.json" % tag), "w"), indent=1)
    return rep


if __name__ == "__main__":
    main()
