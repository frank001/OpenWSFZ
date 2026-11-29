#!/usr/bin/env python3
"""K2-LLR-LAB (spec arch/k2-llr-lab 05beeb7a, docs/decoder-rebuild/spec-k2-llr-lab.md). QA tooling: no src/ or native/ change, no build, no replay.
STAGE 1 (this file, --pilot): population (C4), anchor (C0), L1 on DEC (C1a) / K2 round-0 (C1b) / NOISE (C2), Python reference vs native V3 (C3).

  python -I k2_llr_lab.py --pilot [--n-k2 12] [--n-dec 60] [--n-noise 200] [--workers 12]

HK-037 / NFR-021: message text is read ONLY inside truth_payloads(), which returns 77-bit payload tuples held in memory (never printed, never written).
Every file written holds stamps, indices, positions and numbers only; working files go to D:\\Projects\\claude\\_qa-scratch\\k2-llr-lab\\ (kept).
Every inherited constant is an ASSERTION here."""
from __future__ import annotations

import argparse
import ctypes as C
import hashlib
import json
import os
import random
import statistics
import sys
import time
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.argv, _argv = [sys.argv[0], "fgF"], sys.argv            # sub_probe_analyze reads its tag from argv[1]
sys.path.insert(0, HERE)
import sub_probe_analyze as sp  # noqa: E402
sys.argv = _argv
RS = os.path.join(REPO, "qa", "rr-study")
for sub in ("coh-multiset", "coh-multiset-build", "coh-gain", "gap-locate", "r2-coherent-llr-instrument", "n1-extract-llrs-at-position"):
    sys.path.insert(0, os.path.join(RS, sub))
import ms_run as R  # noqa: E402
import mb_b1 as B1  # noqa: E402
import fine_sync as FS  # noqa: E402
import wavio  # noqa: E402
import comparator as CMP  # noqa: E402
from ldpc_decode_ctypes import LdpcDecodeLLRs  # noqa: E402

CG = R.CG
SEED = 20261128
DLL = os.path.join(sp.SC, "lc-base", "bin_fg", "libft8.dll")
DLL_PIN = "0ef023d55a381db9da5ccd209d4b720f1b902ed1e1e55b9c8ea6cfd114d1d77b"          # fgF's FitProbe binary pin (arm.json: 0ef023d55a381db9)
OUT = os.path.join(sp.SC, "k2-llr-lab")
EXPECT_K2 = {"S40": 317, "H40": 458, "H20": 533}
EXPECT_K2_TOTAL, EXPECT_ISO, N_NOISE, N_DEC = 1308, 334, 2000, 500
PCM_LEN = 180_000
NOISE_HZ, NOISE_S = 20.0, 0.5
B_OK = 5
C1A_MIN, C1B_MIN, C2_MAX, C3_MIN, C0_SPREAD_S = 0.95, 0.90, 2, 0.99, 0.02
assert (SEED, N_NOISE, N_DEC, C1A_MIN, C1B_MIN, C2_MAX, C3_MIN) == (20261128, 2000, 500, 0.95, 0.90, 2, 0.99)
assert sum(EXPECT_K2.values()) == EXPECT_K2_TOTAL == 1308


# --------------------------------------------------------------------------------------------- truth (HK-037: the only function that reads text)
def truth_payloads(allp, wanted, dec):
    """wanted: set of (stamp, idx) with idx = the position among the cycle's valid WSJT-X lines (sp.load_wsjtx's order).
    -> {(stamp, idx): (payload77 tuple, is_rr73)}.  Text is encoded and dropped here."""
    stamps = {s for s, _ in wanted}
    out, cnt = {}, defaultdict(int)
    with open(allp, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            s = line[:13]
            if s not in stamps:
                continue
            f = [x for x in line.split(" ") if x]
            if len(f) < 8 or f[2] != "Rx" or f[3] != "FT8":
                continue
            try:
                int(f[4]); int(f[6]); float(f[5])
            except ValueError:
                continue
            j = cnt[s]
            cnt[s] += 1
            if (s, j) in wanted:
                text = " ".join(f[7:]).strip()
                cw = dec.true_codeword(text)
                if cw is not None:
                    out[(s, j)] = (tuple(int(b) for b in cw[:CG.PAYLOAD_BITS]), text.split()[-1:] == ["RR73"])
    return out


def payload_equal(truth, a91):
    """True iff the decoder's payload equals the truth (CMP's RR73 equivalence kept, as every QA arm)."""
    from ldpc_decode_ctypes import a91_to_bits
    got = list(a91_to_bits(bytes(a91), CG.PAYLOAD_BITS))
    pl, rr = truth
    if tuple(got) == pl:
        return True
    return bool(rr and CMP.payload_match(list(pl), got, "RR73", CG.V_STAR))


# --------------------------------------------------------------------------------------------- population
def build_population():
    """-> (pop dict, per-slice info). Same classification as k2_spar.run (assertion: 317 / 458 / 533)."""
    pop = {"K2": [], "ISO": [], "NOISE": [], "DEC": []}
    info = {}
    for name in ("S40", "H40", "H20"):
        n, folder = sp.SL[name]
        d = sp.SC + r"\lc-base\runs\%s_%s_L_n%d" % ("fgF", name, n)
        sel = json.load(open(os.path.join(d, "sel.json")))
        stamps = list(sel["runs"][sel["run"]]["FULL"])
        allp = os.path.join(sp.ART, folder, "wsjt-x", "ALL.TXT")
        wl = sp.load_wsjtx(allp, stamps)
        M = sp.load_matched(d)
        prb, _ = sp.load_probe(os.path.join(d, "probe.tsv"))
        diffs = sp.calibrate(wl, M, prb)
        off = sorted(diffs)[len(diffs) // 2]
        q = lambda p: sorted(diffs)[int(p * (len(diffs) - 1))]
        info[name] = {"cycles": n, "off_median": off, "off_p10": q(0.1), "off_p90": q(0.9), "off_n": len(diffs), "wav_dir": None}
        gdir = os.path.join(sp.ART, folder, "owsfz", "wav")
        info[name]["wav_dir"] = gdir
        n_kept_failed = 0
        for s in stamps:
            w = wl[s]
            rows = prb.get(s, [])
            ml = M.get(s, set())
            cl = [r for r in rows if r[sp.R_KIND] in (sp.KIND_CAND, 3)]
            cands = [r for r in rows if r[sp.R_KIND] == sp.KIND_CAND]
            n_kept_failed += sum(1 for r in cands if r[sp.R_OUT] in sp.FAILED and r[sp.R_KEPT] == 1)
            for j, (snr, f, dt) in enumerate(w):
                others = [(abs(w[i][1] - f), i) for i in range(len(w)) if i != j]
                crowded = bool(others) and any(dd <= sp.CROWD_HZ for dd, _ in others)
                tt = dt + off
                if j in ml:
                    if crowded:
                        near = [r for r in cands if r[sp.R_ROUND] == 0 and r[sp.R_OUT] == B_OK and abs(r[sp.R_F] - f) <= sp.TOL_HZ and abs(r[sp.R_T] - tt) <= sp.TOL_S
                                and all(abs(r[sp.R_F] - w[i][1]) >= abs(r[sp.R_F] - f) for i, _o in enumerate(w) if i != j)]      # same attribution rule as K2: a row nearer to another WSJT-X decode is that decode's
                        if len(near) == 1:
                            pop["DEC"].append({"slice": name, "stamp": s, "j": j, "snr": snr, "f": near[0][sp.R_F], "t": near[0][sp.R_T], "ws_f": f, "ws_t": tt, "round": 0})
                    continue
                if crowded:
                    ddf, ni = min(others)
                    if ni not in ml:
                        continue
                    nf = w[ni][1]
                    near = [r for r in cl if abs(r[sp.R_F] - f) <= sp.TOL_HZ and abs(r[sp.R_T] - tt) <= sp.TOL_S and abs(r[sp.R_F] - f) <= abs(r[sp.R_F] - nf)]
                else:
                    near = [r for r in cl if abs(r[sp.R_F] - f) <= sp.TOL_HZ and abs(r[sp.R_T] - tt) <= sp.TOL_S]
                k = _classify(near)
                if k != "K2":
                    continue
                fl = [r for r in near if r[sp.R_KIND] == sp.KIND_CAND and r[sp.R_OUT] in sp.FAILED]
                best = min(fl, key=lambda r: (r[sp.R_BUNS] if (r[sp.R_BCODE] == 4 and r[sp.R_BUNS] >= 0) else 999, r[sp.R_ROUND]))
                rec = {"slice": name, "stamp": s, "j": j, "snr": snr, "f": best[sp.R_F], "t": best[sp.R_T], "ws_f": f, "ws_t": tt, "round": best[sp.R_ROUND],
                       "probe_bunsat": best[sp.R_BUNS], "probe_aunsat": best[sp.R_AUNS], "min_round": min(r[sp.R_ROUND] for r in fl)}
                if crowded:
                    rec.update({"n_f": nf, "n_t": w[ni][2] + off, "n_snr": w[ni][0], "ddf": ddf})
                    pop["K2"].append(rec)
                else:
                    pop["ISO"].append(rec)
            for r in cands:
                if r[sp.R_OUT] in sp.FAILED and r[sp.R_KEPT] == 1:
                    if any(abs(r[sp.R_F] - f) <= NOISE_HZ and abs(r[sp.R_T] - (dt + off)) <= NOISE_S for _, f, dt in w):
                        continue
                    if any(x[sp.R_OUT] in sp.PUBLISHED and abs(r[sp.R_F] - x[sp.R_F]) <= NOISE_HZ and abs(r[sp.R_T] - x[sp.R_T]) <= NOISE_S for x in cands):
                        continue
                    pop["NOISE"].append({"slice": name, "stamp": s, "j": -1, "snr": None, "f": r[sp.R_F], "t": r[sp.R_T], "round": r[sp.R_ROUND]})
        info[name]["kept_failed_cands"] = n_kept_failed
    nk = Counter(r["slice"] for r in pop["K2"])
    assert dict(nk) == EXPECT_K2, nk
    assert len(pop["K2"]) == EXPECT_K2_TOTAL
    return pop, info


def _classify(near):
    if any(r[sp.R_KIND] == sp.KIND_CAND and r[sp.R_OUT] in sp.PUBLISHED for r in near): return "K0"
    if any(r[sp.R_KIND] == sp.KIND_CAND and r[sp.R_OUT] in sp.DROPPED for r in near): return "K1"
    if any(r[sp.R_KIND] == sp.KIND_CAND and r[sp.R_OUT] in sp.FAILED for r in near): return "K2"
    return "K3"


def draw(pop):
    rnd = random.Random(SEED)
    out = {}
    for key, n in (("NOISE", N_NOISE), ("DEC", N_DEC)):
        pool = sorted(pop[key], key=lambda r: (r["slice"], r["stamp"], r["f"], r["t"]))
        out[key] = rnd.sample(pool, min(n, len(pool)))
    out["K2"] = sorted(pop["K2"], key=lambda r: (r["slice"], r["stamp"], r["j"]))
    out["ISO"] = sorted(pop["ISO"], key=lambda r: (r["slice"], r["stamp"], r["j"]))
    return out


# --------------------------------------------------------------------------------------------- native
class Outcome(C.Structure):
    _fields_ = B1.Outcome._fields_


_G = {}


def _init():
    assert CG.file_sha256(DLL) == DLL_PIN, "libft8.dll differs from the fgF pin"
    dec = LdpcDecodeLLRs(DLL, verify=True, expected_sha256=DLL_PIN, expected_shim_version=_shim(), check_version=True)
    dec.dll.ft8_set_decode_params(10, 0.10, 24)                       # fgF flags: --nhard 24 (kmin 5 and osd-corr only touch the decode gate, not these exports)
    dec.dll.ft8_set_osd_sign_fix(1)
    dll = dec.dll
    fp, dp = C.POINTER(C.c_float), C.POINTER(C.c_double)
    dll.ft8_coherent_fallback_sets_at.restype = C.c_int
    dll.ft8_coherent_fallback_sets_at.argtypes = [fp, C.c_int, C.c_double, C.c_double, C.c_int, C.POINTER(B1.SetsResult), dp]
    _G["dec"], _G["dll"], _G["pcm"] = dec, dll, {}


def _shim():
    d = C.CDLL(DLL)
    d.ft8_lib_version_check.restype = C.c_int
    return d.ft8_lib_version_check()


def load_pcm(wav_dir, stamp):
    key = (wav_dir, stamp)
    if key not in _G["pcm"]:
        if len(_G["pcm"]) > 4:
            _G["pcm"].clear()
        p = wavio.load_cycle_pcm(os.path.join(wav_dir, stamp + ".wav"))
        _G["pcm"][key] = np.ascontiguousarray(p, dtype=np.float32)
    return _G["pcm"][key]


def l1(pcm, f, t, truth, want_raw=False):
    """Tier B as lean runs it at (f, t): V3 then the 4-set walk. -> dict of numbers; truth is a (payload, rr73) or None."""
    res = B1.SetsResult()
    raw = (C.c_double * (5 * 174))()
    t0 = time.process_time()
    rc = _G["dll"].ft8_coherent_fallback_sets_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), PCM_LEN, float(f), float(t), 0, C.byref(res), raw)
    cpu = time.process_time() - t0
    if rc != 0:
        return {"fault": 1}
    outs = [res.v3] + list(res.sets)
    unsat = [o.bp_ldpc_errors for o in outs if o.bp_rc == 0 or o.bp_ldpc_errors >= 0]
    crc = [i for i, o in enumerate(outs) if o.bp_rc == 0 and o.bp_crc_ok == 1]
    out = {"fault": 0, "est_df": res.est_df_hz, "est_dt": res.est_dt_s, "edge": res.edge, "v3_unsat": res.v3.bp_ldpc_errors, "best5_unsat": min(unsat) if unsat else -1,
           "v3_crc": int(res.v3.bp_rc == 0 and res.v3.bp_crc_ok == 1), "any_crc": int(bool(crc)), "cpu": cpu}
    if truth is not None:
        out["v3_text"] = int(res.v3.bp_rc == 0 and res.v3.bp_crc_ok == 1 and payload_equal(truth, res.v3.a91))
        out["any_text"] = int(any(payload_equal(truth, outs[i].a91) for i in crc))
    if want_raw:
        out["raw_v3"] = list(raw[0:174])
    return out


def work(task):
    kind, rec, wav_dir, truth = task
    if not _G:
        _init()
    pcm = load_pcm(wav_dir, rec["stamp"])
    o = l1(pcm, rec["f"], rec["t"], truth, want_raw=(kind == "DEC"))
    if kind == "DEC" and not o["fault"]:
        # C3: the Python reference at the same anchor against the native V3 raw
        est = FS.estimate(pcm.astype(np.float64) if False else pcm, float(rec["f"]), float(rec["t"]))
        py = np.asarray(CG.coherent_llrs(pcm, float(rec["f"]), float(rec["t"]), est)["V3"], dtype=np.float64)
        nat = np.asarray(o.pop("raw_v3"), dtype=np.float64)
        o["c3_rho"] = float(np.corrcoef(py, nat)[0, 1]) if py.std() > 0 and nat.std() > 0 else 0.0
        o["c3_est_equal"] = int(abs(est["est_df_hz"] - o["est_df"]) < 1e-6 and abs(est["est_dt_s"] - o["est_dt"]) < 1e-6)
    o["kind"], o["slice"], o["stamp"], o["round"] = kind, rec["slice"], rec["stamp"], rec.get("round")
    for k in ("j", "f", "t", "snr", "ws_f", "ws_t", "n_f", "n_t", "n_snr", "ddf", "probe_aunsat", "probe_bunsat", "min_round"):
        if k in rec:
            o["r_" + k] = rec[k]
    return o


# --------------------------------------------------------------------------------------------- full L1 + L2
def _q(v, p):
    v = sorted(v)
    return round(v[min(len(v) - 1, int(p * (len(v) - 1) + 0.5))], 3) if v else None


def _qd(v):
    return {"n": len(v), "p25": _q(v, 0.25), "median": _q(v, 0.5), "p75": _q(v, 0.75)} if v else None


def _dist(dn):
    return dn[0] / 1.0 + dn[1] / 0.1


def full(workers):
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    pop, info = build_population()
    drawn = draw(pop)
    dec = LdpcDecodeLLRs(DLL, verify=True, expected_sha256=DLL_PIN, expected_shim_version=_shim(), check_version=True)
    tasks = []
    for kind in ("K2", "ISO", "DEC", "NOISE"):
        for name in EXPECT_K2:
            part = [r for r in drawn[kind] if r["slice"] == name]
            tr = {}
            if kind != "NOISE" and part:
                allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
                tr = truth_payloads(allp, {(r["stamp"], r["j"]) for r in part}, dec)
            for r in part:
                tasks.append((kind, r, info[name]["wav_dir"], tr.get((r["stamp"], r["j"]))))
    with ProcessPoolExecutor(workers) as ex:
        res = list(ex.map(work, tasks, chunksize=8))
    json.dump(res, open(os.path.join(OUT, "full_l1_rows.json"), "w"))
    rep = full_report(res)
    rep["wall_s"] = round(time.time() - t0, 1)
    rep["dll_sha_actual"], rep["dll_pin"], rep["shim"] = CG.file_sha256(DLL), DLL_PIN, _shim()
    json.dump(rep, open(os.path.join(OUT, "full_l1_report.json"), "w"), indent=1)
    print(json.dumps(rep, indent=1))


def full_report(res):
    by = defaultdict(list)
    for r in res:
        by[r["kind"]].append(r)
    rep = {"faults": {k: sum(r["fault"] for r in v) for k, v in by.items()}}
    for k in ("K2", "ISO", "DEC"):
        v = [r for r in by[k] if not r["fault"]]
        nt = [r for r in v if "any_text" not in r]
        tv = [r for r in v if "any_text" in r]
        rep["L1_" + k] = {"n": len(v), "no_truth": len(nt), "UNKNOWN_crc_at_no_truth": sum(r["any_crc"] for r in nt), "with_truth": len(tv),
                          "RESCUED_v3": sum(r["v3_text"] for r in tv), "RESCUED_walk": sum(r["any_text"] for r in tv),
                          "FALSE_T": sum(1 for r in tv if r["any_crc"] and not r["any_text"]), "no_crc_walk": sum(1 for r in tv if not r["any_crc"]),
                          "v3_unsat": _qd([r["v3_unsat"] for r in v]), "best5_unsat": _qd([r["best5_unsat"] for r in v])}
    dc = [r for r in by["DEC"] if not r["fault"] and "any_text" in r]
    nodec = [r for r in dc if not r["any_text"]]
    rep["C1a_DEC"] = {"n": len(dc), "text_equal": len(dc) - len(nodec), "pct": pct(len(dc) - len(nodec), len(dc)), "bar_pct": 95.0, "STOP_if_fail_over_pct": 5.0,
                      "fail_no_crc": sum(1 for r in nodec if not r["any_crc"]), "fail_crc_other_payload": sum(1 for r in nodec if r["any_crc"]),
                      "by_slice": {s: [sum(1 for r in dc if r["slice"] == s and r["any_text"]), sum(1 for r in dc if r["slice"] == s)] for s in EXPECT_K2}}
    nz = [r for r in by["NOISE"] if not r["fault"]]
    rep["C2_NOISE"] = {"n": len(nz), "FALSE_N": sum(r["any_crc"] for r in nz), "bar": C2_MAX, "by_slice": {s: sum(r["any_crc"] for r in nz if r["slice"] == s) for s in EXPECT_K2}}
    k2 = [r for r in by["K2"] if not r["fault"]]
    r0 = [r for r in k2 if r["r_min_round"] == 0 and r["round"] == 0 and "any_text" in r]
    rep["C1b_K2_round0"] = {"n": len(r0), "walk_fail": sum(1 for r in r0 if not r["any_text"]), "pct_fail": pct(sum(1 for r in r0 if not r["any_text"]), len(r0)), "bar_pct": 90.0}
    lk = [r for r in r0 if r["r_probe_aunsat"] >= 0]
    rep["round0_K2_like_for_like"] = {"n_with_probe_A": len(lk), "n_round0": len(r0), "probe_A_unsat": _qd([r["r_probe_aunsat"] for r in lk]),
                                      "probe_B_unsat": _qd([r["r_probe_bunsat"] for r in lk if r["r_probe_bunsat"] >= 0]),
                                      "lab_V3_unsat": _qd([r["v3_unsat"] for r in lk]), "lab_best5_unsat": _qd([r["best5_unsat"] for r in lk]),
                                      "share_best5_le_probeA": pct(sum(1 for r in lk if r["best5_unsat"] <= r["r_probe_aunsat"]), len(lk)),
                                      "share_V3_le_probeA": pct(sum(1 for r in lk if r["v3_unsat"] <= r["r_probe_aunsat"]), len(lk)),
                                      "median_V3_minus_best5": statistics.median(r["v3_unsat"] - r["best5_unsat"] for r in lk) if lk else None}
    for k in ("K2", "ISO"):
        v = [r for r in by[k] if not r["fault"]]
        rep["KL6_" + k] = {"n": len(v), "v3_median": statistics.median(r["v3_unsat"] for r in v), "best5_median": statistics.median(r["best5_unsat"] for r in v),
                           "median_gap": statistics.median(r["v3_unsat"] - r["best5_unsat"] for r in v)}

    def d(r, f, t):
        return abs(r["r_f"] + r["est_df"] - f), abs(r["r_t"] + r["est_dt"] - t)
    l2 = {}
    for k in ("K2", "ISO", "DEC"):
        v = [r for r in by[k] if not r["fault"]]
        tf = [d(r, r["r_ws_f"], r["r_ws_t"]) for r in v]
        l2[k] = {"n": len(v), "dF_T_hz": {str(p): _q([x[0] for x in tf], p) for p in (0.1, 0.5, 0.9)}, "dt_T_s": {str(p): _q([x[1] for x in tf], p) for p in (0.1, 0.5, 0.9)},
                 "edge_pct": pct(sum(r["edge"] for r in v), len(v))}
        if k == "K2":
            nn = [(r, d(r, r["r_n_f"], r["r_n_t"])) for r in v]
            l2[k]["dF_N_hz"] = {str(p): _q([x[1][0] for x in nn], p) for p in (0.1, 0.5, 0.9)}
            l2[k]["dt_N_s"] = {str(p): _q([x[1][1] for x in nn], p) for p in (0.1, 0.5, 0.9)}
            nearer = lambda r, dn: _dist(dn) < _dist(d(r, r["r_ws_f"], r["r_ws_t"]))
            l2[k]["share_nearer_N_than_T_pct"] = pct(sum(1 for r, dn in nn if nearer(r, dn)), len(v))
            for lo, hi, nm in ((0, 3.2, "<3.2"), (3.2, 6.4, "3.2-6.4"), (6.4, 12.5, "6.4-12.5"), (12.5, 25, "12.5-25"), (25, 50.01, "25-50")):
                b = [(r, dn) for r, dn in nn if lo <= r["r_ddf"] < hi]
                l2[k].setdefault("by_ddf", {})[nm] = {"n": len(b), "nearer_N_pct": pct(sum(1 for r, dn in b if nearer(r, dn)), len(b))}
    rep["L2"] = l2
    rep["cpu_s_per_target"] = {k: round(statistics.mean(r["cpu"] for r in v if not r["fault"]), 4) for k, v in by.items() if v}
    rep["note_L2_distance"] = "nearer-N metric |dF|/1.0 Hz + |dt|/0.1 s (WSJT-X resolution); T = WSJT-X f and DT + 0.68; est = anchor + est_df/est_dt"
    return rep


# --------------------------------------------------------------------------------------------- pilot
def pct(a, b):
    return round(100.0 * a / b, 1) if b else None


def pilot(n_k2, n_dec, n_noise, workers):
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    pop, info = build_population()
    drawn = draw(pop)
    c4 = {"K2": {s: sum(1 for r in pop["K2"] if r["slice"] == s) for s in EXPECT_K2}, "ISO": len(pop["ISO"]), "NOISE_pool": len(pop["NOISE"]), "DEC_pool": len(pop["DEC"]),
          "NOISE_drawn": len(drawn["NOISE"]), "DEC_drawn": len(drawn["DEC"]), "ISO_expected": EXPECT_ISO}
    c4["pass"] = bool(len(pop["K2"]) == EXPECT_K2_TOTAL and len(drawn["NOISE"]) == N_NOISE and len(drawn["DEC"]) == N_DEC)
    c4["iso_matches_spec_334"] = len(pop["ISO"]) == EXPECT_ISO
    json.dump({"info": info, "c4": c4}, open(os.path.join(OUT, "pilot_population.json"), "w"), indent=1, default=str)
    rnd = random.Random(SEED)
    pk2 = rnd.sample(drawn["K2"], n_k2)
    pk2_r0 = [r for r in drawn["K2"] if r["min_round"] == 0 and r["round"] == 0]
    sel_r0 = rnd.sample(pk2_r0, min(40, len(pk2_r0)))
    sel = {"K2": pk2, "K2R0": sel_r0, "DEC": drawn["DEC"][:n_dec], "NOISE": drawn["NOISE"][:n_noise]}
    # truth for K2 / K2R0 / DEC, per slice, text read and dropped inside truth_payloads
    dec = LdpcDecodeLLRs(DLL, verify=True, expected_sha256=DLL_PIN, expected_shim_version=_shim(), check_version=True)
    tasks = []
    for kind in ("K2", "K2R0", "DEC", "NOISE"):
        for name in EXPECT_K2:
            part = [r for r in sel[kind] if r["slice"] == name]
            tr = {}
            if kind != "NOISE" and part:
                allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
                tr = truth_payloads(allp, {(r["stamp"], r["j"]) for r in part}, dec)
            for r in part:
                tasks.append((kind, r, info[name]["wav_dir"], tr.get((r["stamp"], r["j"]))))
    with ProcessPoolExecutor(workers) as ex:
        res = list(ex.map(work, tasks, chunksize=2))
    json.dump(res, open(os.path.join(OUT, "pilot_rows.json"), "w"))
    rep = report(res, info, c4)
    rep["wall_s"] = round(time.time() - t0, 1)
    json.dump(rep, open(os.path.join(OUT, "pilot_report.json"), "w"), indent=1)
    print(json.dumps(rep, indent=1))


def report(res, info, c4):
    by = defaultdict(list)
    for r in res:
        by[r["kind"]].append(r)
    rep = {"c4": c4, "filter": "none (offline lab; no dotnet filter)", "dll_pin": DLL_PIN, "dll_sha_actual": CG.file_sha256(DLL), "shim": _shim()}
    rep["C0_probe_minus_ws_dt_offset_s"] = {s: {k: round(v, 3) if isinstance(v, float) else v for k, v in i.items() if k.startswith("off")} for s, i in info.items()}
    spread = max(i["off_p90"] - i["off_p10"] for i in info.values())
    rep["C0_p10_p90_spread_s"] = round(spread, 3)
    rep["no_truth_excluded"] = {k: sum(1 for r in v if k != "NOISE" and "any_text" not in r) for k, v in by.items()}      # the encoder could not pack the text (boolean undefined)
    for k in ("DEC", "K2", "K2R0"):
        by[k] = [r for r in by[k] if "any_text" in r]
    dec = [r for r in by["DEC"] if not r["fault"]]
    rep["faults"] = {k: sum(r["fault"] for r in v) for k, v in by.items()}
    rep["C1a_DEC"] = {"n": len(dec), "v3_crc": sum(r["v3_crc"] for r in dec), "walk_crc": sum(r["any_crc"] for r in dec), "walk_text_equal": sum(r.get("any_text", 0) for r in dec),
                      "pct_walk_text": pct(sum(r.get("any_text", 0) for r in dec), len(dec)), "bar_pct": 100 * C1A_MIN}
    k2r0 = [r for r in by["K2R0"] if not r["fault"]]
    rep["C1b_K2_round0"] = {"n": len(k2r0), "walk_fail": sum(1 for r in k2r0 if not r["any_text"]), "pct_fail": pct(sum(1 for r in k2r0 if not r["any_text"]), len(k2r0)), "bar_pct": 100 * C1B_MIN}
    nz = [r for r in by["NOISE"] if not r["fault"]]
    rep["C2_NOISE"] = {"n": len(nz), "FALSE_N": sum(r["any_crc"] for r in nz), "bar_per_2000": C2_MAX}
    rhos = [r["c3_rho"] for r in dec if "c3_rho" in r]
    rep["C3_DEC"] = {"n": len(rhos), "median_rho": round(statistics.median(rhos), 4) if rhos else None, "min_rho": round(min(rhos), 4) if rhos else None,
                     "n_below_0.99": sum(1 for x in rhos if x < C3_MIN), "est_equal": sum(r.get("c3_est_equal", 0) for r in dec), "bar": C3_MIN}
    k2 = [r for r in by["K2"] if not r["fault"]]
    rep["pilot_K2"] = {"n": len(k2), "v3_text": sum(r.get("v3_text", 0) for r in k2), "walk_text": sum(r.get("any_text", 0) for r in k2),
                       "v3_unsat_median": statistics.median(r["v3_unsat"] for r in k2) if k2 else None, "best5_unsat_median": statistics.median(r["best5_unsat"] for r in k2) if k2 else None}
    rep["cpu_s_per_target"] = {k: round(statistics.mean(r["cpu"] for r in v if not r["fault"]), 3) for k, v in by.items() if v}
    return rep


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--pilot", action="store_true")
    ap.add_argument("--full-l1", action="store_true")
    ap.add_argument("--n-k2", type=int, default=12)
    ap.add_argument("--n-dec", type=int, default=60)
    ap.add_argument("--n-noise", type=int, default=200)
    ap.add_argument("--workers", type=int, default=12)
    a = ap.parse_args()
    if a.full_l1:
        full(a.workers)
    if a.pilot:
        pilot(a.n_k2, a.n_dec, a.n_noise, a.workers)
