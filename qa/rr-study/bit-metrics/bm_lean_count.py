#!/usr/bin/env python3
"""LEAN-COUNT (ruling 2026-12-13-1143 section 7): which tier and which candidate rank found Stage 2's new rows (BOTH against base).

  python bm_lean_count.py

Stage 2's records only; nothing is decoded. A record holds, per cycle and arm: results (freq, dt, tier, text), the round-0 candidates (freq, time) IN LIST ORDER
(so rank = position), and the cycle's total CPU and wall time. It does NOT hold the residual round, the START-CUT flag, sync scores or per-stage timings.
A result's source candidate = the round-0 candidates within +-2 Hz and +-0.16 s of it (dt shifted by the measured offset); the best rank of those is taken.
None there = "no round-0 candidate" (a residual round, or an estimate that moved further). Counts only (HK-037).
"""
from __future__ import annotations

import collections
import json
import os
import statistics
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_search as SP  # noqa: E402

R, S = SP.R, SP.S
TIERS = {0: "A", 1: "B", 2: "CQ-AP", 3: "QSO-AP", 4: "OSD"}
F_W, T_W, RANK_CUT = 2.0, 0.16, 140
TIER_B_S = 0.0085366          # native tier-B CPU per attempted candidate, BIT-METRICS probe stats (cpu.json)


def main():
    night = S.read_night()
    run = json.load(open(os.path.join(S.OUT, "search_stage2_run.json")))
    base, both = run["base"], run["BOTH"]
    stamps = sorted(both)
    ok, _used = R.plausible(sorted({m for x in (base, both) for st in stamps for _f, _d, _t, m in x[st]["results"]}))

    def published(rec):
        return {S.norm(m): (f, d, tier, m) for f, d, tier, m in rec["results"] if tier != S.TIER_OSD and ok[m]}

    # time convention: candidate time minus published dt, from tier-A results with exactly one candidate within 2 Hz
    offs = []
    for st in stamps[::10]:
        for f, d, tier, _m in base[st]["results"]:
            if tier == 0:
                near = [t for cf, t in base[st]["cands"] if abs(cf - f) <= F_W]
                if len(near) == 1:
                    offs.append(near[0] - d)
    off = statistics.median(offs)

    rows = []                                                # (kind, stamp, f, d, tier, message)
    others = {}
    for st in stamps:
        b, live = published(base[st]), {S.norm(r["message"]) for r in night["ow"].get(st, [])}
        ws = [(S.norm(w["message"]), w["freq_hz"]) for w in night["ws"].get(st, [])]
        for n, (f, d, tier, m) in published(both[st]).items():
            if n in b or n in live:
                continue
            if any(wn == n and abs(wf - f) <= 10 for wn, wf in ws):
                rows.append(("matched", st, f, d, tier, m))
            else:
                others[(st, m)] = (f, d, tier)
    # the CALL-CHECK passes among the non-WSJT-X rows, judged one at a time with Stage 2's own rule
    for (st, m), (f, d, tier) in sorted(others.items()):
        if SP.call_check({"x": [(st, m)]}, night)["x"]["pass"]:
            rows.append(("pass", st, f, d, tier, m))

    def near(cands, f, t):
        return [i + 1 for i, (cf, ct) in enumerate(cands) if abs(cf - f) <= F_W and abs(ct - t) <= T_W]

    out = {"time_offset_s": round(off, 3), "offset_pairs": len(offs), "rows": {}}
    detail = []
    for kind in ("matched", "pass"):
        sel = [r for r in rows if r[0] == kind]
        c = collections.Counter()
        for _k, st, f, d, tier, _m in sel:
            ranks = near(both[st]["cands"], f, d + off)
            if not ranks:
                where = "no round-0 candidate"
            elif min(ranks) <= RANK_CUT:
                where = "rank<=140, base had one there" if near(base[st]["cands"], f, d + off) else "rank<=140, base had none there"
            else:
                where = "rank 141-256"
            c[(TIERS[tier], where)] += 1
            detail.append((kind, tier, where))
        out["rows"][kind] = {"n": len(sel), "by_tier": dict(collections.Counter(TIERS[r[4]] for r in sel)),
                             "by_tier_and_candidate": {f"{t} | {w}": v for (t, w), v in sorted(c.items())}}

    n = len(stamps)
    cpu_base = statistics.fmean(base[st]["cpu_us"] for st in stamps) / 1e6
    cpu_both = statistics.fmean(both[st]["cpu_us"] for st in stamps) / 1e6
    n_base = statistics.fmean(len(base[st]["cands"]) for st in stamps)
    n_both = statistics.fmean(len(both[st]["cands"]) for st in stamps)
    beyond = statistics.fmean(max(0, len(both[st]["cands"]) - RANK_CUT) for st in stamps)
    l1_cpu = cpu_both - beyond * TIER_B_S
    lost = sum(1 for _k, tier, w in detail if _k == "matched" and tier == 1 and w == "rank 141-256")
    lost_p = sum(1 for _k, tier, w in detail if _k == "pass" and tier == 1 and w == "rank 141-256")
    out["cpu"] = {"cycles": n, "base_s": round(cpu_base, 3), "both_s": round(cpu_both, 3), "extra_s": round(cpu_both - cpu_base, 3),
                  "round0_candidates_per_cycle": {"base": round(n_base, 1), "both": round(n_both, 1), "extra": round(n_both - n_base, 1), "beyond_rank_140": round(beyond, 1)},
                  "estimate_tier_b_per_attempt_s": TIER_B_S, "estimate_extra_if_every_extra_candidate_goes_to_tier_b_s": round((n_both - n_base) * TIER_B_S, 3)}
    out["L1_estimate"] = {"cpu_s": round(l1_cpu, 3), "over_base_pct": round(100 * (l1_cpu / cpu_base - 1), 1),
                          "matched_kept": out["rows"]["matched"]["n"] - lost, "passes_kept": out["rows"]["pass"]["n"] - lost_p}
    json.dump(out, open(os.path.join(S.OUT, "lean_count.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
