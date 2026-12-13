#!/usr/bin/env python3
"""OSD-WEAK replay analysis (spec 2026-12-13-1513 section 4 with amendment 1): night 20261212_2351, one binary, decoder.osdWeak OFF against ON.

  python osd_weak_replay.py

Reads _qa-scratch/osd-weak/runs/{OFF,ON}-{rows.csv,cycles.csv,summary.txt}; rows.csv holds message text and is read by code only (HK-037 / NFR-021). Output = counts.
New unlisted rows are judged ONLY by tests the gate did not use (GATE-WIDE section 4): T-PAIR and T-GRID, pool = WSJT-X's ALL.TXT + the OFF arm's non-OSD rows.
"""
from __future__ import annotations

import collections
import csv
import json
import os
import random
import statistics
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_report as R  # noqa: E402  (brings bm_study as S, call_check as CC)
import call_check_grid as GR  # noqa: E402

S, CC = R.S, R.CC
RUNS = r"D:\Projects\claude\_qa-scratch\osd-weak\runs"
DESK_WORDS = r"D:\Projects\claude\_qa-scratch\gate-wide\words.jsonl"
RESULTS = os.path.join(HERE, "..", "results", "2026-12-13-osd-weak")
MATCH_HZ, HALF_HZ, HALF_S, SEED_KREAL, N_KREAL = 10.0, 10.0, 0.16, 20261213, 2000


def rows(label):
    out = []
    with open(os.path.join(RUNS, f"{label}-rows.csv"), encoding="utf-8") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) == 7 and c[0] != "stamp":
                out.append({"ts": c[0], "f": float(c[1]), "dt": float(c[2]), "snr": float(c[3]), "batch": int(c[4]), "m": c[5], "osd": c[6] == "1"})
    return out


def run_info(label):
    with open(os.path.join(RUNS, f"{label}-cycles.csv"), newline="") as fh:
        cyc = list(csv.DictReader(fh))
    kv = dict(x.split("=") for x in open(os.path.join(RUNS, f"{label}-summary.txt")).read().split())
    col = lambda name: [float(c[name]) for c in cyc]
    pct = lambda v, p: round(sorted(v)[int(p * (len(v) - 1))], 3)
    total = lambda name: int(sum(x for x in col(name) if x >= 0))
    lean = [x / 1000.0 for x in col("leanCpuMs")]
    return {"cycles": len(cyc), "rows": total("rows"), "decoder_cpu_s_per_cycle_median": pct(lean, 0.5), "decoder_cpu_s_per_cycle_p95": pct(lean, 0.95),
            "decoder_cpu_s_per_cycle_mean": round(sum(lean) / len(lean), 3), "process_cpu_s_per_cycle": round(float(kv["processCpuS"]) / len(cyc), 3),
            "decode_wall_ms_median": pct(col("wallMs"), 0.5), "decode_wall_ms_p95": pct(col("wallMs"), 0.95), "decode_wall_ms_max": pct(col("wallMs"), 1.0),
            "osdw_cpu_ms_median": pct(col("osdwCpuMs"), 0.5), "osdw_cpu_ms_p95": pct(col("osdwCpuMs"), 0.95), "osdw_cpu_ms_max": pct(col("osdwCpuMs"), 1.0),
            "abandoned_cycles": sum(int(c["abandoned"]) > 0 for c in cyc), "osdw_attempts": total("osdwAttempts"), "osdw_crc": total("osdwCrc"),
            "osd_published": total("osdPublished"), "osd_gated_out": total("osdGatedOut")}


def main():
    off, on = rows("OFF"), rows("ON")
    night = S.read_night()
    ws = night["ws"]
    res = {"OFF": run_info("OFF"), "ON": run_info("ON"), "wsjtx_rows": sum(len(v) for v in ws.values())}
    norm = S.norm

    full = lambda r: (r["ts"], r["f"], r["dt"], r["snr"], r["batch"], r["m"])
    a, b = collections.Counter(full(r) for r in off if not r["osd"]), collections.Counter(full(r) for r in on if not r["osd"])
    res["1_non_OSD_rows"] = {"OFF": sum(a.values()), "ON": sum(b.values()), "identical": sum((a & b).values()), "only_OFF": sum((a - b).values()), "only_ON": sum((b - a).values())}

    # new and lost rows by (cycle, message); a surplus copy of a key is a row of its own
    key = lambda r: (r["ts"], norm(r["m"]))
    have = collections.Counter(key(r) for r in off)
    new = []
    for r in on:
        if have[key(r)] > 0:
            have[key(r)] -= 1
        else:
            new.append(r)
    lost_keys = have
    lost = collections.Counter()
    for r in off:
        if lost_keys[key(r)] > 0:
            lost_keys[key(r)] -= 1
            lost["OSD" if r["osd"] else f"batch {r['batch']}"] += 1
    res["3_lost_rows"] = {"total": sum(lost.values()), **lost}

    non_osd = [r for r in off if not r["osd"]]
    pool = [(st, r["message"]) for st, rs in ws.items() for r in rs] + [(r["ts"], r["m"]) for r in non_osd]
    where = collections.defaultdict(set)
    sent = collections.defaultdict(list)
    for ts, msg in pool:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, norm(msg)))
        g = GR.sender_grid(msg)
        if g:
            sent[g[0]].append((ts, norm(msg), g[1]))

    def two_call(msg):
        calls, nf = CC.fields(msg)
        return nf == 2 and len(calls) == 2

    def pair_ok(ts, msg):
        calls, _ = CC.fields(msg)
        return bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {(ts, norm(msg))})

    def grid_result(ts, msg):
        g = GR.sender_grid(msg)
        if not g:
            return None
        others = {grid for t2, n2, grid in sent.get(g[0], []) if (t2, n2) != (ts, norm(msg))}
        return None if not others else g[1] in others

    def judge(ts, msg):
        _calls, nf = CC.fields(msg)
        if nf == 3:
            return "nj"
        tests = [pair_ok(ts, msg)] if two_call(msg) else []
        g = grid_result(ts, msg)
        if g is not None:
            tests.append(g)
        return "nj" if not tests else ("pass" if all(tests) else "fail")

    # the dt offset between the two programs, from matched rows of the OFF arm
    diffs = []
    matched_two = []
    for r in non_osd:
        same = [w for w in ws.get(r["ts"], []) if norm(w["message"]) == norm(r["m"])]
        if same:
            diffs.append(r["dt"] - same[0]["dt"])
            if two_call(r["m"]):
                matched_two.append((r["ts"], r["m"]))
    delta = statistics.median(diffs)

    c, snr = collections.Counter(), collections.Counter()
    for r in new:
        ts, msg = r["ts"], r["m"]
        c["rows"] += 1
        c["rows_tier_OSD"] += r["osd"]
        same = [w for w in ws.get(ts, []) if norm(w["message"]) == norm(msg)]
        near = [w for w in same if abs(w["freq_hz"] - r["f"]) <= MATCH_HZ]
        if near:
            c["matched"] += 1
            snr[R.snr_bin(near[0]["snr"])] += 1
            continue
        if same:
            c["in_WSJTX_beyond_10Hz"] += 1
            continue
        v = judge(ts, msg)
        c[f"unlisted_{v}"] += 1
        if any(abs(w["freq_hz"] - r["f"]) <= HALF_HZ and abs(w["dt"] + delta - r["dt"]) <= HALF_S for w in ws.get(ts, [])):
            c[f"unlisted_half_real_window_{v}"] += 1
    keys = ("rows", "rows_tier_OSD", "matched", "in_WSJTX_beyond_10Hz", "unlisted_pass", "unlisted_fail", "unlisted_nj",
            "unlisted_half_real_window_pass", "unlisted_half_real_window_fail", "unlisted_half_real_window_nj")
    G = c["matched"] + c["unlisted_pass"] - c["unlisted_half_real_window_pass"]
    F = c["unlisted_fail"]
    judged = c["unlisted_pass"] + c["unlisted_fail"]
    res["2_new_rows"] = {**{k: c[k] for k in keys}, "G": G, "F": F, "G_to_F": round(G / F, 2) if F else None, "G_pp_of_wsjtx": round(100 * G / res["wsjtx_rows"], 4),
                         "unlisted_pass_rate": round(c["unlisted_pass"] / judged, 4) if judged else None, "matched_by_wsjtx_snr": {b_: snr[b_] for _l, _h, b_ in R.SNR_BINS},
                         "desk_round0_probe_gate": {"G": 244, "matched": 120, "F": 51}}

    desk = set()
    with open(DESK_WORDS, encoding="utf-8") as fh:
        for line in fh:
            w = json.loads(line)
            if w["arm"] == "COH" and w["m"] is not None:
                desk.add((w["stamp"], norm(w["m"])))
    res["faithfulness"] = {"new_rows": len(new), "among_desk_W_COH_words": sum(key(r) in desk for r in new)}
    res["5_osd_gated_out"] = {"OFF": res["OFF"]["osd_gated_out"], "ON": res["ON"]["osd_gated_out"]}

    kreal = random.Random(SEED_KREAL).sample(matched_two, min(N_KREAL, len(matched_two)))
    res["K_REAL_pair"] = {"rows": len(kreal), "pass": sum(pair_ok(ts, m) for ts, m in kreal)}
    res["dt_offset_s"] = round(delta, 3)
    res["library_sha256"] = S.sha(r"D:\Projects\claude\_qa-scratch\osd-weak\harness\bin\Release\net10.0\libft8.dll")

    os.makedirs(RESULTS, exist_ok=True)
    json.dump(res, open(os.path.join(RESULTS, "osd-weak-replay.json"), "w"), indent=1)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
