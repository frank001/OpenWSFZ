#!/usr/bin/env python3
"""LATE-START bound (ruling 2026-12-12-1137 section 2; go: the Captain, 2026-12-12). How many missed strong signals come back if the symbols with no signal get zero weight?

  python -I bit_profile_latestart.py

Rules, fixed before the run. Lean's instrument (bit_profile.waterfall / extract), BP 50, no OSD. Rows: the G5 TRIED-FAILED (724), all CW (463), all NW (500).
Position: the probe candidate (what a decoder has); the same rules are repeated at the best point of 25, secondary.
"Erase" = set the 3 LLRs of a data symbol to 0 before normalisation.
  base      no erasure.
  a1        CEILING, truth per symbol: erase every data symbol whose TRUE tone is below the midpoint of (signal level, local floor).
  a2        CEILING, truth on the length: erase the first n data symbols, any n in 1..40; a row counts if some n gives the true message.
  b1        BLIND level rule: only when the first Costas block is below the better of the other two by more than the F1 controls' cut (13.0 dB); erase the leading run of data
            symbols whose STRONGEST tone is below the midpoint of (signal level, local floor).
  b2        BLIND ladder: try n = 4, 8, 12, 16, 20 leading symbols erased, accept the first CRC-valid output (no sync test).
  signal level = the higher of the middle and last Costas blocks' median tone power (a decoder knows the Costas tones); local floor = median within 250 Hz, own tones and 1 guard bin excluded.
Counts: "true" = CRC-valid AND equal to WSJT-X's message; "false" = CRC-valid and different (every CRC-valid NW output is false). No bar. Numbers only (HK-037 / NFR-021).
"""
import collections
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B  # noqa: E402
import bit_profile_f1 as F  # noqa: E402
import bit_profile_f1_sync as Y  # noqa: E402

SYNC_CUT_DB = (13.0, 13.5, 13.0)[0]       # f1-sync-summary.json cut_dB[0]; asserted below
A2_MAX, LADDER = 40, (4, 8, 12, 16, 20)


def view(wf, f, t):
    """(per data symbol: the 8 tone dB [58, 8]; signal level; local floor; first-block shortfall)."""
    blocks, tosr, fosr, bins = wf.shape
    fo, fs = divmod(int(round((f * B.SYMBOL_S - int(B.F_MIN_HZ * B.SYMBOL_S)) * fosr)), fosr)
    to, ts = divmod(int(round(t / B.SYMBOL_S * tosr)), tosr)
    tones = np.full((B.DATA_SYMS, 8), np.nan)
    near = np.arange(max(0, fo - F.LOCAL_BINS), min(bins, fo + 8 + F.LOCAL_BINS))
    near = near[(near < fo - F.GUARD) | (near > fo + 7 + F.GUARD)]
    floor = []
    for k, sym in enumerate(B.DATA_POS):
        if 0 <= to + sym < blocks:
            row = wf[to + sym, ts, fs].astype(np.float32) * 0.5 - 120.0
            tones[k] = row[fo:fo + 8]
            floor.append(float(np.median(row[near])))
    own, _ = Y.blocks_db(wf, f, t)
    later = [v for v in own[1:] if v is not None]
    signal = max(later) if later else float(np.nanmax(tones))
    short = 99.0 if own[0] is None else signal - own[0]
    return tones, signal, float(np.median(floor)), short


def decode(d, llr, erase, cws):
    """'true', 'false' or None."""
    x = llr.copy()
    for k in erase:
        x[3 * k:3 * k + 3] = 0.0
    ok, bits = B.ldpc(d, x)
    if not ok:
        return None
    return "true" if cws and any(bits[:77] == [int(v) for v in c[:77]] for c in cws) else "false"


def attempt(d, wf, f, t, cws, truth):
    llr = B.extract(wf, f, t)
    tones, signal, floor, short = view(wf, f, t)
    mid = (signal + floor) / 2.0
    best = np.nanmax(np.where(np.isnan(tones), -200.0, tones), axis=1)
    out = {"base": decode(d, llr, (), cws), "short": short > SYNC_CUT_DB}
    lead = 0
    while lead < B.DATA_SYMS and best[lead] < mid:
        lead += 1
    b1 = range(lead) if out["short"] else range(0)
    out["b1"] = decode(d, llr, b1, cws)
    out["b1_n"] = len(b1)
    out["b2"] = None
    for n in LADDER:
        r = decode(d, llr, range(n), cws)
        if r is not None:
            out["b2"] = r
            break
    if truth is not None:
        hard = truth
        own = [tones[k, B.GRAY[4 * int(hard[3 * k]) + 2 * int(hard[3 * k + 1]) + int(hard[3 * k + 2])]] for k in range(B.DATA_SYMS)]
        out["a1"] = decode(d, llr, [k for k in range(B.DATA_SYMS) if not own[k] >= mid], cws)
        out["a2"] = "true" if any(decode(d, llr, range(n), cws) == "true" for n in range(1, A2_MAX + 1)) else None
    return out


def main():
    cut = json.load(open(os.path.join(B.OUT, "f1-sync-summary.json")))["cut_dB"][0]
    assert cut == SYNC_CUT_DB, cut
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    rows, _ = B.load_population()
    rows.sort(key=lambda r: r["stamp"])
    d = B.lib()
    res = collections.defaultdict(list)
    last = wf = None
    for r in rows:
        s = saved[r["i"]]
        if r["set"] == "TW" and s["group"] != "G5":
            continue
        if r["stamp"] != last:
            last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
        cws = [] if r["set"] == "NW" else [np.array(c, dtype=bool) for c in r["cws"]]
        truth = cws[0] if cws else None
        row = {"snr": r["snr"], "probe": attempt(d, wf, r["f"], r["t"], cws, truth),
               "best": attempt(d, wf, r["f"] + s["df"] * B.STEP_HZ, r["t"] + s["dt"] * B.STEP_S, cws, truth)}
        res["G5 missed" if r["set"] == "TW" else r["set"]].append(row)

    out = {}
    for g, v in res.items():
        out[g] = {"n": len(v)}
        for where in ("probe", "best"):
            t = {"first_block_missing": sum(x[where]["short"] for x in v)}
            for rule in ("base", "a1", "a2", "b1", "b2"):
                c = collections.Counter(x[where].get(rule) for x in v)
                t[rule] = {"true": c["true"], "false": c["false"]}
            t["b1_rows_erased"] = sum(x[where]["b1_n"] > 0 for x in v)
            t["b1_true_and_a2_true"] = sum(x[where]["b1"] == "true" and x[where].get("a2") == "true" for x in v)
            t["b_either_true"] = sum("true" in (x[where]["b1"], x[where]["b2"]) for x in v)
            t["first_block_missing_rows_true"] = {rule: sum(x[where]["short"] and x[where].get(rule) == "true" for x in v) for rule in ("a1", "a2", "b1", "b2")}
            by = collections.defaultdict(collections.Counter)
            for x in v:
                if x["snr"] is not None:
                    b = "-10..-5" if x["snr"] <= -5 else "-5..0" if x["snr"] <= 0 else "0..5" if x["snr"] <= 5 else ">5"
                    by[b]["n"] += 1
                    by[b]["b2 true"] += x[where]["b2"] == "true"
                    by[b]["a2 true"] += x[where].get("a2") == "true"
            t["by_snr"] = {k: dict(c) for k, c in by.items()}
            out[g][where] = t
    json.dump(out, open(os.path.join(B.OUT, "latestart-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
