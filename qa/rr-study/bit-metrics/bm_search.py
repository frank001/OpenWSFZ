#!/usr/bin/env python3
"""SEARCH-PROBE (ruling 2026-12-13-1143 section 2, the Product Owner's "proceed"): does a higher candidate cap or a lower score threshold find the messages we miss?

  python bm_search.py stage1                 # the 105 cycles of the 108 MISS-109 rows, arms base / CAP / THR / BOTH
  python bm_search.py stage2 --arms BOTH,B8  # the whole night, base against the named arms

The shipped library (pinned), the live flags and the daemon's time budget; only ftz_params_t.min_score and .max_candidates differ between arms. No build.
A zero leaves the engine's default: base passes (0, 0). max_candidates is passed only by the CAP arms (an explicit 140 would also cut the residual rounds' cap from 200);
with 256 the residual cap stays 200. min_score acts on round 0 only.
NEW message (the K1 rule): published by the arm, not by the base arm and not in our live ALL.TXT of the cycle. LOST: published by base, not by the arm.
Published = the native rows that pass lean's text filter, OSD-tier rows excluded (the daemon holds those to its heard-callsign filter, which is not reproduced here; counted apart).
Matched = equals a WSJT-X message of the cycle within +-10 Hz. Others are judged by CALL-CHECK. Counts only on stdout (HK-037).
"""
from __future__ import annotations

import argparse
import collections
import ctypes as C
import json
import os
import statistics
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_miss109 as M  # noqa: E402

R, S = M.R, M.S
ARMS = {"base": (0, 0), "CAP": (256, 0), "THR": (0, 7), "BOTH": (256, 7), "B8": (256, 8)}      # (max_candidates, min_score); 0 = the engine's default
BUDGET_MS, FLAG_BUDGET = 13000 - 250, 2                                         # Ft8Decoder.SubtractionCycleBudget - CoherentFallbackPublishReserve
T_NEAR, F_AT, F_WIDE = 0.16, 2.0, 10.0
STAGE1_ARMS = ("base", "CAP", "THR", "BOTH")
assert BUDGET_MS == 12750


class Arm(S.Shipped):
    def set_arm(self, name):
        self.max_c, self.min_sc = ARMS[name]

    def decode_arm(self, pcm):
        probe = S.Probe(C.sizeof(S.Probe), S.PROBE_CAP, 0, 0, C.cast(self.rows, C.POINTER(S.ProbeRow)))
        p = S.Params()
        p.struct_size, p.threads, p.flags, p.thin, p.time_osr, p.freq_osr = C.sizeof(S.Params), self.threads, S.FLAGS | FLAG_BUDGET, 1, 4, 4
        p.max_candidates, p.min_score, p.budget_ms = self.max_c, self.min_sc, BUDGET_MS
        p.probe = C.addressof(probe)
        res = (S.Result * S.MAX_RESULTS)()
        tiers, rounds = (C.c_uint8 * S.MAX_RESULTS)(), (C.c_uint8 * S.MAX_RESULTS)()
        stats = (C.c_uint8 * S.STATS_BYTES)()
        C.cast(stats, C.POINTER(C.c_int32))[0] = S.STATS_BYTES
        t0 = time.perf_counter()
        n = self.d.ftz_decode_cycle(S.pptr(pcm), len(pcm), C.byref(p), res, S.MAX_RESULTS, tiers, rounds, stats)
        wall = time.perf_counter() - t0
        assert n >= 0 and probe.overflow == 0, (n, probe.overflow)
        ints = C.cast(stats, C.POINTER(C.c_int32))
        longs = C.cast(C.addressof(stats) + 80, C.POINTER(C.c_int64))
        cands = [(r.freq_hz, r.time_s) for r in self.rows[:probe.n] if r.kind == S.KIND_CAND and r.round == 0]
        return {"results": [(res[i].freq_hz, res[i].dt, int(tiers[i]), res[i].message.decode("ascii", "replace")) for i in range(n)], "cands": cands,
                "cpu_us": int(longs[13]), "wall_ms": wall * 1000.0, "abandoned": int(ints[6])}


def decode_cycles(stamps, arms, threads):
    """{arm: {stamp: record}}. Arms are interleaved cycle by cycle, one cycle at a time, so that all see the same machine load."""
    dec = Arm(threads)
    out = {a: {} for a in arms}
    t0 = time.time()
    for i, stamp in enumerate(stamps):
        pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
        for a in arms:
            dec.set_arm(a)
            out[a][stamp] = dec.decode_arm(pcm)
        if i % 200 == 199:
            print(f"  {i + 1}/{len(stamps)} cycles  {time.time() - t0:.0f} s", flush=True)
    return out


def analyse(run, arms, night, stamps):
    """Per arm, against base: new / lost messages, CALL-CHECK of the new non-WSJT-X ones, CPU."""
    texts = sorted({m for a in run for st in run[a] for _f, _d, _t, m in run[a][st]["results"]})
    ok, used = R.plausible(texts)

    def published(rec):
        return {S.norm(m): (f, m) for f, _d, tier, m in rec["results"] if tier != S.TIER_OSD and ok[m]}

    live = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} for st in stamps}
    ws = {st: [(S.norm(w["message"]), w["freq_hz"]) for w in night["ws"].get(st, [])] for st in stamps}

    def matched(st, n, f):
        return any(wn == n and abs(wf - f) <= 10 for wn, wf in ws[st])

    base = {st: published(run["base"][st]) for st in stamps}
    out, others = {}, {}
    for a in arms:
        new_m, new_o, lost_m, lost_o, osd_new = 0, [], 0, 0, 0
        for st in stamps:
            pub = published(run[a][st])
            for n, (f, m) in pub.items():
                if n in base[st] or n in live[st]:
                    continue
                if matched(st, n, f):
                    new_m += 1
                else:
                    new_o.append((st, m))
            for n, (f, _m) in base[st].items():
                if n not in pub:
                    if matched(st, n, f):
                        lost_m += 1
                    else:
                        lost_o += 1
            base_osd = {S.norm(m) for _f, _d, tier, m in run["base"][st]["results"] if tier == S.TIER_OSD}
            osd_new += sum(tier == S.TIER_OSD and S.norm(m) not in base_osd and S.norm(m) not in live[st] for _f, _d, tier, m in run[a][st]["results"])
        others[a] = new_o
        cpu = [run[a][st]["cpu_us"] / 1000.0 for st in stamps]
        wall = sorted(run[a][st]["wall_ms"] for st in stamps)
        out[a] = {"new_matched": new_m, "new_not_wsjtx": len(new_o), "lost_matched": lost_m, "lost_not_wsjtx": lost_o, "net_matched": new_m - lost_m,
                  "matched_published_total": sum(matched(st, n, f) for st in stamps for n, (f, _m) in published(run[a][st]).items()), "new_OSD_tier_rows_not_counted": osd_new,
                  "cpu_ms_per_cycle_mean": round(statistics.fmean(cpu), 1), "cpu_ms_per_cycle_median": round(statistics.median(cpu), 1),
                  "cpu_ms_per_cycle_p95": round(sorted(cpu)[int(0.95 * (len(cpu) - 1))], 1),
                  "wall_ms_median": round(statistics.median(wall), 1), "wall_ms_p95": round(wall[int(0.95 * (len(wall) - 1))], 1), "wall_ms_max": round(wall[-1], 1),
                  "abandoned_cycles": sum(run[a][st]["abandoned"] for st in stamps), "cycles_round0_count_ge_140": sum(len(run[a][st]["cands"]) >= 140 for st in stamps),
                  "cycles_round0_count_ge_256": sum(len(run[a][st]["cands"]) >= 256 for st in stamps)}
    cc = call_check(others, night)
    for a in arms:
        out[a]["new_not_wsjtx_call_check"] = cc[a]
    return out, used


def call_check(others, night):
    CC = R.CC
    where = collections.defaultdict(set)
    for side in ("ws", "ow"):
        for ts, rs in night[side].items():
            for r in rs:
                for c in CC.fields(r["message"])[0]:
                    where[c].add((ts, S.norm(r["message"])))
    calls_all = sorted({c for rows in others.values() for _t, m in rows for c in CC.fields(m)[0]})
    judged = R.judge_calls(calls_all) if calls_all else {}
    out = {}
    for a, rows in others.items():
        tot = collections.Counter()
        for ts, msg in rows:
            calls, nf = CC.fields(msg)
            if not calls:
                tot["not_testable"] += 1
                continue
            me = (ts, S.norm(msg))
            shape = all(judged[c][0] and judged[c][1] for c in calls)
            seen = all(where.get(c, set()) - {me} for c in calls)
            pair = nf != 2 or len(calls) != 2 or bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {me})
            tot["pass" if shape and seen and pair else "fail"] += 1
        out[a] = {k: tot[k] for k in ("pass", "fail", "not_testable")}
    return out


def miss_rows(night):
    """The 108 MISS-109 rows and, of them, the 85 with no base-probe round-0 candidate within +-10 Hz and +-0.16 s."""
    info = json.load(open(os.path.join(S.OUT, "run_info.json")))
    probe = {}
    for line in open(os.path.join(S.OUT, "probe.jsonl"), encoding="utf-8"):
        p = json.loads(line)
        probe[p["stamp"]] = p
    rows, _ = M.the_rows(night, probe)
    d = info["delta_s"]
    words = {}
    for stamp, f, dt, _snr in rows:
        ws = [w for w in night["ws"][stamp] if w["freq_hz"] == f and w["dt"] == dt]
        words[(stamp, f, dt)] = {S.norm(w["message"]) for w in ws}

    def near(cands, f, t, hz):
        return any(abs(cf - f) <= hz and abs(ct - t) <= T_NEAR for cf, ct in cands)

    none = [(st, f, dt) for st, f, dt, _s in rows
            if not near([(c["f"], c["t"]) for c in probe[st]["cands"] if c["round"] == 0], f, dt + d, F_WIDE)]
    return rows, none, words, d, near


def stage1(a):
    night = S.read_night()
    rows, none, words, delta, near = miss_rows(night)
    stamps = sorted({r[0] for r in rows})
    assert (len(rows), len(stamps)) == (108, 105), (len(rows), len(stamps))
    run = decode_cycles(stamps, list(STAGE1_ARMS), a.threads)
    json.dump(run, open(os.path.join(S.OUT, "search_stage1_run.json"), "w"))
    table, used = analyse(run, list(STAGE1_ARMS), night, stamps)
    ok, _ = R.plausible(sorted({m for x in run for st in run[x] for _f, _d, _t, m in run[x][st]["results"]}))
    live = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} for st in stamps}
    for arm in STAGE1_ARMS:
        got = 0
        for st, f, dt, _snr in rows:
            want = words[(st, f, dt)]
            have = {S.norm(m) for rf, _d, tier, m in run[arm][st]["results"] if tier != S.TIER_OSD and ok[m] and abs(rf - f) <= 10}
            base = {S.norm(m) for _rf, _d, tier, m in run["base"][st]["results"] if tier != S.TIER_OSD}
            got += int(any(n in have and n not in base and n not in live[st] for n in want))
        table[arm]["of_108_decoded_and_new"] = got
        table[arm]["of_the_85_now_with_a_candidate_within_2Hz_0.16s"] = sum(near(run[arm][st]["cands"], f, dt + delta, F_AT) for st, f, dt in none)
    out = {"rows": len(rows), "no_candidate_rows": len(none), "cycles": len(stamps), "arms": table, "filter_assemblies_sha256": used,
           "shipped_sha256": S.sha(S.SHIPPED), "shipped_pin": S.SHIPPED_PIN, "script_sha256": S.sha(os.path.abspath(__file__))}
    json.dump(out, open(os.path.join(S.OUT, "search_stage1.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


def stage2(a):
    night = S.read_night()
    stamps = S.cycle_list()
    arms = ["base"] + a.arms.split(",")
    assert len(arms) > 1 and all(x in ARMS for x in arms)
    run = decode_cycles(stamps, arms, a.threads)
    json.dump(run, open(os.path.join(S.OUT, f"search_stage2_run.json"), "w"))
    table, used = analyse(run, arms, night, stamps)
    out = {"cycles": len(stamps), "arms": table, "filter_assemblies_sha256": used, "shipped_sha256": S.sha(S.SHIPPED), "shipped_pin": S.SHIPPED_PIN,
           "script_sha256": S.sha(os.path.abspath(__file__))}
    json.dump(out, open(os.path.join(S.OUT, f"search_stage2.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["stage1", "stage2"])
    ap.add_argument("--arms", default="BOTH,B8")
    ap.add_argument("--threads", type=int, default=8)
    a = ap.parse_args()
    (stage1 if a.mode == "stage1" else stage2)(a)


if __name__ == "__main__":
    main()
