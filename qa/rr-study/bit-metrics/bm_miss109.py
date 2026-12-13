#!/usr/bin/env python3
"""MISS-109 (ruling 2026-12-13-1135 section 5): where were our candidates for the messages today's tier B decodes at WSJT-X's position but we did not publish?

  python bm_miss109.py

Files of the BIT-METRICS run only (probe.jsonl, attempts.jsonl, the night's ALL.TXT). The rows are re-derived exactly as bm_pw_overlap.py counted them (the same native
metric export on the same positions: it saved counts, not identities), with the text filter added. Nothing else is decoded.
Position = the WSJT-X row's frequency and dt + the run's delta. Candidates: round 0, and the residual rounds (kept ones: outcome != 12), separately.
Classes, first that fits (bounds inclusive):
  M-AT         a candidate within +-2 Hz and +-0.12 s (tier B's search window)
  M-TIME       a candidate within +-2 Hz, none within +-0.12 s
  M-NEAR       a candidate within +-10 Hz, none within +-2 Hz
  M-NONE-CAP   none within +-10 Hz, the cycle's round-0 count reached 140
  M-NONE       none within +-10 Hz, cap not reached
"Nearest" (histograms, a_code / b_code) = smallest (df/2)^2 + (dt/0.12)^2, within the class's window for M-AT. Counts only (HK-037).
"""
from __future__ import annotations

import collections
import ctypes as C
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_report as R  # noqa: E402

S = R.S
CAP, F_AT, T_AT, F_NEAR = 140, 2.0, 0.12, 10.0
NOT_KEPT = 12
CLASSES = ("M-AT", "M-TIME", "M-NEAR", "M-NONE-CAP", "M-NONE")
DF_BINS = (0.5, 1, 2, 3.5, 6.25, 10, 25, 50)
DT_BINS = (0.04, 0.08, 0.12, 0.2, 0.4, 1.0)


def existing_gives(d, pcm, f, t, want):
    res = S.B1.SetsResult()
    raw = (C.c_double * (5 * 174))()
    assert d.ft8_coherent_fallback_sets_at(S.pptr(pcm), len(pcm), float(f), float(t), 0, C.byref(res), raw) == 0
    for o in [res.v3] + list(res.sets):
        if o.bp_rc == 0 and o.bp_crc_ok == 1:
            m = S.unpack(bytes(o.a91))
            if m is not None and S.norm(m) == want:
                return True
    return False


def the_rows(night, probe):
    """[(stamp, message, ws_freq, ws_dt, ws_snr)] for the new-and-right P-W messages after gate + filter that the existing tier B gives at the same position."""
    ours = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} | {S.norm(r["m"]) for r in p["results"]} for st, p in probe.items()}
    by_pos = collections.defaultdict(dict)
    for line in open(os.path.join(S.OUT, "attempts.jsonl"), encoding="utf-8"):
        r = json.loads(line)
        if r["pop"] == "P-W":
            by_pos[(r["stamp"], r["cf"], r["ct"])][r["set"]] = r
    block = [next(s[n] for n in S.BM.ORDER if n in s) for s in by_pos.values()]
    ok, _used = R.plausible(sorted({r["m"] for r in block if r["m"] is not None}))
    new, n_gate = {}, set()
    for r in block:
        if r["m"] is None or not r["f1b"] <= S.T1_DB:
            continue
        n = S.norm(r["m"])
        w = next((w for w in night["ws"].get(r["stamp"], []) if abs(w["freq_hz"] - r["f"]) <= 10 and S.norm(w["message"]) == n), None)
        if w is None or n in ours[r["stamp"]]:
            continue
        n_gate.add((r["stamp"], n))
        if ok[r["m"]]:
            new.setdefault((r["stamp"], n), []).append((r["cf"], r["ct"], w))
    d, rows = S.ref(), []
    for (stamp, n), positions in sorted(new.items()):
        pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
        hit = [w for f, t, w in positions if existing_gives(d, pcm, f, t, n)]
        if hit:
            rows.append((stamp, hit[0]["freq_hz"], hit[0]["dt"], hit[0]["snr"]))
    return rows, {"block_new_right_after_gate": len(n_gate), "after_filter": len(new)}


def classify(cands, f, t, capped):
    """(class, nearest candidate or None, its df, its dt)."""
    near = [(c, c["f"] - f, c["t"] - t) for c in cands]
    key = lambda x: (x[1] / F_AT) ** 2 + (x[2] / T_AT) ** 2
    best = min(near, key=key) if near else (None, None, None)
    at = [x for x in near if abs(x[1]) <= F_AT and abs(x[2]) <= T_AT]
    if at:
        b = min(at, key=key)
        return ("M-AT",) + b
    if any(abs(x[1]) <= F_AT for x in near):
        return ("M-TIME",) + best
    if any(abs(x[1]) <= F_NEAR for x in near):
        return ("M-NEAR",) + best
    return ("M-NONE-CAP" if capped else "M-NONE",) + best


def hist(values, edges):
    labels = [f"<={e}" for e in edges] + [f">{edges[-1]}"]
    out = collections.Counter(next((f"<={e}" for e in edges if v <= e), labels[-1]) for v in values)
    return {k: out[k] for k in labels}


def main():
    night = S.read_night()
    info = json.load(open(os.path.join(S.OUT, "run_info.json")))
    probe = {}
    for line in open(os.path.join(S.OUT, "probe.jsonl"), encoding="utf-8"):
        p = json.loads(line)
        probe[p["stamp"]] = p
    rows, derivation = the_rows(night, probe)
    n0 = {st: sum(c["round"] == 0 for c in p["cands"]) for st, p in probe.items()}
    out = {"derivation": derivation, "rows": len(rows), "distinct_cycles": len({r[0] for r in rows}),
           "rows_in_capped_cycles": sum(n0[r[0]] >= CAP for r in rows), "distinct_cycles_capped": len({r[0] for r in rows if n0[r[0]] >= CAP}),
           "night_cycles_capped": sum(v >= CAP for v in n0.values()), "night_cycles": len(n0), "max_round0_count": max(n0.values())}
    for name, keep in (("round0", lambda c: c["round"] == 0), ("residual", lambda c: c["round"] > 0 and c["outcome"] != NOT_KEPT)):
        got = []
        for stamp, f, dt, snr in rows:
            t = dt + info["delta_s"]
            got.append(classify([c for c in probe[stamp]["cands"] if keep(c)], f, t, n0[stamp] >= CAP) + (snr,))
        out[name] = {
            "classes": {k: sum(g[0] == k for g in got) for k in CLASSES},
            "snr": {k: {b: sum(g[0] == k and R.snr_bin(g[4]) == b for g in got) for _l, _h, b in R.SNR_BINS} for k in CLASSES},
            "nearest_abs_df_hz": hist([abs(g[2]) for g in got if g[1] is not None], DF_BINS),
            "nearest_dt_s_signed": {"candidate_earlier_by_more_than_0.12": sum(g[1] is not None and g[3] < -T_AT for g in got),
                                    "within_0.12": sum(g[1] is not None and abs(g[3]) <= T_AT for g in got),
                                    "candidate_later_by_more_than_0.12": sum(g[1] is not None and g[3] > T_AT for g in got)},
            "nearest_abs_dt_s": hist([abs(g[3]) for g in got if g[1] is not None], DT_BINS),
            "M-AT_a_code_b_code_outcome": {f"a{a} b{b} outcome{o}": v for (a, b, o), v in sorted(collections.Counter((g[1]["a"], g[1]["b"], g[1]["outcome"]) for g in got if g[0] == "M-AT").items())},
        }
    json.dump(out, open(os.path.join(S.OUT, "miss109.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
