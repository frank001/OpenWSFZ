#!/usr/bin/env python3
"""F1 (offered by the Architect's ruling 2026-12-12-1131, go: the Captain, 2026-12-12): fade or noise burst in the G5 BURST rows?

  python -I bit_profile_f1.py

Rules, fixed before the run. Spectrogram: lean's (bit_profile.waterfall), at each row's best point. Data symbols only.
  window   the 15 consecutive data symbols holding the most wrong bits (first maximum); compared with the other 43. NOT symbol-by-symbol: a symbol picked for being wrong
           looks weak by construction.
  d_own    median dB of the message's own tone, inside the window minus outside
  d_band   median over the window's symbols of the whole band's median dB, inside minus outside       (a broadband burst: static, impulse noise)
  d_local  the same over the bins within 250 Hz of the signal, its own 8 tones and 1 guard bin each side excluded (noise or a signal nearby)
  thresholds (HK-038): from the decodable controls (CW rows with E <= 4), each with ONE random window (seed 20261215 + row index): T_band = P95 of d_band, T_local = P95 of d_local,
           T_own = P5 of d_own. So a clean signal crosses each about 1 time in 20.
  class, first match: NOISE-BAND (d_band > T_band) > NOISE-LOCAL (d_local > T_local) > FADE (d_own < T_own) > NEITHER
  target   the G5 rows that are BURST under the symbol null (the reading of record).
  check    the same statistics on the G5 SPREAD-FAINT rows (not bunched): what the choice of the worst window produces by itself.
Numbers only are written (HK-037 / NFR-021).
"""
import collections
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B  # noqa: E402

WIN, CLEAN_E, SEED_F1 = B.BURST_WINDOW, 4, 20261215
LOCAL_BINS, GUARD = 40, 1                                                          # 40 bins x 6.25 Hz = 250 Hz (the G5 isolation distance)


def symbol_null_p95(per, e, seed):
    rng = np.random.default_rng(seed)
    perm = per[np.argsort(rng.random((B.BNULL_DRAWS, B.DATA_SYMS)), axis=1)]
    c = np.concatenate((np.zeros((B.BNULL_DRAWS, 1), dtype=np.int64), np.cumsum(perm, axis=1)), axis=1)
    v = np.sort((c[:, WIN:] - c[:, :-WIN]).max(axis=1) / e)
    return float(v[int(0.95 * (B.BNULL_DRAWS - 1))])


def powers(wf, f, t, cw):
    """Per data symbol: (own-tone dB, band median dB, local median dB); NaN where the symbol is outside the recording."""
    blocks, tosr, fosr, bins = wf.shape
    fo, fs = divmod(int(round((f * B.SYMBOL_S - int(B.F_MIN_HZ * B.SYMBOL_S)) * fosr)), fosr)
    to, ts = divmod(int(round(t / B.SYMBOL_S * tosr)), tosr)
    near = np.arange(max(0, fo - LOCAL_BINS), min(bins, fo + 8 + LOCAL_BINS))
    near = near[(near < fo - GUARD) | (near > fo + 7 + GUARD)]
    out = np.full((3, B.DATA_SYMS), np.nan)
    for k, sym in enumerate(B.DATA_POS):
        blk = to + sym
        if 0 <= blk < blocks:
            row = wf[blk, ts, fs].astype(np.float32) * 0.5 - 120.0
            tone = B.GRAY[4 * int(cw[3 * k]) + 2 * int(cw[3 * k + 1]) + int(cw[3 * k + 2])]
            out[:, k] = row[fo + tone], np.median(row), np.median(row[near])
    return out


def deltas(p, start):
    inside = np.zeros(B.DATA_SYMS, dtype=bool)
    inside[start:start + WIN] = True
    return [float(np.nanmedian(p[j][inside]) - np.nanmedian(p[j][~inside])) for j in range(3)]


def main():
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    rows, _ = B.load_population()
    rows.sort(key=lambda r: r["stamp"])
    th = json.load(open(os.path.join(B.OUT, "summary-v2.json")))["thresholds"]
    res = collections.defaultdict(list)
    last = wf = None
    for r in rows:
        s = saved[r["i"]]
        if r["set"] == "CW" and s["E"] <= CLEAN_E:
            group = "CW clean"
        elif r["set"] == "TW" and s["group"] == "G5":
            group = None
        else:
            continue
        if r["stamp"] != last:
            last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
        f, t = r["f"] + s["df"] * B.STEP_HZ, r["t"] + s["dt"] * B.STEP_S
        cws = [np.array(c, dtype=bool) for c in r["cws"]]
        e, k, wrong = B.errors(B.extract(wf, f, t), cws)
        assert e == s["E"]
        per = wrong.reshape(B.DATA_SYMS, 3).sum(axis=1)
        p = powers(wf, f, t, cws[k])
        if group == "CW clean":
            start = int(np.random.default_rng(SEED_F1 + r["i"]).integers(0, B.DATA_SYMS - WIN + 1))
        else:
            cls = B.classify_row(dict(s, Bnull95=symbol_null_p95(per, e, B.SEED_BNULL + r["i"]) if e >= B.MIN_E_PROFILE else None), th)
            if cls not in ("BURST", "SPREAD-FAINT"):
                continue
            group = "G5 " + cls
            c = np.concatenate(([0], np.cumsum(per)))
            start = int(np.argmax(c[WIN:] - c[:-WIN]))
        d_own, d_band, d_local = deltas(p, start)
        res[group].append({"snr": r["snr"], "start": start, "own": d_own, "band": d_band, "local": d_local})

    null = res["CW clean"]
    t_band = B.pct([x["band"] for x in null], .95)
    t_local = B.pct([x["local"] for x in null], .95)
    t_own = B.pct([x["own"] for x in null], .05)

    def cls(x):
        return "NOISE-BAND" if x["band"] > t_band else "NOISE-LOCAL" if x["local"] > t_local else "FADE" if x["own"] < t_own else "NEITHER"

    out = {"thresholds_dB": {"T_own": t_own, "T_band": t_band, "T_local": t_local}, "groups": {}}
    for g, v in res.items():
        c = collections.Counter(cls(x) for x in v)
        by_snr = collections.defaultdict(collections.Counter)
        for x in v:
            s = x["snr"]
            by_snr["-10..-5" if s <= -5 else "-5..0" if s <= 0 else "0..5" if s <= 5 else ">5"][cls(x)] += 1
        out["groups"][g] = {"n": len(v), "classes": dict(c), "share": {k: round(n / len(v), 4) for k, n in c.items()},
                            "d_own_dB": B.dist(v, "own"), "d_band_dB": B.dist(v, "band"), "d_local_dB": B.dist(v, "local"),
                            "by_snr": {k: dict(n) for k, n in by_snr.items()},
                            "window_start": {name: sum(1 for x in v if lo <= x["start"] <= hi) for name, lo, hi in (("first (0..7)", 0, 7), ("middle", 8, 35), ("last (36..43)", 36, 43))}}
    json.dump(out, open(os.path.join(B.OUT, "f1-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
