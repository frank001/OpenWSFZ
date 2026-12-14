#!/usr/bin/env python3
"""TB-COST Stage 1 (Architect spec 2026-12-14-1457). Desk only: nothing is decoded. Night 20261212_2351.

  python tb_cost.py

Input: the BIT-METRICS probe records (every candidate with round, score, outcome, b_code; every result with tier and text), the night's two ALL.TXT, the live
daemon logs. Output: counts only, on stdout and in _qa-scratch/tb-cost/stage1.json. HK-037: texts stay in this process and under _qa-scratch.

Definitions
  attempt      a candidate with b_code >= 2 (equals the probe's b_attempted, asserted per cycle).
  decode       a candidate with outcome 5 (FTZ_PO_B_OK), paired with its tier-1 result in the same cycle (nearest in time and frequency);
               counted only if the message passes lean's IsPlausibleMessage (the daemon would not show it otherwise).
  rank         within (cycle, round), over the candidates the round kept (outcome != 12), by score descending, ties in list order. 1 = best.
  cut          floor s: tier B runs only when score >= s.  cap k: only when rank <= k.
  lost         a decode whose candidate is cut. Upper bound for that candidate; knock-on effects (subtraction, later rounds) are not modelled.
"""
from __future__ import annotations

import collections
import glob
import json
import os
import re
import statistics
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_report as R  # noqa: E402  (brings bm_study as S, call_check as CC, plausible(), judge_calls())

S, CC = R.S, R.CC
OUT = r"D:\Projects\claude\_qa-scratch\tb-cost"
PROBE = os.path.join(r"D:\Projects\claude\_qa-scratch\bit-metrics", "probe.jsonl")
LOGS = r"D:\Projects\claude\OpenWSFZ\artefacts\20261212_2351_endurance_run\daemon-logs\*.log"
CYCLES, B_OK, NOT_KEPT, TIER_B = 2439, 5, 12, 1
SAVE_BAR, LOST_BAR = 0.25, 51                      # spec section 1 build line
V0_LO, V0_HI = 0.9, 1.1
DF_HZ, DT_S = 6.25, 0.32                           # pairing window, candidate -> result
CLASSES = ("matched", "pass", "fail", "not_testable")


def live_attempted():
    """{cycle HHMMSS: tier B attempted} from the daemon's 'lean:' lines."""
    pat = re.compile(r"Cycle (\d\d):(\d\d):(\d\d): lean: .*?tierB: eligible=\d+ attempted=(\d+)")
    out = {}
    for path in sorted(glob.glob(LOGS)):
        with open(path, encoding="utf-8", errors="replace") as fh:
            for line in fh:
                m = pat.search(line)
                if m:
                    key = "".join(m.group(1, 2, 3))
                    assert key not in out, "two lean lines for one cycle time"
                    out[key] = int(m.group(4))
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    probe = [json.loads(l) for l in open(PROBE, encoding="utf-8")]
    assert len(probe) == CYCLES

    # ---- V0: probe attempts against the live daemon, cycle by cycle
    live = live_attempted()
    ratios = []
    for p in probe:
        assert sum(c["b"] >= 2 for c in p["cands"]) == p["st"]["b_attempted"]
        key = p["stamp"][-6:]
        if live.get(key):
            ratios.append(p["st"]["b_attempted"] / live[key])
    med = statistics.median(ratios)
    v0 = {"cycles_paired": len(ratios), "live_lean_lines": len(live), "median_ratio": round(med, 4),
          "p05": round(sorted(ratios)[len(ratios) // 20], 4), "p95": round(sorted(ratios)[len(ratios) * 19 // 20], 4),
          "pass": V0_LO <= med <= V0_HI}
    print("V0", json.dumps(v0))
    assert v0["pass"] and len(ratios) >= 0.95 * CYCLES, "V0 failed: T2 is not to be read"

    attempts_total = sum(p["st"]["b_attempted"] for p in probe)
    per_attempt_us = sum(p["st"]["tier_b_cpu_us"] for p in probe) / attempts_total
    mean_total_us = statistics.fmean(p["st"]["total_cpu_us"] for p in probe)

    # ---- pair tier-B decodes with their results
    offs = [c["t"] - r["dt"] for p in probe[::10] for r in p["results"] if r["tier"] == 0
            for near in [[c for c in p["cands"] if c["round"] == 0 and c["outcome"] == 1 and abs(c["f"] - r["f"]) <= 2]] if len(near) == 1 for c in near]
    off = statistics.median(offs)
    ok, used = R.plausible(sorted({r["m"] for p in probe for r in p["results"]}))
    night = S.read_night()
    where = collections.defaultdict(set)
    for side in ("ws", "ow"):
        for ts, rs in night[side].items():
            for r in rs:
                for c in CC.fields(r["message"])[0]:
                    where[c].add((ts, S.norm(r["message"])))
    ws_all = {ts: {S.norm(w["message"]) for w in rs} for ts, rs in night["ws"].items()}
    missing = [p["stamp"] for p in probe if p["stamp"] not in ws_all]

    attempts = []                                  # (round class 0/1, score, rank)
    decodes = []                                   # dict rows
    pairing = collections.Counter()
    for p in probe:
        by_round = collections.defaultdict(list)
        for i, c in enumerate(p["cands"]):
            if c["outcome"] != NOT_KEPT:
                by_round[c["round"]].append((-c["score"], i))
        rank = {i: n + 1 for rows in by_round.values() for n, (_s, i) in enumerate(sorted(rows))}
        ok_c = []
        for i, c in enumerate(p["cands"]):
            if c["b"] >= 2:
                attempts.append((min(c["round"], 1), c["score"], rank[i]))
            if c["outcome"] == B_OK:
                ok_c.append((i, c))
        res = [r for r in p["results"] if r["tier"] == TIER_B]
        pairing["tier_b_candidates"] += len(ok_c)
        pairing["tier_b_results"] += len(res)
        pairs = sorted((abs(c["t"] - off - r["dt"]) / DT_S + abs(c["f"] - r["f"]) / DF_HZ, i, j)
                       for i, c in ok_c for j, r in enumerate(res)
                       if abs(c["t"] - off - r["dt"]) <= DT_S and abs(c["f"] - r["f"]) <= DF_HZ)
        used_c, used_r = set(), set()
        cmap = dict(ok_c)
        for _d, i, j in pairs:
            if i in used_c or j in used_r:
                continue
            used_c.add(i)
            used_r.add(j)
            c, m = cmap[i], res[j]["m"]
            pairing["paired"] += 1
            if not ok[m]:
                pairing["not_plausible_not_counted"] += 1
                continue
            decodes.append({"stamp": p["stamp"], "r": min(c["round"], 1), "score": c["score"], "rank": rank[i], "m": m})

    # ---- class of each decode: matched / CALL-CHECK pass / fail
    for d in decodes:
        d["n"] = S.norm(d["m"])
        d["cls"] = "matched" if d["n"] in ws_all.get(d["stamp"], set()) else None
    R.OUT = OUT                                    # judge_calls() works under this study's scratch folder
    need = sorted({c for d in decodes if d["cls"] is None for c in CC.fields(d["m"])[0]})
    judged = R.judge_calls(need)
    for d in decodes:
        if d["cls"] is not None:
            continue
        calls, nf = CC.fields(d["m"])
        if not calls:
            d["cls"] = "not_testable"
            continue
        me = (d["stamp"], d["n"])
        good = (all(judged[c][0] and judged[c][1] for c in calls)
                and all(where.get(c, set()) - {me} for c in calls)
                and (nf != 2 or len(calls) != 2 or bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {me})))
        d["cls"] = "pass" if good else "fail"

    groups = {"round0": (0,), "residual": (1,), "both": (0, 1)}

    def t1(field, rounds):
        a = collections.Counter(x[1 if field == "score" else 2] for x in attempts if x[0] in rounds)
        dc = collections.defaultdict(collections.Counter)
        for d in decodes:
            if d["r"] in rounds:
                dc[d[field]][d["cls"]] += 1
        return [{field: v, "attempts": a[v], **{k: dc[v][k] for k in CLASSES}} for v in sorted(set(a) | set(dc))]

    def point(rounds, keep):
        """keep(score, rank) -> True if tier B still runs. The cut applies only to the given rounds."""
        removed = sum(1 for r, s, k in attempts if r in rounds and not keep(s, k))
        lost = collections.Counter(d["cls"] for d in decodes if d["r"] in rounds and not keep(d["score"], d["rank"]))
        in_scope = sum(1 for r, _s, _k in attempts if r in rounds)
        saved = removed * per_attempt_us / (mean_total_us * CYCLES)
        assert 0.0 <= saved <= attempts_total * per_attempt_us / (mean_total_us * CYCLES) + 1e-9
        return {"attempts_kept_share_of_scope": round(1 - removed / in_scope, 4), "cpu_saved_share": round(saved, 4),
                "lost": {k: lost[k] for k in CLASSES}, "meets_line": saved >= SAVE_BAR and lost["matched"] <= LOST_BAR}

    scores = sorted({s for _r, s, _k in attempts})
    t2 = {}
    for name, rounds in groups.items():
        t2[name] = {"floor": [{"s": s, **point(rounds, lambda sc, _k, s=s: sc >= s)} for s in scores],
                    "cap": [{"k": k, **point(rounds, lambda _s, rk, k=k: rk <= k)} for k in range(0, max(k for _r, _s, k in attempts) + 1)]}

    meets = [{"rounds": g, "family": f, **x} for g, fam in t2.items() for f, rows in fam.items() for x in rows if x["meets_line"]]
    meets.sort(key=lambda x: (-x["cpu_saved_share"], x["lost"]["matched"]))

    # best saving inside the loss bar, and smallest loss at the saving bar, per group and family
    edge = {}
    for g, fam in t2.items():
        for f, rows in fam.items():
            inside = [x for x in rows if x["lost"]["matched"] <= LOST_BAR]
            at = [x for x in rows if x["cpu_saved_share"] >= SAVE_BAR]
            edge[f"{g} {f}"] = {"max_saving_within_loss_bar": max(inside, key=lambda x: x["cpu_saved_share"]) if inside else None,
                                "min_loss_at_saving_bar": min(at, key=lambda x: x["lost"]["matched"]) if at else None}

    # TC3: share of round-0 tier B decodes from the top half of round-0 attempts by score
    r0 = sorted((s for r, s, _k in attempts if r == 0), reverse=True)
    half = r0[len(r0) // 2]
    d0 = [d["score"] for d in decodes if d["r"] == 0]
    tc3 = {"median_round0_attempt_score": half, "share_above_median": round(sum(s > half for s in d0) / len(d0), 4),
           "share_at_or_above_median": round(sum(s >= half for s in d0) / len(d0), 4)}

    summary = {"v0": v0, "time_offset_s": round(off, 3), "pairing": dict(pairing), "cycles_without_wsjtx_rows": len(missing),
               "attempts": {"round0": sum(a[0] == 0 for a in attempts), "residual": sum(a[0] == 1 for a in attempts)},
               "tier_b_us_per_attempt": round(per_attempt_us, 1), "mean_total_cpu_us": round(mean_total_us),
               "tier_b_share_of_total": round(attempts_total * per_attempt_us / (mean_total_us * CYCLES), 4),
               "decodes": {g: {k: sum(d["cls"] == k and d["r"] in rr for d in decodes) for k in CLASSES} for g, rr in groups.items()},
               "tc3": tc3, "points_meeting_line": len(meets), "best_point": meets[0] if meets else None, "edge": edge,
               "filter_assemblies_sha256": used, "script_sha256": S.sha(os.path.abspath(__file__))}
    full = {**summary, "t1": {f"{g} by {f}": t1(f, rr) for g, rr in groups.items() for f in ("score", "rank")}, "t2": t2}
    with open(os.path.join(OUT, "stage1.json"), "w", encoding="utf-8") as fh:
        json.dump(full, fh, indent=1)
    print(json.dumps(summary, indent=1))


if __name__ == "__main__":
    main()
