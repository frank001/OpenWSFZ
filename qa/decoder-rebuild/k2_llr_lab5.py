#!/usr/bin/env python3
"""K2-LLR-LAB stage 5 = spec section 6b (arch/k2-llr-lab 26887945): is T weaker than its label (WEAK) or is something else on it (INTERFERED)?
QA tooling: no src/ or native/ change, no build, no replay.

  python -I k2_llr_lab5.py --checks                 C5 (M1 slope), C6 (M2 sees a neighbour), written to OUT\\checks5.json
  python -I k2_llr_lab5.py --run [--per-kind N] [--workers 14] [--tag stage5]   ORIG / ORES / ORES+ : measures M1-M3 and ORES+ rescue (L1, L3c)
  python -I k2_llr_lab5.py --report TAG             classification, tables (reads stage2_rows.json for the ORES rescue reference)

Measures are decode-free: per-symbol tone power X[79,8] from the Python reference (C3-validated against native V3, rho 1.0000) at the §7 best oracle position
(99 positions around WSJT-X's, best by the mean energy fraction of T's TRUE tone), with T's true tones.  S_k = power in T's true tone, O_k = mean power of the 7 others,
F = cycle floor = 20th percentile of all symbol-bin powers over 200-2800 Hz (measured in the SAME X units, on ORIG audio, 52 downconversions per cycle), floor_local = median over bins 50-100 Hz either side.
HK-037 / NFR-021: message text is read ONLY in cycle_info() (K2 lab), lean_cycle() and repeat_info(); they return tones / numbers / booleans held in memory, never printed or written.
Every inherited constant is an ASSERTION."""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import argparse
import json
import statistics
import sys
import time
from collections import defaultdict
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import k2_llr_lab2 as M  # noqa: E402
L = M.L
sp, OUT, CG = L.sp, L.OUT, L.CG
sys.path.insert(0, os.path.join(L.RS, "synth"))
sys.path.insert(0, L.RS)
from synth import modulator as MOD  # noqa: E402

# ---- constants (assertions)
FLOOR_PCT = 20
BAND_LO_HZ, BAND_HI_HZ = 200.0, 2800.0
FLOOR_F0 = np.arange(52) * 50.0 + BAND_LO_HZ                # 52 calls x 8 tone bins x 6.25 Hz = 2600 Hz = 200..2800
FLOOR_T = 0.7                                               # the decoder's T convention, near a typical start; the floor is a noise statistic and does not depend on it
LOCAL_LO_HZ, LOCAL_HI_HZ = 50.0, 100.0
THIRDS = ((0, 26), (26, 53), (53, 79))
BANDS = (("ge-10", -10, 1e9), ("-10..-15", -15, -10), ("-15..-20", -20, -15), ("lt-20", -1e9, -20))   # lower bound inclusive
C5_LEVELS, C5_PER_LEVEL, C5_SLOPE = (-20, -15, -10, -5, 0), 20, (0.9, 1.1)
C6_LEVELS, C6_N, C6_TOL_DB, C6_OFFSET_HZ = (-6, -3, 0), 100, 1.5, 12.5
C8_TOL_DB = 1.5
FS_HZ, SLOT_S = 12000, 15.0
NOISE_BW_RATIO = 2500.0 / (FS_HZ / 2.0)
SYN_TEXT = "Q1ZZZ Q2YYY JO33"                              # NFR-021: Q-prefix synthetic
assert len(FLOOR_F0) * 8 * 6.25 == BAND_HI_HZ - BAND_LO_HZ and sum(b - a for a, b in THIRDS) == 79
assert (C5_SLOPE, C6_TOL_DB, C8_TOL_DB, C6_OFFSET_HZ) == ((0.9, 1.1), 1.5, 1.5, 12.5) and M.ORES_HZ == 60.0 and M.NEIGH_HZ == 3.2
AR79 = np.arange(79)


def band_of(snr):
    for nm, lo, hi in BANDS:
        if lo <= snr < hi:
            return nm
    return None


# --------------------------------------------------------------------------------------------- floors and measures
def floor_grid(pcm):
    """P[416, 79]: symbol-bin powers (X units) over 200-2800 Hz on the given audio, symbols aligned at FLOOR_T."""
    P = M.Pos(pcm)
    rows = []
    for f0 in FLOOR_F0:
        E = np.abs(P.X(float(f0), FLOOR_T)) ** 2             # [79, 8]
        rows.append(E.T)                                    # 8 bins, 79 symbols
    return np.concatenate(rows, axis=0)                     # [416, 79], bin b at 200 + 6.25 b


def floors(G, f_t):
    F = float(np.percentile(G, FLOOR_PCT))
    b = (np.arange(G.shape[0]) * 6.25 + BAND_LO_HZ)
    sel = ((b >= f_t - LOCAL_HI_HZ) & (b <= f_t - LOCAL_LO_HZ)) | ((b >= f_t + LOCAL_LO_HZ) & (b <= f_t + LOCAL_HI_HZ))
    Floc = float(np.median(G[sel])) if sel.sum() > 8 else F
    return F, Floc


def best_E(P, tones, cf, ct):
    """The §7 argmax: of the 99 positions around (cf, ct), the one with the highest mean energy fraction of T's true tone. -> (E[79,8], df, dt, mean_frac)."""
    best = None
    for df in M.SEARCH_DF:
        for dt in M.SEARCH_DT:
            E = np.abs(P.X(cf + df, ct + dt)) ** 2
            frac = E[AR79, tones] / np.maximum(E.sum(axis=1), 1e-30)
            m = float(frac.mean())
            if best is None or m > best[3]:
                best = (E, float(df), float(dt), m)
    return best


def split_SO(E, tones):
    S = E[AR79, tones]
    O = (E.sum(axis=1) - S) / 7.0
    return S, O


def stats_SO(S, O, F):
    """M1 (uncalibrated), M2, M3 from S, O, floor F. None where undefined."""
    sig = float(np.mean(S - F))
    out = {"sig": sig}
    out["snr_raw"] = float(10 * np.log10(sig / F)) if sig > 0 and F > 0 else None
    ip = float(np.mean(np.maximum(O - F, 0)))
    out["IS"] = float(10 * np.log10(ip / sig)) if sig > 0 and ip > 0 else None
    gt = O > S
    out["gt"] = float(gt.mean())
    out["gt3"] = [float(gt[a:b].mean()) for a, b in THIRDS]
    return out


def measure(P, tones_b, cf, ct, G, f_t):
    tones = np.frombuffer(tones_b, dtype=np.uint8).astype(int)
    E, df, dt, m = best_E(P, tones, cf, ct)
    S, O = split_SO(E, tones)
    F, Floc = floors(G, f_t)
    out = stats_SO(S, O, F)
    loc = stats_SO(S, O, Floc)
    out.update({"snr_raw_loc": loc["snr_raw"], "IS_loc": loc["IS"], "F": F, "Floc": Floc, "pos": [df, dt], "frac": m,
                "S": [float("%.5g" % x) for x in S], "O": [float("%.5g" % x) for x in O]})
    return out


# --------------------------------------------------------------------------------------------- lean's published results (HK-037: text read here only)
def lean_cycle(nc_path, stamps, dec):
    """-> {stamp: [ {f, dt, snr, tones(bytes|None)} ]}  nc.tsv: stamp, batch, matched, freq, dt, snr, ..., text at column 10. Text is encoded and dropped here."""
    want = set(stamps)
    out = {s: [] for s in want}
    dll = dec.dll
    with open(nc_path, newline="", encoding="utf-8") as fh:
        for ln in fh:
            p = ln.rstrip("\n").split("\t")
            if len(p) < 11 or p[0] not in want:
                continue
            buf = (L.C.c_uint8 * 79)()
            rc = dll.ft8_encode_message(p[10].strip().encode("ascii", errors="replace"), buf, 79)
            out[p[0]].append({"f": float(p[3]), "dt": float(p[4]), "snr": int(float(p[5])), "tones": bytes(buf) if rc == 79 else None})
    return out


def refine_lean(lean_by_stamp, probe_rows, delta):                 # delta here = WSJT-X-minus-lean DT median PLUS the slice offset (nc DT -> decoder time)
    """nc.tsv carries f in whole Hz and DT in 0.1 s. Replace each by the position of the nearest PUBLISHED probe row of the same cycle (|dF| <= 1.5 Hz, |dt - (nc dt + delta)| <= 0.15 s),
    each probe row used once. Sets ln['t'] (decoder convention) and ln['f']; unmatched keep nc's values (t = dt + delta + off added later). -> (matched, total)."""
    n_m = n_t = 0
    for s, lns in lean_by_stamp.items():
        rows = [r for r in probe_rows.get(s, []) if r[sp.R_KIND] == sp.KIND_CAND and r[sp.R_OUT] in sp.PUBLISHED]
        used = set()
        for ln in lns:
            n_t += 1
            best = None
            for i, r in enumerate(rows):
                if i in used:
                    continue
                df, dtt = abs(r[sp.R_F] - ln["f"]), abs(r[sp.R_T] - (ln["dt"] + delta))
                if df <= 1.5 and dtt <= 0.15 and (best is None or (df, dtt) < best[0]):
                    best = ((df, dtt), i)
            if best is not None:
                used.add(best[1])
                ln["f"], ln["t"] = float(rows[best[1]][sp.R_F]), float(rows[best[1]][sp.R_T])
                n_m += 1
    return n_m, n_t


def lean_delta(cyc_by_stamp, lean_by_stamp):
    """Median of (WSJT-X DT - lean DT) over lean results whose tones equal a WSJT-X decode within 3.2 Hz. -> (median, p10, p90, n)."""
    d = []
    for s, ws in cyc_by_stamp.items():
        for ln in lean_by_stamp.get(s, []):
            if ln["tones"] is None:
                continue
            for w in ws:
                if w["tones"] == ln["tones"] and abs(w["f"] - ln["f"]) <= M.NEIGH_HZ:
                    d.append(w["dt"] - ln["dt"])
                    break
    d.sort()
    return (statistics.median(d), d[int(.1 * (len(d) - 1))], d[int(.9 * (len(d) - 1))], len(d)) if d else (0.0, 0.0, 0.0, 0)


def extras_for(rec, kind, me, cyc, lean, delta, off):
    """Lean results to remove in ORES+: within +-60 Hz of T (NOISE: of its candidate), not already a WSJT-X decode removed in ORES (same tones, |dF| <= 3.2 Hz), never T's own tones.
    -> (list of (tones, t, f), n_unpackable)."""
    centre = rec["f"] if kind == "NOISE" else rec["ws_f"]
    t_tones = me["tones"] if me is not None else None
    fits, unp = [], 0
    for ln in lean:
        if abs(ln["f"] - centre) > M.ORES_HZ:
            continue
        if ln["tones"] is None:
            unp += 1
            continue
        if t_tones is not None and ln["tones"] == t_tones:
            continue
        if any(w["tones"] == ln["tones"] and abs(w["f"] - ln["f"]) <= M.NEIGH_HZ and (kind == "NOISE" or w["idx"] != rec["j"]) for w in cyc if w["tones"] is not None):
            continue
        if any(x[0] == ln["tones"] and abs(x[2] - ln["f"]) <= M.NEIGH_HZ for x in fits):
            continue
        fits.append((ln["tones"], ln["t"] if "t" in ln else ln["dt"] + delta + off, float(ln["f"])))
    return fits, unp


# --------------------------------------------------------------------------------------------- per-target work
_FL = {}


def cycle_G(wav_dir, stamp, pcm):
    key = (wav_dir, stamp)
    if key not in _FL:
        if len(_FL) > 6:
            _FL.clear()
        _FL[key] = floor_grid(pcm)
    return _FL[key]


def rescue_cond(P, pcm, rec, ctx, ws_center, out, cond):
    """L1 (native tier B) and L3(c) (V3 / sets / all) on one audio condition, as stage 2 ran them. Position tag None."""
    cf, ct = ws_center
    fams = defaultdict(M.Fam)
    for df in M.SEARCH_DF:
        for dt in M.SEARCH_DT:
            X = P.X(cf + df, ct + dt)
            v3 = M.v3_from_X(X)
            S = M.sets_from_X(X, v3)
            for n, v in S.items():
                M.attempt(fams["L3c_V3" if n == "V3" else "L3c_sets"], ctx, v, (0.0, 0.0))
                M.attempt(fams["L3c_all"], ctx, v, (0.0, 0.0))
    for k, fam in fams.items():
        out[cond + "|" + k] = {"bp": fam.bp, "osd": fam.osd}
    f, t = float(rec["f"]), float(rec["t"])
    r = L.l1(pcm, f, t, None)
    out[cond + "|L1"] = {"v3_unsat": r.get("v3_unsat"), "best5_unsat": r.get("best5_unsat"), "any_crc": r.get("any_crc")}
    if not r.get("fault") and r.get("any_crc") and not ctx.noise:
        out[cond + "|L1"]["cls"] = M._l1_class(pcm, f, t, ctx)


def work5(task):
    kind, rec, wav_dir, cyc, lean, delta, do_rescue = task
    if "dec" not in L._G:
        M._init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    off = rec.get("off", 0.68)
    noise = kind == "NOISE"
    me = None if noise else next((d for d in cyc if d["idx"] == rec["j"]), None)
    truth = (me["payload"], me["rr73"]) if (me is not None and me["payload"] is not None) else None
    others = [(d["payload"], d["rr73"], abs(d["f"] - me["f"])) for d in cyc if me is not None and d["idx"] != rec["j"] and d["payload"] is not None]
    ctx = M.Ctx(truth, others, noise)
    ws_center = (rec["f"], rec["t"]) if noise else (rec["ws_f"], rec["ws_t"])
    out = {"kind": kind, "slice": rec["slice"], "stamp": rec["stamp"], "j": rec.get("j"), "has_truth": truth is not None, "has_tones": bool(me is not None and me["tones"] is not None)}
    for k in ("snr", "ddf", "n_snr", "round"):
        if k in rec:
            out[k] = rec[k]
    if noise:
        fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and abs(d["f"] - rec["f"]) <= M.ORES_HZ]
        nf = sum(1 for d in cyc if abs(d["f"] - rec["f"]) <= M.ORES_HZ)
    else:
        fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= M.ORES_HZ]
        nf = sum(1 for d in cyc if d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= M.ORES_HZ)
    out["ores_fits"], out["ores_neigh_total"] = len(fits), nf
    extras, unp = extras_for(rec, kind, me, cyc, lean, delta, off)
    out["n_extra"], out["n_extra_unpackable"] = len(extras), unp
    res = M.residual(pcm, fits)
    resp = M.residual(pcm, fits + extras)
    out["c7_nothing_extra"] = (len(extras) == 0)
    out["c7_equal"] = bool(np.array_equal(res, resp)) if not extras else None
    if out["has_tones"]:
        G = cycle_G(wav_dir, rec["stamp"], pcm)               # floors from ORIG audio, same for every condition
        for cond, pc in (("ORIG", pcm), ("ORES", res), ("ORES+", resp)):
            P = M.Pos(pc)
            out["m|" + cond] = measure(P, me["tones"], rec["ws_f"], rec["ws_t"], G, rec["ws_f"])
    if do_rescue:
        rescue_cond(M.Pos(resp), resp, rec, ctx, ws_center, out, "ORES+")
    return out


# --------------------------------------------------------------------------------------------- driver
def build_tasks(drawn, info, dec, do_rescue):
    tasks = []
    meta = {}
    for name in L.EXPECT_K2:
        allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
        ncp = os.path.join(sp.SC, "lc-base", "runs", "fgF_%s_L_n%d" % (name, sp.SL[name][0]), "nc.tsv")
        stamps = set()
        for kind in ("K2", "ISO", "DEC", "NOISE"):
            stamps |= {r["stamp"] for r in drawn[kind] if r["slice"] == name}
        ci = M.cycle_info(allp, stamps, dec)
        lc = lean_cycle(ncp, stamps, dec)
        med, p10, p90, n = lean_delta(ci, lc)
        prb, _ov = sp.load_probe(os.path.join(sp.SC, "lc-base", "runs", "fgF_%s_L_n%d" % (name, sp.SL[name][0]), "probe.tsv"))
        n_ref, n_lean = refine_lean(lc, prb, med + info[name]["off_median"])
        meta[name] = {"lean_refined": n_ref, "lean_total": n_lean, "lean_dt_delta_median": med, "p10": p10, "p90": p90, "pairs": n, "off_median": info[name]["off_median"], "cycles": len(stamps)}
        delta = med                                              # lean_t = lean_dt + (WSJT-X dt - lean dt) + off
        for kind in ("K2", "ISO", "DEC", "NOISE"):
            for r in [x for x in drawn[kind] if x["slice"] == name]:
                tasks.append((kind, r, info[name]["wav_dir"], ci[r["stamp"]], lc[r["stamp"]], delta, do_rescue))
    return tasks, meta


def run(a):
    os.makedirs(OUT, exist_ok=True)
    drawn, info = M.population(per_kind=a.per_kind or None)
    dec = L.LdpcDecodeLLRs(L.DLL, verify=True, expected_sha256=L.DLL_PIN, expected_shim_version=L._shim(), check_version=True)
    kinds = a.kinds.split(",")
    drawn = {k: (v if k in kinds else []) for k, v in drawn.items()}
    tasks, meta = build_tasks(drawn, info, dec, not a.no_rescue)
    t0 = time.time()
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work5, tasks, chunksize=1))
    wall = time.time() - t0
    json.dump({"rows": res, "meta": meta, "wall_s": wall}, open(os.path.join(OUT, "%s_rows.json" % a.tag), "w"))
    print("targets", len(res), "wall_s", round(wall, 1), "meta", json.dumps(meta))


# --------------------------------------------------------------------------------------------- C5 / C6 synthetic checks
def synth_audio(tones, f0, dt, amp):
    return MOD.modulate(list(tones), f0, dt, FS_HZ, SLOT_S, amp).astype(np.float32)


def t_conv_offset():
    """The Pos T convention minus the modulator's dt: scan a clean synthetic."""
    tones = M_tones()
    pcm = synth_audio(tones, 1000.0, 1.0, 0.5)
    P = M.Pos(pcm)
    tn = np.frombuffer(tones, dtype=np.uint8).astype(int)
    best = None
    for T in np.arange(1.0, 2.0, 0.01):
        E = np.abs(P.X(1000.0, T)) ** 2
        m = float((E[AR79, tn] / np.maximum(E.sum(axis=1), 1e-30)).mean())
        if best is None or m > best[0]:
            best = (m, T)
    return best[1] - 1.0, best[0]


def M_tones():
    buf = (L.C.c_uint8 * 79)()
    assert L._G["dll"].ft8_encode_message(SYN_TEXT.encode("ascii"), buf, 79) == 79
    return bytes(buf)


def unit_power(tones_b):
    """X-unit power of the mean tone energy of a unit-amplitude synthetic at its own best position."""
    pcm = synth_audio(tones_b, 1000.0, 1.0, 1.0)
    P = M.Pos(pcm)
    off, _ = t_conv_offset()
    tn = np.frombuffer(tones_b, dtype=np.uint8).astype(int)
    E, df, dt, m = best_E(P, tn, 1000.0, 1.0 + off)
    return float(np.mean(E[AR79, tn])), off


def c5(rng):
    tones_b = M_tones()
    tn = np.frombuffer(tones_b, dtype=np.uint8).astype(int)
    p1, off = unit_power(tones_b)
    sigma = 0.1
    rows = {}
    for lvl in C5_LEVELS:
        A = float(np.sqrt(2 * sigma ** 2 * NOISE_BW_RATIO * 10 ** (lvl / 10.0)))
        vals = []
        for _ in range(C5_PER_LEVEL):
            f0 = float(rng.uniform(500, 2400))
            dt = float(rng.uniform(0.3, 1.8))
            pcm = (rng.normal(0, sigma, int(FS_HZ * SLOT_S)) + synth_audio(tones_b, f0, dt, A)).astype(np.float32)
            G = floor_grid(pcm)
            F, _ = floors(G, f0)
            P = M.Pos(pcm)
            E, df, dtt, m = best_E(P, tn, f0, dt + off)
            S, O = split_SO(E, tn)
            vals.append(stats_SO(S, O, F)["snr_raw"])
        rows[lvl] = vals
    xs = np.array([l for l in C5_LEVELS for _ in range(C5_PER_LEVEL)], float)
    ys = np.array([v if v is not None else np.nan for l in C5_LEVELS for v in rows[l]], float)
    ok = ~np.isnan(ys)
    slope = float(np.polyfit(xs[ok], ys[ok], 1)[0])
    return {"slope": slope, "pass": bool(C5_SLOPE[0] <= slope <= C5_SLOPE[1]), "n_undefined": int((~ok).sum()), "t_conv_offset": off,
            "per_level": {str(l): {"mean": float(np.nanmean([x if x is not None else np.nan for x in rows[l]])), "sd": float(np.nanstd([x if x is not None else np.nan for x in rows[l]]))} for l in C5_LEVELS}}


def c6_work(task):
    rec, wav_dir, cyc, lean, delta, p1, off_conv, lvls = task
    if "dec" not in L._G:
        M._init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    off = rec.get("off", 0.68)
    me = next((d for d in cyc if d["idx"] == rec["j"]), None)
    if me is None or me["tones"] is None:
        return None
    fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= M.ORES_HZ]
    extras, _ = extras_for(rec, "DEC", me, cyc, lean, delta, off)
    resp = M.residual(pcm, fits + extras)
    G = cycle_G(wav_dir, rec["stamp"], pcm)
    F, _ = floors(G, rec["ws_f"])
    tn = np.frombuffer(me["tones"], dtype=np.uint8).astype(int)
    P = M.Pos(resp)
    E, df, dt, m = best_E(P, tn, rec["ws_f"], rec["ws_t"])
    S, O = split_SO(E, tn)
    base = stats_SO(S, O, F)
    if base["sig"] <= 0 or base["IS"] is None:
        return None
    fT, tT = rec["ws_f"] + df, rec["ws_t"] + dt
    dt_mod = tT - off_conv
    if not (0.0 <= dt_mod <= 2.3):
        return None
    synth = np.frombuffer(M_tones(), dtype=np.uint8).astype(int)
    out = {"base_IS": base["IS"], "levels": {}}
    for lvl in lvls:
        pn = base["sig"] * 10 ** (lvl / 10.0)                  # injected per-symbol power in X units, relative to T's measured signal power
        amp = float(np.sqrt(pn / p1))
        inj = (resp + synth_audio(M_tones(), fT + C6_OFFSET_HZ, dt_mod, amp)).astype(np.float32)
        E2, _, _, _ = (lambda PP: (np.abs(PP.X(fT, tT)) ** 2, 0, 0, 0))(M.Pos(inj))      # same position as the base measurement
        S2, O2 = split_SO(E2, tn)
        meas = stats_SO(S2, O2, F)
        Eb = np.abs(M.Pos(resp).X(fT, tT)) ** 2
        Sb, Ob = split_SO(Eb, tn)
        # expected: the injected tones fall in T's window at bin tone_n + 2; add their power incoherently to S or to O
        dS, dO = np.zeros(79), np.zeros(79)
        for k in range(79):
            b = int(synth[k]) + 2
            if 0 <= b <= 7:
                if b == tn[k]:
                    dS[k] += pn
                else:
                    dO[k] += pn / 7.0
        exp = stats_SO(Sb + dS, Ob + dO, F)
        base_b = stats_SO(Sb, Ob, F)
        if meas["IS"] is None or exp["IS"] is None or base_b["IS"] is None:
            continue
        out["levels"][str(lvl)] = {"rise_meas": meas["IS"] - base_b["IS"], "rise_exp": exp["IS"] - base_b["IS"]}
    return out


def c6(a):
    drawn, info = M.population()
    dec = L.LdpcDecodeLLRs(L.DLL, verify=True, expected_sha256=L.DLL_PIN, expected_shim_version=L._shim(), check_version=True)
    L._init()
    M._init2()
    p1, off_conv = unit_power(M_tones())
    sel = {"K2": [], "ISO": [], "NOISE": [], "DEC": drawn["DEC"][:C6_N + 40]}
    tasks, meta = build_tasks(sel, info, dec, False)
    tasks = [(t[1], t[2], t[3], t[4], t[5], p1, off_conv, C6_LEVELS) for t in tasks]
    with ProcessPoolExecutor(a.workers) as ex:
        res = [r for r in ex.map(c6_work, tasks, chunksize=1) if r is not None][:C6_N]
    out = {"n": len(res), "unit_power": p1, "t_conv_offset": off_conv, "levels": {}}
    allpass = True
    for lvl in C6_LEVELS:
        d = [r["levels"][str(lvl)]["rise_meas"] - r["levels"][str(lvl)]["rise_exp"] for r in res if str(lvl) in r["levels"]]
        med = statistics.median(d) if d else None
        mad = statistics.median(abs(x - med) for x in d) if d else None
        ok_share = sum(1 for x in d if abs(x) <= C6_TOL_DB) / len(d) if d else 0
        out["levels"][str(lvl)] = {"n": len(d), "median_err_db": med, "mad_db": mad, "within_tol_share": ok_share,
                                   "rise_exp_median": statistics.median(r["levels"][str(lvl)]["rise_exp"] for r in res if str(lvl) in r["levels"]) if d else None,
                                   "rise_meas_median": statistics.median(r["levels"][str(lvl)]["rise_meas"] for r in res if str(lvl) in r["levels"]) if d else None,
                                   "pass_median": bool(med is not None and abs(med) <= C6_TOL_DB)}
        allpass &= out["levels"][str(lvl)]["pass_median"]
    out["pass"] = bool(allpass)
    return out


def checks(a):
    os.makedirs(OUT, exist_ok=True)
    L._init()
    M._init2()
    rng = np.random.default_rng(20261129)
    res = {"C5": c5(rng)}
    print("C5", json.dumps(res["C5"]))
    res["C6"] = c6(a)
    print("C6", json.dumps(res["C6"]))
    json.dump(res, open(os.path.join(OUT, "checks5.json"), "w"), indent=1)


# --------------------------------------------------------------------------------------------- 6b.5 repeat rate (HK-037: text read here only; booleans and numbers leave)
import datetime  # noqa: E402
import re  # noqa: E402
CALL_RE = re.compile(r"^[A-Z0-9]{1,3}[0-9][A-Z0-9]{0,3}[A-Z](/[A-Z0-9]+)?$|^[A-Z0-9]+/[A-Z0-9]+$")
GRID_RE = re.compile(r"^[A-R]{2}[0-9]{2}([A-X]{2})?$")
REP_STEPS_S = (30, 60)
REP_DF_HZ, REP_CROWD_HZ = 20.0, 50.0
assert REP_STEPS_S == (30, 60) and REP_DF_HZ == 20.0 and REP_CROWD_HZ == 50.0


def _sec(stamp):
    return datetime.datetime.strptime(stamp, "%y%m%d_%H%M%S").replace(tzinfo=datetime.timezone.utc).timestamp()


def _sender(text):
    """The sending call of a standard message, or None (non-standard, hashed, free text). Never leaves this module's reading functions."""
    t = text.split()
    if len(t) < 2 or any("<" in x or "..." in x for x in t):
        return None
    if t[0] == "CQ":
        for x in t[1:]:
            if CALL_RE.match(x) and not GRID_RE.match(x) and any(c.isdigit() for c in x) and any(c.isalpha() for c in x) and len(x) >= 3:
                return x
        return None
    if len(t) >= 3 and CALL_RE.match(t[1]) and CALL_RE.match(t[0]) and not GRID_RE.match(t[1]):
        return t[1]
    return None


def repeat_info(allp, targets):
    """targets: [(stamp, idx, f, snr)]. -> {(stamp, idx): {std, repeat, d_rep, rep_crowded, n_rep}}   HK-037: only booleans / numbers leave."""
    need = {}
    for s, *_ in targets:
        t0 = _sec(s)
        for d in (0,) + tuple(x * sgn for x in REP_STEPS_S for sgn in (1, -1)):
            need[datetime.datetime.fromtimestamp(t0 + d, datetime.timezone.utc).strftime("%y%m%d_%H%M%S")] = t0 + d
    cyc, cnt = defaultdict(list), defaultdict(int)
    with open(allp, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            s = line[:13]
            if s not in need:
                continue
            f = [x for x in line.split(" ") if x]
            if len(f) < 8 or f[2] != "Rx" or f[3] != "FT8":
                continue
            try:
                snr, fr = int(f[4]), int(f[6])
                float(f[5])
            except ValueError:
                continue
            j = cnt[s]
            cnt[s] += 1
            cyc[s].append((j, fr, snr, _sender(" ".join(f[7:]).strip())))
    out = {}
    for s, idx, f0, snr in targets:
        me = next((e for e in cyc.get(s, []) if e[0] == idx), None)
        o = {"std": False, "repeat": False, "d_rep": None, "rep_crowded": None, "n_rep": 0}
        if me is not None and me[3] is not None:
            o["std"] = True
            t0 = _sec(s)
            found = []
            for step in REP_STEPS_S:
                for sgn in (-1, 1):
                    s2 = datetime.datetime.fromtimestamp(t0 + sgn * step, datetime.timezone.utc).strftime("%y%m%d_%H%M%S")
                    for e in cyc.get(s2, []):
                        if e[3] == me[3] and abs(e[1] - me[1]) <= REP_DF_HZ:
                            crowd = any(x is not e and abs(x[1] - e[1]) <= REP_CROWD_HZ for x in cyc[s2])
                            found.append((step, abs(e[1] - me[1]), snr - e[2], crowd))
            if found:
                found.sort()
                o["repeat"], o["n_rep"] = True, len(found)
                o["d_rep"], o["rep_crowded"] = float(found[0][2]), bool(found[0][3])
        out[(s, idx)] = o
    return out


def repeat_run(a):
    drawn, info = M.population()
    rows = []
    for name in L.EXPECT_K2:
        allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
        tg = [(r["stamp"], r["j"], r["ws_f"], r["snr"]) for k in ("K2", "ISO", "DEC") for r in drawn[k] if r["slice"] == name]
        ri = repeat_info(allp, tg)
        for k in ("K2", "ISO", "DEC"):
            for r in drawn[k]:
                if r["slice"] == name:
                    o = ri[(r["stamp"], r["j"])]
                    rows.append({"kind": k, "slice": name, "stamp": r["stamp"], "j": r["j"], "snr": r["snr"], **o})
    json.dump(rows, open(os.path.join(OUT, "stage5_repeat.json"), "w"))
    print("repeat rows", len(rows))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--checks", action="store_true")
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--repeat", action="store_true")
    ap.add_argument("--per-kind", type=int, default=0)
    ap.add_argument("--kinds", default="K2,ISO,DEC,NOISE")
    ap.add_argument("--no-rescue", action="store_true")
    ap.add_argument("--workers", type=int, default=14)
    ap.add_argument("--tag", default="stage5")
    a = ap.parse_args()
    if a.checks:
        checks(a)
    elif a.run:
        run(a)
    elif a.repeat:
        repeat_run(a)


if __name__ == "__main__":
    main()
