#!/usr/bin/env python3
"""TB-RECHECK (Architect spec 2026-12-13-1355 with amendment 1, 83286b66; dossier section 11 #3). Night 20261212_2351.

  python tb_recheck.py run    [--cycles N] [--noise N] [--workers W]   # reference tier B calls; per-call words to the scratch folder
  python tb_recheck.py report                                          # C1, C+, C2 first (a failure stops), then CALL-CHECK and the arms

Positions come from BIT-METRICS's probe.jsonl (shipped v1.19 library, every cycle). The calls go to the REF library's ft8_coherent_fallback_sets_at
(pin 0ef023d5, TB-START 5b's binary). Per call only the walk's word counts (walk_set >= 0, walk_a91), then F1b <= T1, then IsPlausibleMessage.
Arms: P2 = tier B at f0 + 0.05 Hz; FG = f0 - 1.5625 Hz, then f0 + 1.5625 Hz only if the first gave no word passing F1b; C0 = f0 again (control).
C+ = the same call at (f0, t0) on the round-0 positions where tier A failed and the probe says tier B was CRC-valid (b_code 6).
No build, no replay, no src/ or native/ change.
HK-037 / NFR-021: texts are written only under _qa-scratch/tb-recheck (outside git) and read by code only; stdout and the committed JSON carry counts.
"""
from __future__ import annotations

import argparse
import collections
import ctypes as C
import json
import os
import random
import statistics
import sys
import time
from concurrent.futures import ProcessPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_report as R  # noqa: E402  (brings bm_study as S, call_check as CC, plausible(), judge_calls())
import call_check_grid as GR  # noqa: E402

S, CC, B1, GF = R.S, R.CC, R.S.B1, R.S.GF

OUT = r"D:\Projects\claude\_qa-scratch\tb-recheck"
RESULTS = os.path.join(HERE, "..", "results", "2026-12-13-tb-recheck")
BM_OUT = S.OUT                                         # BIT-METRICS's scratch folder: probe.jsonl, run_info.json
P2_DF, FG_DF = 0.05, 1.5625
C1_MAX, CPLUS_MIN = 0.005, 0.99
BAR_PP, BAR_RATIO = 0.26, 2.8
HALF_HZ, HALF_S, MATCH_HZ = 10.0, 0.16, 10.0
N_POWS, N_CPLUS, N_KREAL = 213110, 3777, 2000
assert (P2_DF, FG_DF, C1_MAX, CPLUS_MIN, BAR_PP, BAR_RATIO) == (0.05, 3.125 / 2, 0.005, 0.99, 0.26, 2.8)
assert (S.T1_DB, S.SEED_CYCLES, S.SEED_NOISE, S.N_NOISE) == (17.552446, 20261213, 20261214, 20000)
assert S.REF_PIN.startswith("0ef023d5") and S.SHIPPED_PIN.startswith("75c07885")


def load_probe():
    probe = {}
    with open(os.path.join(BM_OUT, "probe.jsonl"), encoding="utf-8") as fh:
        for line in fh:
            r = json.loads(line)
            probe[r["stamp"]] = r
    return probe


def is_c_plus(c):
    return c["round"] == 0 and c["a"] != 1 and c["b"] == 6


# ------------------------------------------------------------------------------------------------------------------ run
def call(pcm, f, t):
    """One reference tier B at (f, t). -> (word dict or None). The word is the walk's only (amendment 1)."""
    res = B1.SetsResult()
    rc = S.ref().ft8_coherent_fallback_sets_at(S.pptr(pcm), len(pcm), float(f), float(t), 0, C.byref(res), None)
    assert rc == 0, ("reference tier B fault", rc)
    if res.walk_set < 0:
        return None
    return {"f": float(f + res.est_df_hz), "t": float(t + res.est_dt_s), "m": S.unpack(bytes(res.walk_a91)), "f1b": float(GF.costas_snr_noise_ref_db(pcm, f, t))}


def work(task):
    stamp, pows, cplus, noise, busy = task
    pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
    recs, calls = [], collections.Counter()

    def one(pop, arm, f0, t0, f):
        calls[f"{pop} {arm}"] += 1
        w = call(pcm, f, t0)
        if w is not None:
            recs.append({"pop": pop, "arm": arm, "stamp": stamp, "cf": f0, "ct": t0, **w})
        return w

    def fg(pop, f0, t0):
        w = one(pop, "FG", f0, t0, f0 - FG_DF)
        if w is None or not w["f1b"] <= S.T1_DB:          # a NaN F1b compares false: nothing passed
            one(pop, "FG", f0, t0, f0 + FG_DF)

    for f0, t0 in pows:
        one("P", "C0", f0, t0, f0)
        one("P", "P2", f0, t0, f0 + P2_DF)
        fg("P", f0, t0)
    for f0, t0 in cplus:
        one("P", "C+", f0, t0, f0)
    for k in noise:
        f0, t0 = S.noise_position(k, busy)
        one("N", "P2", f0, t0, f0 + P2_DF)
        fg("N", f0, t0)
    return recs, calls, {"P-OWS": len(pows), "C+": len(cplus), "noise": len(noise)}


def run(a):
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    info = json.load(open(os.path.join(BM_OUT, "run_info.json")))
    assert info["shipped_sha256"] == S.SHIPPED_PIN and info["flags"] == S.FLAGS, "probe.jsonl is not the pinned shipped probe"
    assert S.sha(S.REF) == S.REF_PIN, "REF library differs from its pin"
    probe = load_probe()
    night = S.read_night()
    cycles = sorted(probe)
    assert cycles == S.cycle_list()
    if a.cycles and a.cycles < len(cycles):
        cycles = sorted(random.Random(S.SEED_CYCLES).sample(cycles, a.cycles))
    plan = S.noise_plan(cycles, a.noise)                  # over all cycles this is BIT-METRICS's own draw
    tasks = []
    for stamp in cycles:
        p = probe[stamp]
        busy = [r["freq_hz"] for r in night["ws"].get(stamp, [])] + [r["freq_hz"] for r in night["ow"].get(stamp, [])] + [r["f"] for r in p["results"]]
        tasks.append((stamp, [(c["f"], c["t"]) for c in p["cands"] if S.is_p_ows(c)], [(c["f"], c["t"]) for c in p["cands"] if is_c_plus(c)], plan.get(stamp, []), busy))
    calls, total = collections.Counter(), collections.Counter()
    with open(os.path.join(OUT, "words.jsonl"), "w", encoding="utf-8") as fh, ProcessPoolExecutor(a.workers) as ex:
        for i, (recs, c, n) in enumerate(ex.map(work, tasks, chunksize=1)):
            fh.writelines(json.dumps(r) + "\n" for r in recs)
            calls.update(c)
            total.update(n)
            if i % 200 == 199:
                print(f"  {i + 1}/{len(tasks)} cycles  {time.time() - t0:.0f} s", flush=True)
    if len(cycles) == info["cycles"]:
        assert total["P-OWS"] == N_POWS and total["C+"] == N_CPLUS and total["noise"] == a.noise, dict(total)
    out = {"cycles": len(cycles), "cycles_in_night": info["cycles"], "positions": dict(total), "calls": dict(calls), "delta_s": info["delta_s"], "wall_s": round(time.time() - t0, 1),
           "workers": a.workers, "ref_sha256": S.sha(S.REF), "probe_sha256": S.sha(os.path.join(BM_OUT, "probe.jsonl")), "words_sha256": S.sha(os.path.join(OUT, "words.jsonl")),
           "script_sha256": {f: S.sha(os.path.join(HERE, f)) for f in ("tb_recheck.py", "bm_study.py", "bm_report.py")}}
    json.dump(out, open(os.path.join(OUT, "run_info.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


# ------------------------------------------------------------------------------------------------------------------ report
def report(a):
    info = json.load(open(os.path.join(OUT, "run_info.json")))
    words_path = os.path.join(OUT, "words.jsonl")
    assert S.sha(words_path) == info["words_sha256"]
    recs = [json.loads(line) for line in open(words_path, encoding="utf-8")]
    probe = load_probe()
    night = S.read_night()
    stamps = set(probe)
    if info["cycles"] != info["cycles_in_night"]:                       # a partial (smoke) run: only its own cycles
        stamps = set(random.Random(S.SEED_CYCLES).sample(sorted(probe), info["cycles"]))
    n_pows, n_cplus = info["positions"]["P-OWS"], info["positions"]["C+"]
    res = {"info": info}

    # ---- C1, C+, C2: before any arm
    c0 = sum(r["pop"] == "P" and r["arm"] == "C0" for r in recs)
    cp = [r for r in recs if r["pop"] == "P" and r["arm"] == "C+"]
    published = {st: {S.norm(r["m"]) for r in probe[st]["results"]} for st in stamps}
    live_rows = sum(len(night["ow"].get(st, [])) for st in stamps)
    checks = {"C1_C0_walk_words": c0, "C1_positions": n_pows, "C1_share": round(c0 / n_pows, 6), "C1_pass": c0 / n_pows <= C1_MAX,
              "Cplus_walk_words": len(cp), "Cplus_positions": n_cplus, "Cplus_share": round(len(cp) / n_cplus, 6), "Cplus_pass": len(cp) / n_cplus >= CPLUS_MIN,
              "Cplus_word_in_probe_results_of_cycle": sum(r["m"] is not None and S.norm(r["m"]) in published[r["stamp"]] for r in cp),
              "C2_live_ALL_TXT_rows": live_rows, "C2_live_ALL_TXT_sha256": S.sha(os.path.join(S.NIGHT, "owsfz", "ALL.TXT"))}
    res["checks"] = checks
    print(json.dumps(checks, indent=1), flush=True)
    os.makedirs(RESULTS, exist_ok=True)
    out_json = os.path.join(RESULTS, "tb_recheck.json" if info["cycles"] == info["cycles_in_night"] else "tb_recheck_smoke.json")
    if info["cycles"] != info["cycles_in_night"]:
        out_json = os.path.join(OUT, "tb_recheck_smoke.json")
    if not (checks["C1_pass"] and checks["Cplus_pass"]):
        json.dump(res, open(out_json, "w"), indent=1)
        print("CHECK FAILED: no arm is read")
        sys.exit(2)

    # ---- the pool (amendment 1): every WSJT-X row + the probe call's own results
    pool = [(st, r["message"]) for st, rs in night["ws"].items() if st in stamps for r in rs] + [(st, r["m"]) for st in stamps for r in probe[st]["results"]]
    where = collections.defaultdict(set)
    sent = collections.defaultdict(list)
    for ts, msg in pool:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, S.norm(msg)))
        g = GR.sender_grid(msg)
        if g:
            sent[g[0]].append((ts, S.norm(msg), g[1]))

    matched = []
    for ts, rs in sorted(night["ow"].items()):
        wk = {S.norm(w["message"]) for w in night["ws"].get(ts, [])}
        if ts in stamps:
            matched += [(ts, r["message"]) for r in rs if S.norm(r["message"]) in wk]
    kreal = random.Random(S.SEED_CYCLES).sample(matched, min(N_KREAL, len(matched)))

    R.OUT = OUT                                                          # plausible() and judge_calls() work under this study's scratch folder
    ok, filter_used = R.plausible(sorted({r["m"] for r in recs if r["m"] is not None}))
    res["filter_assemblies_sha256"] = filter_used

    ours = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} | published[st] for st in stamps}
    delta = info["delta_s"]

    # ---- one entry per (cycle, message) for every arm
    arms = {}
    for arm in ("C0", "P2", "FG"):
        rows = [r for r in recs if r["pop"] == "P" and r["arm"] == arm]
        gate = [r for r in rows if r["m"] is not None and r["f1b"] <= S.T1_DB]
        pub = [r for r in gate if ok[r["m"]]]
        msgs = collections.defaultdict(list)
        for r in pub:
            msgs[(r["stamp"], S.norm(r["m"]))].append(r)
        arms[arm] = {"table": {"calls": info["calls"].get(f"P {arm}", 0), "walk_words": len(rows), "unpack_refused": sum(r["m"] is None for r in rows),
                               "after_F1b": len(gate), "after_filter": len(pub)}, "msgs": msgs}

    calls_needed = set()
    for rows in [kreal] + [[(k[0], v[0]["m"]) for k, v in arms[n]["msgs"].items()] for n in ("P2", "FG")]:
        for _ts, msg in rows:
            calls_needed.update(CC.fields(msg)[0])
    judged = R.judge_calls(sorted(calls_needed))

    def verdict(ts, msg):
        calls, nf = CC.fields(msg)
        if not calls:
            return "not_testable"
        me = (ts, S.norm(msg))
        shape = all(judged[c][0] and judged[c][1] for c in calls)
        seen = all(where.get(c, set()) - {me} for c in calls)
        pair = nf != 2 or len(calls) != 2 or bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {me})
        return "pass" if shape and seen and pair else "fail"

    def tgrid(rows):
        c = collections.Counter()
        for ts, msg in rows:
            g = GR.sender_grid(msg)
            if not g:
                continue
            c["with_grid"] += 1
            others = {grid for t2, n2, grid in sent.get(g[0], []) if (t2, n2) != (ts, S.norm(msg))}
            if not others:
                c["no_other_grid"] += 1
                continue
            c["testable"] += 1
            c["match"] += g[1] in others
        return {k: c[k] for k in ("with_grid", "no_other_grid", "testable", "match")}

    kv = collections.Counter(verdict(ts, m) for ts, m in kreal)
    res["K_REAL"] = {"rows": len(kreal), "matched_population": len(matched), "pass": kv["pass"], "fail": kv["fail"], "not_testable": kv["not_testable"],
                     "pass_share_of_testable": round(kv["pass"] / max(1, kv["pass"] + kv["fail"]), 4), "t_grid": tgrid(kreal)}

    ws_total = sum(len(rs) for st, rs in night["ws"].items() if st in stamps)
    g_sets = {}
    for name in ("P2", "FG"):
        c = collections.Counter()
        snr = collections.Counter()
        g_set, g_all, nw_rows = set(), set(), []
        for (ts, n), rows in arms[name]["msgs"].items():
            if n in ours[ts]:
                c["OLD"] += 1
                continue
            same = [w for w in night["ws"].get(ts, []) if S.norm(w["message"]) == n]
            near = [w for w in same for r in rows if abs(w["freq_hz"] - r["f"]) <= MATCH_HZ]
            if near:
                c["NEW_W"] += 1
                snr[R.snr_bin(near[0]["snr"])] += 1
                g_set.add((ts, n))
                g_all.add((ts, n))
                continue
            if same:
                c["NEW_in_WSJTX_beyond_10Hz"] += 1
                continue
            half = any(abs(w["freq_hz"] - r["f"]) <= HALF_HZ and abs(w["dt"] + delta - r["t"]) <= HALF_S for w in night["ws"].get(ts, []) for r in rows)
            v = verdict(ts, rows[0]["m"])
            nw_rows.append((ts, rows[0]["m"]))
            c[f"NEW_NW_{v}"] += 1
            if half:
                c[f"NEW_NW_half_real_subset_{v}"] += 1
            if v == "pass":
                g_all.add((ts, n))
                if not half:
                    g_set.add((ts, n))
        g_sets[name] = g_set
        G, F, G_with = len(g_set), c["NEW_NW_fail"], len(g_all)
        keys = ("OLD", "NEW_W", "NEW_NW_pass", "NEW_NW_fail", "NEW_NW_not_testable", "NEW_in_WSJTX_beyond_10Hz",
                "NEW_NW_half_real_subset_pass", "NEW_NW_half_real_subset_fail", "NEW_NW_half_real_subset_not_testable")
        res[name] = {**arms[name]["table"], "messages": len(arms[name]["msgs"]), **{k: c[k] for k in keys},
                     "G": G, "G_with_half_real": G_with, "F": F, "G_pp": round(100 * G / ws_total, 4), "G_with_half_real_pp": round(100 * G_with / ws_total, 4),
                     "G_to_F": round(G / F, 2) if F else None, "size_pass": 100 * G / ws_total >= BAR_PP, "ratio_pass": G >= BAR_RATIO * F,
                     "NEW_W_by_wsjtx_snr": {b: snr[b] for _l, _h, b in R.SNR_BINS}, "t_grid_NEW_NW": tgrid(nw_rows)}
        res[name]["line_met"] = res[name]["size_pass"] and res[name]["ratio_pass"]
    res["C0_table"] = arms["C0"]["table"]
    res["overlap_G"] = {"both": len(g_sets["P2"] & g_sets["FG"]), "P2_only": len(g_sets["P2"] - g_sets["FG"]), "FG_only": len(g_sets["FG"] - g_sets["P2"])}
    res["wsjtx_rows"] = ws_total

    # ---- noise (context only) and CPU
    n_noise = info["positions"]["noise"]
    res["noise_context_only"] = {"positions": n_noise, "three_over_n": 3 / n_noise if n_noise else None}
    for name in ("P2", "FG"):
        rows = [r for r in recs if r["pop"] == "N" and r["arm"] == name]
        gate = [r for r in rows if r["m"] is not None and r["f1b"] <= S.T1_DB]
        res["noise_context_only"][name] = {"calls": info["calls"].get(f"N {name}", 0), "walk_words": len(rows), "after_F1b": len(gate), "after_filter": sum(ok[r["m"]] for r in gate)}
    sel = [probe[st]["st"] for st in stamps]
    per_call_us = sum(s["tier_b_cpu_us"] for s in sel) / sum(s["b_attempted"] for s in sel)
    med = statistics.median(s["total_cpu_us"] for s in sel) / 1e6
    mean = sum(s["total_cpu_us"] for s in sel) / len(sel) / 1e6
    res["cpu"] = {"per_call_ms": round(per_call_us / 1000, 3), "shipped_cpu_s_per_cycle_median": round(med, 3), "shipped_cpu_s_per_cycle_mean": round(mean, 3),
                  "denominator": "shipped v1.19 library, probe run on this night (BIT-METRICS), total_cpu_us per cycle"}
    for name in ("P2", "FG"):
        per_cycle = info["calls"][f"P {name}"] / info["cycles"]
        cpu_s = per_cycle * per_call_us / 1e6
        res["cpu"][name] = {"calls_per_cycle": round(per_cycle, 2), "cpu_s_per_cycle": round(cpu_s, 3), "share_of_median": round(cpu_s / med, 4), "share_of_mean": round(cpu_s / mean, 4)}
    json.dump(res, open(out_json, "w"), indent=1)
    print(json.dumps({k: v for k, v in res.items() if k not in ("info", "checks")}, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["run", "report"])
    ap.add_argument("--cycles", type=int, default=0, help="0 = every cycle of the night")
    ap.add_argument("--noise", type=int, default=S.N_NOISE)
    ap.add_argument("--workers", type=int, default=14)
    a = ap.parse_args()
    {"run": run, "report": report}[a.mode](a)


if __name__ == "__main__":
    main()
