#!/usr/bin/env python3
"""BIT-METRICS desk study (Architect spec 2026-12-13-1039 with section 5a; QA (k) K1-K5). Night 20261212_2351.

  python bm_study.py checks                       # V0, V-NEW, V-MAP, V-F1b (any FAIL stops the study)
  python bm_study.py run   [--cycles N] [--noise N] [--workers W]      # probe + P-OWS + P-W + noise; per-attempt records to the scratch folder
  python bm_study.py cpu   [--n N]                # single-process timing of the four new sets
  (the counting is bm_report.py)

Libraries, both pinned by SHA-256:
  SHIPPED  the v1.19 libft8.dll (cfa01d63): ftz_decode_cycle with FTZ_FLAG_PROBE and the live flags -> our candidates and our published rows.
  REF      the older lc-base libft8.dll (shim 20260083): BP (ft8_ldpc_decode_llrs, 50 iterations), unpack, and the native metric/F1b exports for the
           instrument checks. coherent_fallback.c/.h are unchanged ea2c1d14..cfa01d63.
No build, no replay harness, no src/ or native/ change.
HK-037 / NFR-021: message texts are written only to files under _qa-scratch/bit-metrics (outside git) and read by code only; stdout carries counts.
"""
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
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
RS = os.path.join(HERE, "..")
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
for sub in ("coh-multiset", "coh-multiset-build", "coh-gain", "coh-fallback", "gap-locate", "r2-coherent-llr-instrument", "n1-extract-llrs-at-position"):
    sys.path.insert(0, os.path.join(RS, sub))
sys.path.insert(0, os.path.join(REPO, "qa", "endurance"))
sys.path.insert(0, HERE)
import anova_common as AC  # noqa: E402
import bm_metrics as BM  # noqa: E402
import cf_native as CFN  # noqa: E402
import cg_common as CG  # noqa: E402
import cg_gate_features as GF  # noqa: E402
import cg_synth as SYN  # noqa: E402
import fine_sync as FS  # noqa: E402
import mb_b1 as B1  # noqa: E402
import ms_metrics as MM  # noqa: E402
import wavio  # noqa: E402

OUT = r"D:\Projects\claude\_qa-scratch\bit-metrics"
NIGHT = r"D:\Projects\claude\OpenWSFZ\artefacts\20261212_2351_endurance_run-gathered"
WAV = os.path.join(NIGHT, "owsfz", "wav")
SHIPPED = r"D:\Projects\claude\_run-main\src\OpenWSFZ.Daemon\bin\Release\net10.0\win-x64\publish\libft8.dll"
SHIPPED_PIN = "75c078856a4d290fbe0c3e659940cc2c4b589a5755d13a9e134106c913c353d7"
REF = r"D:\Projects\claude\_qa-scratch\lc-base\bin_fg\libft8.dll"
REF_PIN = "0ef023d55a381db9da5ccd209d4b720f1b902ed1e1e55b9c8ea6cfd114d1d77b"
SEED_CYCLES, SEED_NOISE, N_NOISE = 20261213, 20261214, 20000
T1_DB = 17.552446                       # coherent_fallback.h CF_T1_DB
BP_ITERS = 50                           # ft8_shim.c K_LDPC_ITERATIONS
ALL_SETS = BM.ORDER
# The daemon's lean request on this night's config: cqAp | rounds | residualUngated | residualCands | skipFits | primaryUngated | startRetry | osdRescue | probe
FLAGS = 1 | 4 | 8 | 16 | 64 | 128 | 512 | 1024 | 2048
TIER_OSD, KIND_CAND = 4, 2
assert (T1_DB, BP_ITERS, FLAGS, SEED_CYCLES, SEED_NOISE, N_NOISE) == (17.552446, 50, 3805, 20261213, 20261214, 20000)


def sha(path):
    with open(path, "rb") as fh:
        return hashlib.sha256(fh.read()).hexdigest()


# ------------------------------------------------------------------------------------------------------------------ libraries
_REF = None


def ref():
    """The REF library: BP, unpack, the native metric and F1b exports."""
    global _REF
    if _REF is None:
        assert sha(REF) == REF_PIN, "REF library differs from its pin"
        d = C.CDLL(REF)
        fp, dp, ip = C.POINTER(C.c_float), C.POINTER(C.c_double), C.POINTER(C.c_int)
        d.ft8_ldpc_decode_llrs.argtypes = [fp, C.c_int, C.c_int, C.c_char_p, ip, ip, ip]
        d.ft8_ldpc_decode_llrs.restype = C.c_int
        d.ft8_coherent_fallback_unpack.argtypes = [C.c_char_p, C.c_char_p, C.c_int]
        d.ft8_coherent_fallback_unpack.restype = C.c_int
        d.ft8_coherent_fallback_sets_at.argtypes = [fp, C.c_int, C.c_double, C.c_double, C.c_int, C.POINTER(B1.SetsResult), dp]
        d.ft8_coherent_fallback_sets_at.restype = C.c_int
        d.ft8_coherent_fallback_at.argtypes = [fp, C.c_int, C.c_double, C.c_double, C.c_int, C.POINTER(CFN.Res), fp]
        d.ft8_coherent_fallback_at.restype = C.c_int
        _REF = d
    return _REF


def bp(llr):
    """BP only (osd_depth -1), 50 iterations. -> the 12-byte a91 if CRC-valid, else None."""
    buf = (C.c_float * 174)(*np.asarray(llr, dtype=np.float32).tolist())
    a91 = C.create_string_buffer(12)
    err, path, crc = C.c_int(-1), C.c_int(-2), C.c_int(-1)
    rc = ref().ft8_ldpc_decode_llrs(buf, BP_ITERS, -1, a91, C.byref(err), C.byref(path), C.byref(crc))
    return a91.raw if rc == 0 and crc.value == 1 else None


def unpack(a91):
    buf = C.create_string_buffer(64)
    return buf.value.decode("ascii", "replace") if ref().ft8_coherent_fallback_unpack(a91, buf, 64) == 0 else None


def load_pcm(path):
    return np.ascontiguousarray(wavio.load_cycle_pcm(path), dtype=np.float32)        # RMS 0.20, as the daemon


def pptr(pcm):
    return pcm.ctypes.data_as(C.POINTER(C.c_float))


# ------------------------------------------------------------------------------------------------------------------ the shipped decoder, probed
class Params(C.Structure):
    _fields_ = [(n, C.c_int32) for n in ("struct_size", "threads", "min_score", "max_candidates", "ldpc_iterations", "flags", "budget_ms", "reserved", "max_rounds", "expire_round")] + \
               [("round0_cb", C.c_void_p), ("round0_ctx", C.c_void_p), ("out_residual", C.c_void_p), ("inject_error_round", C.c_int32), ("reserved2", C.c_int32),
                ("probe", C.c_void_p)] + [(n, C.c_int32) for n in ("thin", "time_osr", "freq_osr", "reserved3")] + [("ap_mycall", C.c_uint32), ("ap_hiscall", C.c_uint32)]


class ProbeRow(C.Structure):
    _fields_ = [("kind", C.c_int32), ("round", C.c_int32), ("freq_hz", C.c_float), ("time_s", C.c_float), ("amp", C.c_float), ("supp_db", C.c_float)] + \
               [(n, C.c_int32) for n in ("score", "kept", "outcome", "gate", "a_code", "a_unsat", "b_code", "b_unsat", "cq_code", "cq_unsat", "time_sub", "freq_sub")]


class Probe(C.Structure):
    _fields_ = [("struct_size", C.c_int32), ("cap", C.c_int32), ("n", C.c_int32), ("overflow", C.c_int32), ("rows", C.POINTER(ProbeRow))]


class Result(C.Structure):
    _fields_ = [("freq_hz", C.c_int32), ("dt", C.c_float), ("snr", C.c_int32), ("message", C.c_char * 36)]


assert (C.sizeof(Params), C.sizeof(ProbeRow), C.sizeof(Result), C.sizeof(Probe)) == (104, 72, 48, 24)
MAX_RESULTS, STATS_BYTES, PROBE_CAP = 340, 704, 3300


class Shipped:
    def __init__(self, threads):
        assert sha(SHIPPED) == SHIPPED_PIN, "shipped library differs from its pin"
        d = C.CDLL(SHIPPED)
        d.ft8_lib_version_check.restype = C.c_int
        assert d.ft8_lib_version_check() == 20260093
        d.ft8_set_decode_params.argtypes = [C.c_int, C.c_float, C.c_int]
        d.ft8_set_decode_params(5, 0.05, 24)                 # the night's config
        d.ftz_decode_cycle.argtypes = [C.POINTER(C.c_float), C.c_int, C.POINTER(Params), C.c_void_p, C.c_int, C.c_void_p, C.c_void_p, C.c_void_p]
        d.ftz_decode_cycle.restype = C.c_int
        self.d, self.threads = d, threads
        self.rows = (ProbeRow * PROBE_CAP)()

    def decode(self, pcm):
        probe = Probe(C.sizeof(Probe), PROBE_CAP, 0, 0, C.cast(self.rows, C.POINTER(ProbeRow)))
        p = Params()
        p.struct_size, p.threads, p.flags, p.thin, p.time_osr, p.freq_osr = C.sizeof(Params), self.threads, FLAGS, 1, 4, 4
        p.probe = C.addressof(probe)
        res = (Result * MAX_RESULTS)()
        tiers, rounds = (C.c_uint8 * MAX_RESULTS)(), (C.c_uint8 * MAX_RESULTS)()
        stats = (C.c_uint8 * STATS_BYTES)()
        C.cast(stats, C.POINTER(C.c_int32))[0] = STATS_BYTES
        n = self.d.ftz_decode_cycle(pptr(pcm), len(pcm), C.byref(p), res, MAX_RESULTS, tiers, rounds, stats)
        assert n >= 0 and probe.overflow == 0, (n, probe.overflow)
        results = [{"f": res[i].freq_hz, "dt": res[i].dt, "tier": int(tiers[i]), "m": res[i].message.decode("ascii", "replace")} for i in range(n)]
        cands = [{"round": r.round, "f": r.freq_hz, "t": r.time_s, "outcome": r.outcome, "a": r.a_code, "b": r.b_code, "score": r.score}
                 for r in self.rows[:probe.n] if r.kind == KIND_CAND]
        ints = C.cast(stats, C.POINTER(C.c_int32))
        longs = C.cast(C.addressof(stats) + 80, C.POINTER(C.c_int64))
        st = {"b_attempted": int(ints[9]), "tier_b_cpu_us": int(longs[7]), "total_cpu_us": int(longs[13])}
        return results, cands, st


# ------------------------------------------------------------------------------------------------------------------ one attempt set at a position
def attempts(pcm, f, t, names=ALL_SETS):
    """The new sets at (f, t), from the production estimate. -> (estimate, {name: a91 or None})."""
    est = FS.estimate(pcm, f, t)
    X = MM.spectra(pcm, f, t, est)
    return est, {n: bp(BM.SETS[n](X)) for n in names}


def records(pcm, pop, stamp, f, t, extra):
    """CRC-valid outputs only, one record each (F1b computed once per position); the attempt count is the caller's."""
    est, outs = attempts(pcm, f, t)
    out, f1b = [], None
    for name, a91 in outs.items():
        if a91 is None:
            continue
        if f1b is None:
            f1b = GF.costas_snr_noise_ref_db(pcm, f, t)
        out.append({"pop": pop, "stamp": stamp, "set": name, "f": float(f + est["est_df_hz"]), "cf": float(f), "ct": float(t), "m": unpack(a91), "f1b": f1b, **extra})
    return out


# ------------------------------------------------------------------------------------------------------------------ populations
def read_night():
    out = {}
    for side, d in (("ws", "wsjt-x"), ("ow", "owsfz")):
        by = {}
        for r in AC.parse_all_txt(os.path.join(NIGHT, d, "ALL.TXT")):
            by.setdefault(r["ts"], []).append(r)
        out[side] = by
    return out


def norm(m):
    return AC.normalize_hash_tokens(m)


def cycle_list():
    return sorted(f[:-4] for f in os.listdir(WAV) if f.endswith(".wav"))


def sample_cycles(n):
    all_ = cycle_list()
    return all_ if not n or n >= len(all_) else sorted(random.Random(SEED_CYCLES).sample(all_, n))


def noise_plan(cycles, n):
    """n (cycle, freq, t) draws, seeded; the 50 Hz rule is applied in the worker, which knows the cycle's decodes (redrawn there from the same per-position seed)."""
    rnd = random.Random(SEED_NOISE)
    plan = {}
    for k in range(n):
        plan.setdefault(cycles[rnd.randrange(len(cycles))], []).append(k)
    return plan


def noise_position(k, busy):
    rnd = random.Random(f"{SEED_NOISE}-{k}")
    while True:
        f, t = rnd.uniform(200.0, 2900.0), rnd.uniform(0.2, 2.2)
        if all(abs(f - g) >= 50.0 for g in busy):
            return f, t


# ------------------------------------------------------------------------------------------------------------------ phase 1: probe (one process, the decoder's own threads)
def probe_phase(cycles, threads):
    dec = Shipped(threads)
    path = os.path.join(OUT, "probe.jsonl")
    t0 = time.time()
    with open(path, "w", encoding="utf-8") as fh:
        for i, stamp in enumerate(cycles):
            results, cands, st = dec.decode(load_pcm(os.path.join(WAV, stamp + ".wav")))
            fh.write(json.dumps({"stamp": stamp, "results": results, "cands": cands, "st": st}) + "\n")
            if i % 200 == 199:
                print(f"  probe {i + 1}/{len(cycles)}  {time.time() - t0:.0f} s", flush=True)
    return path


def is_p_ows(c):
    """Round 0, tier A not OK, tier B ran its BP and gave no CRC-valid output (b_code 3 degenerate, 4 BP failed, 5 CRC failed)."""
    return c["round"] == 0 and c["a"] != 1 and c["b"] in (3, 4, 5)


def delta_from(probe, night):
    """median(our published candidate time - WSJT-X dt), candidates published in round 0 paired with a WSJT-X row within 3.2 Hz (one row only)."""
    d = []
    for stamp, rec in probe.items():
        ws = night["ws"].get(stamp, [])
        for c in rec["cands"]:
            if c["round"] == 0 and c["outcome"] in (1, 5):
                m = [r for r in ws if abs(r["freq_hz"] - c["f"]) <= 3.2]
                if len(m) == 1:
                    d.append(c["t"] - m[0]["dt"])
    return statistics.median(d), len(d)


# ------------------------------------------------------------------------------------------------------------------ phase 2: attempts (workers)
def work(task):
    """task = (stamp, p_ows positions, p_w rows [(f, t, snr)], noise indices, busy freqs)."""
    stamp, powsl, pwl, noise, busy = task
    pcm = load_pcm(os.path.join(WAV, stamp + ".wav"))
    recs, n = [], {"P-OWS": len(powsl), "P-W": len(pwl), "NW": len(noise)}
    for f, t, score in powsl:
        recs += records(pcm, "P-OWS", stamp, f, t, {"score": score})
    for f, t, snr in pwl:
        recs += records(pcm, "P-W", stamp, f, t, {"snr": snr})
    for k in noise:
        f, t = noise_position(k, busy)
        recs += records(pcm, "NW", stamp, f, t, {})
    return recs, n


def run(a):
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    cycles = sample_cycles(a.cycles)
    night = read_night()
    probe_path = probe_phase(cycles, a.threads)
    probe = {}
    for line in open(probe_path, encoding="utf-8"):
        r = json.loads(line)
        probe[r["stamp"]] = r
    delta, n_delta = delta_from(probe, night)
    print(f"probe done {time.time() - t0:.0f} s; delta = {delta:.3f} s from {n_delta} pairs", flush=True)
    plan = noise_plan(cycles, a.noise)
    tasks = []
    for stamp in cycles:
        p = probe[stamp]
        ours = night["ow"].get(stamp, [])
        have = {}
        for r in ours:
            have.setdefault(norm(r["message"]), []).append(r["freq_hz"])
        ws = night["ws"].get(stamp, [])
        pows = [(c["f"], c["t"], c["score"]) for c in p["cands"] if is_p_ows(c)]
        pw = [(r["freq_hz"], r["dt"] + delta, r["snr"]) for r in ws if not any(abs(g - r["freq_hz"]) <= 10 for g in have.get(norm(r["message"]), []))]
        busy = [r["freq_hz"] for r in ws] + [r["freq_hz"] for r in ours] + [r["f"] for r in p["results"]]
        tasks.append((stamp, pows, pw, plan.get(stamp, []), busy))
    total = {"P-OWS": 0, "P-W": 0, "NW": 0}
    with open(os.path.join(OUT, "attempts.jsonl"), "w", encoding="utf-8") as fh, ProcessPoolExecutor(a.workers) as ex:
        for i, (recs, n) in enumerate(ex.map(work, tasks, chunksize=1)):
            for r in recs:
                fh.write(json.dumps(r) + "\n")
            for k in total:
                total[k] += n[k]
            if i % 200 == 199:
                fh.flush()
                print(f"  attempts {i + 1}/{len(tasks)} cycles  {time.time() - t0:.0f} s  positions {total}", flush=True)
    info = {"cycles": len(cycles), "cycles_in_night": len(cycle_list()), "positions": total, "delta_s": delta, "delta_pairs": n_delta, "wall_s": round(time.time() - t0, 1),
            "shipped_sha256": sha(SHIPPED), "shipped_pin": SHIPPED_PIN, "ref_sha256": sha(REF), "ref_pin": REF_PIN, "flags": FLAGS,
            "noise": a.noise, "script_sha256": {f: sha(os.path.join(HERE, f)) for f in ("bm_study.py", "bm_metrics.py")}}
    json.dump(info, open(os.path.join(OUT, "run_info.json"), "w"), indent=1)
    print(json.dumps(info, indent=1))


# ------------------------------------------------------------------------------------------------------------------ instrument checks
def checks(a):
    spec = json.load(open(SYN.SET_PATH))
    assert len(spec) == 200
    d = ref()
    names = ("V3", "C1", "J2", "J3", "N1")
    agree = {n: 0 for n in names}
    new_right = {n: 0 for n in ALL_SETS}
    map_right = {n: 0 for n in ALL_SETS}
    for s in spec:
        pcm = np.ascontiguousarray(SYN.render_signal(s), dtype=np.float32)
        want = norm(s["message"])
        est = FS.estimate(pcm, s["anchor_f"], s["anchor_t"])
        X = MM.spectra(pcm, s["anchor_f"], s["anchor_t"], est)
        res = B1.SetsResult()
        raw = (C.c_double * (5 * 174))()
        assert d.ft8_coherent_fallback_sets_at(pptr(pcm), len(pcm), float(s["anchor_f"]), float(s["anchor_t"]), 0, C.byref(res), raw) == 0
        nat = [res.v3] + list(res.sets)
        py = {"V3": CG.coherent_llrs(pcm, s["anchor_f"], s["anchor_t"], est)["V3"]}
        py.update({n: MM.SETS[n](X) for n in MM.ORDER})
        for k, n in enumerate(names):
            v = np.asarray(py[n], dtype=np.float64)
            nraw = np.asarray(raw[k * 174:(k + 1) * 174], dtype=np.float64)
            same_sign = int(np.sum((v > 0) == (nraw > 0)))
            py_ok = bp(v) is not None
            nat_ok = nat[k].bp_rc == 0 and nat[k].bp_crc_ok == 1
            agree[n] += int(py_ok == nat_ok and same_sign >= 172)
        for n in ALL_SETS:
            for gray, tally in ((MM.GRAY_MAP, new_right), (MM.IDENTITY_MAP, map_right)):
                a91 = bp(BM.SETS[n](X, gray=gray))
                tally[n] += int(a91 is not None and norm(unpack(a91) or "") == want)
    out = {"n": 200, "V0_agree": agree, "V0_pass": all(v >= 198 for v in agree.values()),
           "V_NEW_right": new_right, "V_NEW_pass": all(v >= 190 for v in new_right.values()),
           "V_MAP_right": map_right, "V_MAP_pass": all(v <= 10 for v in map_right.values())}
    out.update(check_f1b())
    out["ref_sha256"], out["ref_pin"] = sha(REF), REF_PIN
    os.makedirs(OUT, exist_ok=True)
    json.dump(out, open(os.path.join(OUT, "checks.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


def check_f1b():
    """(K4) Python gate decision against the REF library's native F1b on 200 real candidates: 200 seeded WSJT-X positions of the night."""
    night = read_night()
    rows = [(ts, r) for ts, rs in sorted(night["ws"].items()) for r in rs]
    wavs = set(cycle_list())
    rows = random.Random(SEED_CYCLES).sample([x for x in rows if x[0] in wavs], 200)
    d = ref()
    same, diffs, gated = 0, [], 0
    for ts, r in rows:
        pcm = load_pcm(os.path.join(WAV, ts + ".wav"))
        f, t = float(r["freq_hz"]), r["dt"] + 0.7
        res = CFN.Res()
        assert d.ft8_coherent_fallback_at(pptr(pcm), len(pcm), f, t, 0, C.byref(res), None) == 0
        py = GF.costas_snr_noise_ref_db(pcm, f, t)
        same += int((py <= T1_DB) == (res.f1b_db <= T1_DB))
        diffs.append(abs(py - res.f1b_db))
        gated += int(not res.f1b_db <= T1_DB)
    return {"V_F1b_same_decision": same, "V_F1b_n": len(rows), "V_F1b_native_above_T1": gated, "V_F1b_max_abs_db": round(float(np.nanmax(diffs)), 6), "V_F1b_pass": same >= 198}


# ------------------------------------------------------------------------------------------------------------------ CPU
def cpu(a):
    probe = [json.loads(l) for l in open(os.path.join(OUT, "probe.jsonl"), encoding="utf-8")]
    rnd = random.Random(SEED_CYCLES)
    pool = [(p["stamp"], c["f"], c["t"]) for p in probe for c in p["cands"] if is_p_ows(c)]
    pick = sorted(rnd.sample(pool, min(a.n, len(pool))))
    ext, per = [], {n: [] for n in ALL_SETS}
    last, pcm = None, None
    for stamp, f, t in pick:
        if stamp != last:
            last, pcm = stamp, load_pcm(os.path.join(WAV, stamp + ".wav"))
        t0 = time.perf_counter()
        est = FS.estimate(pcm, f, t)
        X = MM.spectra(pcm, f, t, est)
        ext.append(time.perf_counter() - t0)
        for n in ALL_SETS:
            t0 = time.perf_counter()
            bp(BM.SETS[n](X))
            per[n].append(time.perf_counter() - t0)
    q = lambda v: {"median_us": round(float(np.median(v)) * 1e6), "p95_us": round(float(np.percentile(v, 95)) * 1e6)}
    nat = sum(p["st"]["tier_b_cpu_us"] for p in probe) / max(1, sum(p["st"]["b_attempted"] for p in probe))
    out = {"candidates": len(pick), "extraction_python": q(ext), "metric_plus_bp": {n: q(v) for n, v in per.items()},
           "native_tier_b_cpu_us_per_attempted_candidate": round(nat, 1),
           "shipped_total_cpu_us_per_cycle_median": int(statistics.median(p["st"]["total_cpu_us"] for p in probe))}
    json.dump(out, open(os.path.join(OUT, "cpu.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["checks", "run", "cpu"])
    ap.add_argument("--cycles", type=int, default=0, help="0 = every cycle of the night")
    ap.add_argument("--noise", type=int, default=N_NOISE)
    ap.add_argument("--workers", type=int, default=12)
    ap.add_argument("--threads", type=int, default=8)
    ap.add_argument("--n", type=int, default=500)
    a = ap.parse_args()
    {"checks": checks, "run": run, "cpu": cpu}[a.mode](a)


if __name__ == "__main__":
    main()
