#!/usr/bin/env python3
"""STRONG-RESCUE (#347), qa/rr-study/2026-12-12-1155-architect-to-qa-spec-strong-rescue.md. Every arm is a RETRY after today's tier A fails. Desk only.

  python -I bit_profile_rescue.py verify           # V0, V-SIGN, V-AMP on CW, and the per-attempt CPU times; stops non-zero if V-SIGN or V-AMP fails
  python -I bit_profile_rescue.py run [--workers N]

Factors: M metric (dB: today's max-difference of dB; amp: the same rule on 10^(dB/20)); S start (none; b2: also the first 4/8/12/16/20 data symbols' LLRs set to 0);
D decoder (BP 50 by the DLL; OSD1; OSD2 when BP gives nothing, by the DESK decoder osd_desk.py, spec 5b: the vendored osd_decode is not an OSD, issue 361); P position (probe; 25 = +-2 lean steps; 81 = +-4).
ATTEMPT ORDER (nested): points nearest the probe first (so probe < 25 < 81); at each point start none, 4, 8, 12, 16, 20. An arm takes the FIRST accepted result in its own subset.
GATE (OSD only): corr/norm >= 0.10 and nhard <= L with the arithmetic of decode.c (the gate after osd_decode); L = 24, 40, 60 or none. Each arm stays open until its own first passing
attempt (spec 5a (4)). The gate values were calibrated on the broken search: reported, not trusted (spec 5b).
nhard is computed exactly as the gate does (an erased, zero LLR counts as hard 1). "nhard_ne" = the same count over the non-erased bits only, reported beside, labelled.
The all-zero word passes CRC-14 and is discarded (counted), never accepted.
Outcome codes: 1 true (WSJT-X's message of the row), 2 a real other message (WSJT-X's or ours, same cycle), 3 false. Hashed texts cannot be encoded, so a real hashed signal counts as false.
HK-037 / NFR-021: text and codewords stay in memory; everything written is numbers.
"""
import argparse
import collections
import ctypes as ct
import json
import os
import random
import sys
import time
from concurrent.futures import ProcessPoolExecutor

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B  # noqa: E402
import osd_desk  # noqa: E402

N_NW, SEED_NW, NW_GUARD_HZ = 20000, 20261216, 50.0
SEED_VSIGN, VSIGN_ERASED, CORR = 20261217, 20, 0.10
SEED_VOSD, VOSD_K, VOSD_N = 20261218, 20, 500
METRICS, DECODERS = ("dB", "amp"), ("BP", "OSD1", "OSD2")
STARTS = (0, 4, 8, 12, 16, 20)
LIMITS = (24, 40, 60, None)                                                      # None = no nhard limit
RINGS = (("probe", 0), ("25", 2), ("81", 4))
POINTS = sorted(((df, dt) for df in range(-4, 5) for dt in range(-4, 5)), key=lambda x: (x[0] ** 2 + x[1] ** 2, x[1], x[0]))   # spec 5a: squared distance, then dt, then df
assert max(df * df + dt * dt for df, dt in POINTS[:25]) == 8 and all(max(abs(df), abs(dt)) <= 2 for df, dt in POINTS[:25])   # the 25 are a prefix
SUBSETS = [(s, p, lim) for s in ("none", "b2") for p, _ in RINGS for lim in LIMITS]
RING = dict(RINGS)
_GEN = _OSD = None


def gen():
    global _GEN
    if _GEN is None:
        _GEN = B.load_generator()
    return _GEN


def osd():
    global _OSD
    if _OSD is None:
        _OSD = osd_desk.Code(gen(), B.crc14)
    return _OSD


def extract(wf, amp, f, t):
    """B.extract, with the metric chosen: amp = the same max-difference rule on 10^(dB/20)."""
    blocks, tosr, fosr, bins = wf.shape
    fo, fs = divmod(int(round((f * B.SYMBOL_S - int(B.F_MIN_HZ * B.SYMBOL_S)) * fosr)), fosr)
    to, ts = divmod(int(round(t / B.SYMBOL_S * tosr)), tosr)
    if fo < 0 or fo + 7 >= bins:
        return None
    out = np.zeros(B.N_BITS, dtype=np.float32)
    idx = np.array(B.DATA_POS) + to
    ok = (idx >= 0) & (idx < blocks)
    v = wf[idx[ok]][:, ts, fs][:, [fo + g for g in B.GRAY]].astype(np.float32) * 0.5 - 120.0
    if amp:
        v = np.power(10.0, v / 20.0, dtype=np.float32)
    bits = np.zeros((B.DATA_SYMS, 3), dtype=np.float32)
    bits[ok, 0] = v[:, 4:8].max(axis=1) - v[:, 0:4].max(axis=1)
    bits[ok, 1] = v[:, [2, 3, 6, 7]].max(axis=1) - v[:, [0, 1, 4, 5]].max(axis=1)
    bits[ok, 2] = v[:, [1, 3, 5, 7]].max(axis=1) - v[:, [0, 2, 4, 6]].max(axis=1)
    out[:] = bits.ravel()
    return out


def bp(d, x, iters=B.BP_ITERS):
    """The 77 payload bits from the DLL's BP, or None. (CRC-valid only.)"""
    a91 = (ct.c_uint8 * 12)()
    err, path, ok = ct.c_int(), ct.c_int(), ct.c_int()
    rc = d.ft8_ldpc_decode_llrs(x.ctypes.data_as(ct.POINTER(ct.c_float)), iters, -1, a91, ct.byref(err), ct.byref(path), ct.byref(ok))
    if rc != 0 or ok.value != 1:
        return None
    return [(a91[i // 8] >> (7 - i % 8)) & 1 for i in range(77)]


def gate(x, cw):
    """(passes corr/norm, nhard, nhard over non-erased bits), the arithmetic of decode.c after osd_decode (there on the sign-fixed array: the same numbers)."""
    c = cw.astype(bool)
    norm = float(np.abs(x).sum())
    corr = float(np.where(c, x, -x).sum())
    wrong = (x >= 0) != c                                   # the gate's own hard decision (a zero LLR reads 1)
    return not (norm > 0 and corr / norm < CORR), int(wrong.sum()), int((wrong & (x != 0)).sum())


def run_arm(d, vecs, truth, heard):
    """One metric, all decoders. vecs(point, start) -> LLR vector or None. Returns ({decoder: per subset [code, nhard, nhard_ne, attempts]}, all-zero count)."""
    open_ = {(dec, k) for dec in DECODERS for k in SUBSETS}
    res, att, zero = {}, collections.Counter(), 0

    def close(keys, payload, nh, ne):
        key = tuple(payload)
        code = 1 if key in truth else 2 if key in heard else 3
        for k in keys:
            res[k] = (code, nh, ne)
            open_.discard(k)

    for df, dt in POINTS:
        r = max(abs(df), abs(dt))
        for start in STARTS:
            want = [(dec, k) for dec, k in open_ if r <= RING[k[1]] and (start == 0 or k[0] == "b2")]
            if not want:
                continue
            x = vecs((df, dt), start)
            if x is None or not np.any(x != x[0]):
                continue
            for w in want:
                att[w] += 1
            got = bp(d, x)
            if got is not None and any(got):
                close(want, got, -1, -1)
                continue
            zero += got is not None
            soft = [w for w in want if w[0] != "BP"]
            if not soft:
                continue
            for dec, cw in zip(("OSD1", "OSD2"), osd().decode(x)):
                if cw is None:
                    continue
                corr_ok, nh, ne = gate(x, cw)
                if corr_ok:
                    close([w for w in soft if w[0] == dec and (w[1][2] is None or nh <= w[1][2])], [int(v) for v in cw[:77]], nh, ne)
    return {dec: [(*res.get((dec, k), (0, -1, -1)), att[(dec, k)]) for k in SUBSETS] for dec in DECODERS}, zero


def work(item):
    stamp, rows, heard = item
    d = B.lib()
    wf = B.waterfall(B.read_wav(stamp))
    out = []
    for row in rows:
        truth = {tuple(c[:77]) for c in row["cws"]} if row["set"] == "TW" else set()
        rec = {"i": row["i"], "set": row["set"], "arms": {}}
        for m in METRICS:
            cache = {}

            def vecs(p, start, m=m, cache=cache):
                if p not in cache:
                    cache[p] = extract(wf, m == "amp", row["f"] + p[0] * B.STEP_HZ, row["t"] + p[1] * B.STEP_S)
                base = cache[p]
                if base is None or start == 0:
                    return base
                x = base.copy()
                x[:3 * start] = 0.0
                return x

            res, zero = run_arm(d, vecs, truth, heard)
            for name in DECODERS:
                rec["arms"][m + "|" + name] = {"res": res[name], "zero": zero}
        out.append(rec)
    return out


def heard_by_cycle():
    d, gen = B.lib(), B.load_generator()
    heard, freqs = collections.defaultdict(set), collections.defaultdict(list)
    for path in (B.S.G + r"\wsjt-x\ALL.TXT", B.S.G + r"\owsfz\ALL.TXT"):
        for r in B.AC.parse_all_txt(path):
            freqs[r["ts"]].append(r["freq_hz"])
            for c in B.codewords(d, gen, r["message"])[0]:
                heard[r["ts"]].add(tuple(c[:77]))
    return heard, freqs


def nw_large(freqs, info):
    gen = B.load_generator()
    cycles = [s[:13] for s in open(B.S.SC + r"\cycles_both.txt").read().split()]
    t_lo, t_hi = info["nw_box_s"]
    rng = random.Random(SEED_NW)
    rows = []
    while len(rows) < N_NW:
        st = rng.choice(cycles)
        f = round(rng.uniform(B.NW_F_LO, B.NW_F_HI) / B.STEP_HZ) * B.STEP_HZ
        t = round(rng.uniform(t_lo, t_hi) / B.STEP_S) * B.STEP_S
        if any(abs(f - g) < NW_GUARD_HZ for g in freqs[st]):
            continue
        rows.append({"i": 20_000_000 + len(rows), "set": "NW", "stamp": st, "f": f, "t": t, "cws": [B.codeword_from_payload([rng.getrandbits(1) for _ in range(77)], gen)]})
    return rows


def verify():
    d = B.lib()
    rng = random.Random(SEED_VOSD)
    solved = 0
    for _ in range(VOSD_N):
        cw = B.codeword_from_payload([rng.getrandbits(1) for _ in range(77)], gen())
        msg = 0
        for k in range(91):
            msg ^= osd().rows[k] if cw[k] else 0
        assert [(msg >> p) & 1 for p in range(174)] == cw, "the desk generator differs from the DLL's code"
        x = np.array([(1.0 if b else -1.0) * rng.uniform(0.8, 1.2) for b in cw], dtype=np.float32)
        for i in rng.sample(range(174), VOSD_K):
            x[i] = -np.sign(x[i]) * rng.uniform(0.01, 0.1)
        best = osd().decode(x)[1]
        solved += best is not None and [int(v) for v in best] == cw

    rows, _ = B.load_population()
    cw_rows = sorted((r for r in rows if r["set"] == "CW"), key=lambda r: r["stamp"])
    v0 = va = osd_n = osd_true = 0
    times = collections.defaultdict(list)
    last = wf = None
    for r in cw_rows:
        if r["stamp"] != last:
            last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
        truth = [c[:77] for c in r["cws"]]
        a, b = extract(wf, False, r["f"], r["t"]), extract(wf, True, r["f"], r["t"])
        assert np.array_equal(a, B.extract(wf, r["f"], r["t"])), "the dB extraction differs from the ruled instrument"
        g, h = bp(d, a), bp(d, b)
        v0 += g in truth
        va += h in truth
        x = a.copy()
        for k in np.random.default_rng(SEED_VSIGN + r["i"]).choice(B.DATA_SYMS, VSIGN_ERASED, replace=False):
            x[3 * k:3 * k + 3] = 0.0
        if bp(d, x, iters=1) is None:
            best = osd().decode(x)[1]
            if best is not None:
                corr_ok, nh, _ = gate(x, best)
                if corr_ok and nh <= 60:
                    osd_n += 1
                    osd_true += [int(v) for v in best[:77]] in truth
    nrng = np.random.default_rng(SEED_VSIGN)
    for x in nrng.standard_normal((600, B.N_BITS)).astype(np.float32):
        for name, fn in (("BP (DLL)", lambda v: bp(d, v)), ("desk OSD, orders 1 and 2 (numpy)", osd().decode)):
            t0 = time.perf_counter()
            fn(x)
            times[name].append((time.perf_counter() - t0) * 1e6)
    n = len(cw_rows)
    out = {"V-OSD": {"k": solved, "n": VOSD_N, "PASS": solved / VOSD_N >= 0.95},
           "V0": {"k": v0, "n": n, "PASS": v0 / n >= 0.95},
           "V-SIGN": {"osd_path_rows": osd_n, "true": osd_true, "PASS": osd_n > 0 and osd_true / osd_n >= 0.90},
           "V-AMP": {"k": va, "n": n, "PASS": va / n >= 0.95},
           "us_per_attempt_noise": {k: {"median": round(float(np.median(v)), 1), "p95": round(float(np.percentile(v, 95)), 1)} for k, v in times.items()}}
    json.dump(out, open(os.path.join(B.OUT, "rescue-verify.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))
    if not all(out[k]["PASS"] for k in ("V-OSD", "V0", "V-SIGN", "V-AMP")):
        sys.exit(1)


def run(workers):
    rows, info = B.load_population()
    heard, freqs = heard_by_cycle()
    todo = [r for r in rows if r["set"] == "TW"] + nw_large(freqs, info)
    by = collections.defaultdict(list)
    for r in todo:
        by[r["stamp"]].append({k: r[k] for k in ("i", "set", "f", "t", "cws")})
    items = [(s, v, heard[s]) for s, v in sorted(by.items())]
    print("rows %d cycles %d" % (len(todo), len(items)), flush=True)
    t0 = time.time()
    with ProcessPoolExecutor(max_workers=workers) as ex, open(os.path.join(B.OUT, "rescue-rows.jsonl"), "w") as fh:
        for n, part in enumerate(ex.map(work, items, chunksize=1)):
            for rec in part:
                fh.write(json.dumps(rec) + "\n")                # numbers only
            if n % 100 == 0:
                fh.flush()
                print("cycles %d/%d, %.0f s" % (n, len(items), time.time() - t0), flush=True)
    print("done %.0f s; DLL %s" % (time.time() - t0, B.sha256(B.DLL)[:8]))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["verify", "run"])
    ap.add_argument("--workers", type=int, default=12)
    a = ap.parse_args()
    verify() if a.mode == "verify" else run(a.workers)


if __name__ == "__main__":
    main()
