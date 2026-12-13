#!/usr/bin/env python3
"""OSD-ACT (spec 2026-12-13-1643): how many OSD rows of the OSD-WEAK replay's ON arm pass a stricter LIVE test. Counts only, no line.

  python osd_act.py

Tier split: the replay rows do not say which OSD step made them; RESCUE = an OSD row whose (cycle, message) the OFF arm also published as OSD, WEAK = the other OSD rows.
Classes: REAL-W / U-PASS / U-FAIL / NJ, the replay's own judge (T-PAIR / T-GRID over WSJT-X + the OFF arm's non-OSD rows), applied to both steps.
Live tests: causal, on our non-OSD, non-cross-cycle (batches 3 and 4 left out) rows of EARLIER cycles only.
HK-037 / NFR-021: texts and calls stay in this process; output is counts.
"""
from __future__ import annotations

import collections
import datetime
import json
import os
import random
import statistics
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import osd_weak_replay as W  # noqa: E402  (rows(), bm_study as S, call_check as CC, sender_grid)

S, CC, GR = W.S, W.CC, W.GR
RESULTS = os.path.join(HERE, "..", "results", "2026-12-13-osd-act")
SCRATCH = r"D:\Projects\claude\_qa-scratch\osd-act"
WINDOW = datetime.timedelta(minutes=60)
XC_BATCHES = (3, 4)                       # Ft8Decoder.LeanBatchXc, LeanBatchXcRound
MATCH_HZ, HALF_HZ, HALF_S, SEED, N_YARD = 10.0, 10.0, 0.16, 20261213, 2000
CLASSES = ("REAL-W", "U-PASS", "U-FAIL", "NJ")


def main():
    off, on = W.rows("OFF"), W.rows("ON")
    night = S.read_night()
    ws = night["ws"]
    norm = S.norm
    when = lambda ts: datetime.datetime.strptime(ts, "%y%m%d_%H%M%S")

    def two_call(msg):
        calls, nf = CC.fields(msg)
        return nf == 2 and len(calls) == 2

    # ---- the night-wide judge (the replay's)
    non_osd_off = [r for r in off if not r["osd"]]
    where = collections.defaultdict(set)
    sent = collections.defaultdict(list)
    for ts, msg in [(st, r["message"]) for st, rs in ws.items() for r in rs] + [(r["ts"], r["m"]) for r in non_osd_off]:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, norm(msg)))
        g = GR.sender_grid(msg)
        if g:
            sent[g[0]].append((ts, norm(msg), g[1]))

    def klass(r):
        ts, msg = r["ts"], r["m"]
        if any(norm(w["message"]) == norm(msg) and abs(w["freq_hz"] - r["f"]) <= MATCH_HZ for w in ws.get(ts, [])):
            return "REAL-W"
        calls, nf = CC.fields(msg)
        if nf == 3:
            return "NJ"
        me = (ts, norm(msg))
        tests = [bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {me})] if two_call(msg) else []
        g = GR.sender_grid(msg)
        if g:
            others = {grid for t2, n2, grid in sent.get(g[0], []) if (t2, n2) != me}
            if others:
                tests.append(g[1] in others)
        return "NJ" if not tests else ("U-PASS" if all(tests) else "U-FAIL")

    # ---- the live tests, causal
    store = [r for r in on if not r["osd"] and r["batch"] not in XC_BATCHES]
    by_cycle = collections.defaultdict(list)
    for r in store:
        by_cycle[r["ts"]].append(r["m"])
    yard_pool = [r for r in on if not r["osd"] and any(norm(w["message"]) == norm(r["m"]) for w in ws.get(r["ts"], []))]
    yard = random.Random(SEED).sample(yard_pool, min(N_YARD, len(yard_pool)))
    osd_rows = [r for r in on if r["osd"]]
    todo = collections.defaultdict(list)
    for r in osd_rows + yard:
        todo[r["ts"]].append(r)

    pair_last, grid_seen, verdict = {}, collections.defaultdict(set), {}
    for ts in sorted(set(by_cycle) | set(todo)):
        now = when(ts)
        for r in todo.get(ts, []):
            msg = r["m"]
            v = {}
            if two_call(msg):
                last = pair_last.get(frozenset(CC.fields(msg)[0]))
                v["L-PAIR"] = last is not None and now - last <= WINDOW
                v["L-PAIR-ANY"] = last is not None
            g = GR.sender_grid(msg)
            if g:
                v["L-GRID"] = g[1] in grid_seen.get(g[0], ())
            applicable = [v[k] for k in ("L-PAIR", "L-GRID") if k in v]
            v["ACT"] = bool(applicable) and all(applicable)
            verdict[id(r)] = v
        for msg in by_cycle.get(ts, []):                       # recorded only after this cycle was judged
            if two_call(msg):
                pair_last[frozenset(CC.fields(msg)[0])] = now
            g = GR.sender_grid(msg)
            if g:
                grid_seen[g[0]].add(g[1])

    # ---- tiers
    off_osd = collections.Counter((r["ts"], norm(r["m"])) for r in off if r["osd"])
    tier = {}
    for r in osd_rows:
        k = (r["ts"], norm(r["m"]))
        if off_osd[k] > 0:
            off_osd[k] -= 1
            tier[id(r)] = "RESCUE"
        else:
            tier[id(r)] = "WEAK"
    delta = statistics.median(r["dt"] - w["dt"] for r in yard_pool for w in ws.get(r["ts"], []) if norm(w["message"]) == norm(r["m"]))
    cls = {id(r): klass(r) for r in osd_rows}

    def half_real(r):
        if cls[id(r)] == "REAL-W":
            return False
        return any(norm(w["message"]) != norm(r["m"]) and abs(w["freq_hz"] - r["f"]) <= HALF_HZ and abs(w["dt"] + delta - r["dt"]) <= HALF_S for w in ws.get(r["ts"], []))

    def block(rows):
        out = {"rows": len(rows), "by_class": {c: sum(cls[id(r)] == c for r in rows) for c in CLASSES}}
        for name in ("ACT", "L-PAIR", "L-PAIR-ANY", "L-GRID"):
            applies = [r for r in rows if name == "ACT" or name in verdict[id(r)]]
            passed = [r for r in applies if verdict[id(r)][name]]
            out[name] = {"applies_to": len(applies), "passed": len(passed), "passed_by_class": {c: sum(cls[id(r)] == c for r in passed) for c in CLASSES}}
        act = [r for r in rows if verdict[id(r)]["ACT"]]
        out["not_ACT_by_class"] = {c: sum(cls[id(r)] == c for r in rows if not verdict[id(r)]["ACT"]) for c in CLASSES}
        out["ACT_half_real_window"] = sum(half_real(r) for r in act)
        out["REAL-W_share_all"] = round(out["by_class"]["REAL-W"] / max(1, len(rows)), 4)
        out["REAL-W_share_ACT"] = round(out["ACT"]["passed_by_class"]["REAL-W"] / max(1, len(act)), 4)
        return out

    with open(os.path.join(SCRATCH, "desk_act.txt"), "w") as fh:   # per-row verdicts, file order, for the build check (spec 2026-12-13-1649 section 7)
        fh.writelines(f"{int(verdict[id(r)]['ACT'])}\n" for r in osd_rows)
    res = {"rows_on_disk": {"OFF": len(off), "ON": len(on)}, "cross_cycle_rows_left_out_of_store": sum(not r["osd"] and r["batch"] in XC_BATCHES for r in on),
           "store_rows": len(store), "tiers": {t: block([r for r in osd_rows if tier[id(r)] == t]) for t in ("RESCUE", "WEAK")}, "pooled": block(osd_rows)}

    def yard_block(rows):
        out = {"rows": len(rows)}
        for name in ("ACT", "L-PAIR", "L-PAIR-ANY", "L-GRID"):
            applies = [r for r in rows if name == "ACT" or name in verdict[id(r)]]
            out[name] = {"applies_to": len(applies), "passed": sum(verdict[id(r)][name] for r in applies)}
        out["no_test_applies"] = sum(not any(k in verdict[id(r)] for k in ("L-PAIR", "L-GRID")) for r in rows)
        return out

    res["yardstick_ordinary_matched"] = {"population": len(yard_pool), "all": yard_block(yard), "two_call": yard_block([r for r in yard if two_call(r["m"])]),
                                         "other": yard_block([r for r in yard if not two_call(r["m"])])}
    res["dt_offset_s"] = round(delta, 3)
    os.makedirs(RESULTS, exist_ok=True)
    json.dump(res, open(os.path.join(RESULTS, "osd-act.json"), "w"), indent=1)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
