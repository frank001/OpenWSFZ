#!/usr/bin/env python3
"""TB-START §5b (spec arch/tb-start 4bf325b2; Captain 2026-11-29: "let qa try the second grid position"): price a second tier-B call at f0 + 0.05 Hz (t0 unchanged) on every kept, failed round-0 fgF candidate (UNSELECTED).
Offline, original audio, round 0, native ft8_coherent_fallback_sets_at as lean runs it; no src, no replay.  fgF binary pin 0ef023d5.
Predicate: when tier B fails on a kept round-0 candidate, call it once more at f0 + 0.05 Hz.  A first-call decode is unaffected (the candidate is in the failed set), so nothing can be lost.
Population: fgF probe rows, KIND_CAND, kept, round 0, outcome FAILED.  A TARGET is such a candidate that lies within +-3.2 Hz / +-0.16 s of the WSJT-X decode that is NEAREST to it in frequency
(K2-LLR-LAB nearer-decode attribution) when lean never published that decode in that cycle (matched.csv); every other failed candidate is a NON-TARGET.
Offsets: +0.05 (the predicate) and, flagged post hoc, +0.03 and +0.07.
HK-037: text is read only in cycle_info() and lean_payloads(); only booleans / counts / classes leave.   python -I tb_start_p2.py --run [--workers 14] ; --report"""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import argparse
import ctypes as C
import json
import statistics
import sys
import time
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import k2_llr_lab2 as M  # noqa: E402
import fg_loss as FG  # noqa: E402
L, sp, CG = M.L, M.L.sp, M.L.CG
OUT = os.path.join(sp.SC, "tb-start")
OFFSETS = (0.05, 0.03, 0.07)
WS_TOTAL = {"S40": 6773, "H40": 8983, "H20": 9154}
GAIN_BAR_PP, FALSE_BAR = 0.26, 0.10
TOL_HZ, TOL_S = 3.2, 0.16
assert (FG.TOL_HZ, FG.TOL_S) == (TOL_HZ, TOL_S) and sum(WS_TOTAL.values()) == 24910 and OFFSETS[0] == 0.05


def lean_payloads(nc_path, stamps, dec):
    """-> {stamp: [(payload tuple, rr73)]} of lean's published results (nc.tsv column 10 is the text; encoded here and dropped)."""
    want = set(stamps)
    out = {s: [] for s in want}
    with open(nc_path, newline="", encoding="utf-8") as fh:
        for ln in fh:
            p = ln.rstrip("\n").split("\t")
            if len(p) < 11 or p[0] not in want:
                continue
            text = p[10].strip()
            cw = dec.true_codeword(text)
            if cw is not None:
                out[p[0]].append((tuple(int(b) for b in cw[:CG.PAYLOAD_BITS]), text.split()[-1:] == ["RR73"]))
    return out


def outputs(pcm, f, t):
    """CRC-valid outputs of native tier B (V3 then the sets walk) at (f, t): list of a91 byte strings; (None, cpu) on fault."""
    res = L.B1.SetsResult()
    raw = (C.c_double * (5 * 174))()
    rc = L._G["dll"].ft8_coherent_fallback_sets_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), L.PCM_LEN, float(f), float(t), 0, C.byref(res), raw)
    if rc != 0:
        return None
    outs = []
    for o in [res.v3] + list(res.sets):
        if o.bp_rc == 0 and o.bp_crc_ok == 1:
            outs.append(bytes(o.a91))
    return outs


def classify(a91, ws, lean):
    for j, pl, rr in ws:
        if L.payload_equal((pl, rr), a91):
            return ("W", j)
    for pl, rr in lean:
        if L.payload_equal((pl, rr), a91):
            return ("L", -1)
    return ("O", -1)


def work(task):
    kind, name, stamp, wav_dir, cands, ws, lean = task
    if "dec" not in L._G:
        L._init()
    pcm = L.load_pcm(wav_dir, stamp)
    res = {"kind": kind, "slice": name, "stamp": stamp, "n_cands": len(cands), "cpu": {}, "cands": []}
    outs = [[None] * len(OFFSETS) for _ in cands]
    for oi, off in enumerate(OFFSETS):
        t0 = time.process_time()
        for ci, (f, t, role, bran) in enumerate(cands):
            outs[ci][oi] = outputs(pcm, f + off, t)
        res["cpu"][off] = time.process_time() - t0
    for ci, (f, t, role, bran) in enumerate(cands):
        row = {"role": role, "bran": bran, "o": []}
        for oi in range(len(OFFSETS)):
            o = outs[ci][oi]
            row["o"].append(None if o is None else sorted({classify(a, ws, lean) for a in o}))
        res["cands"].append(row)
    return res


def run(a):
    os.makedirs(OUT, exist_ok=True)
    L._init()
    dec = L._G["dec"]
    tasks, pop = [], {}
    for name, n in FG.SLICES:
        run_ = FG.load_run("fgF", name, n)
        off = sorted(sp.calibrate(run_["wl"], run_["M"], run_["prb"]))
        off = off[len(off) // 2]
        allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
        ci = M.cycle_info(allp, set(run_["stamps"]), dec)
        lp = lean_payloads(os.path.join(sp.SC, "lc-base", "runs", "fgF_%s_L_n%d" % (name, n), "nc.tsv"), run_["stamps"], dec)
        wav_dir = os.path.join(sp.ART, sp.SL[name][1], "owsfz", "wav")
        pc = Counter()
        for s in run_["stamps"]:
            w = run_["wl"][s]
            matched = run_["M"].get(s, set())
            ws = [(d["idx"], d["payload"], d["rr73"]) for d in ci[s] if d["payload"] is not None]
            cands = []
            for r in run_["prb"].get(s, []):
                if r[sp.R_KIND] != sp.KIND_CAND or r[sp.R_KEPT] != 1 or r[sp.R_ROUND] != 0 or r[sp.R_OUT] not in sp.FAILED:
                    continue
                bran = bool(r[sp.R_BCODE] == 4)
                role = -1
                if w:
                    jn = min(range(len(w)), key=lambda j: abs(w[j][1] - r[sp.R_F]))
                    if jn not in matched and abs(w[jn][1] - r[sp.R_F]) <= TOL_HZ and abs((w[jn][2] + off) - r[sp.R_T]) <= TOL_S:
                        role = jn
                cands.append((r[sp.R_F], r[sp.R_T], role, bran))
                pc["target" if role >= 0 else "nontarget"] += 1
                pc["bran" if bran else "no_tierB_run"] += 1
            pop[(name, s)] = len(w)
            tasks.append(("CYC", name, s, wav_dir, cands, ws, lp[s]))
        pop[name] = dict(pc)
    # NOISE 2,000 beside (K2-LLR-LAB's draw): the +0.05 call at each noise candidate
    drawn, info = M.population()
    noise_tasks = []
    by_cyc = defaultdict(list)
    for r in drawn["NOISE"]:
        by_cyc[(r["slice"], r["stamp"])].append(r)
    for (name, s), rs in by_cyc.items():
        noise_tasks.append(("NOISE", name, s, info[name]["wav_dir"], [(r["f"], r["t"], -2, True) for r in rs], [], []))
    t0 = time.time()
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work, tasks + noise_tasks, chunksize=1))
    wall = time.time() - t0
    json.dump({"rows": res, "wall_s": wall, "population": {k: v for k, v in pop.items() if isinstance(k, str)}}, open(os.path.join(OUT, "tb_start_p2_rows.json"), "w"))
    print("cycles", len(res), "wall_s", round(wall, 1), json.dumps({k: v for k, v in pop.items() if isinstance(k, str)}))


def report():
    D = json.load(open(os.path.join(OUT, "tb_start_p2_rows.json")))
    rows = D["rows"]
    nz = [r for r in rows if r["kind"] == "NOISE"]
    cyc = [r for r in rows if r["kind"] == "CYC"]
    run_ = {name: FG.load_run("fgF", name, n) for name, n in FG.SLICES}
    rep = {"wall_s": D["wall_s"], "population": D["population"]}
    for oi, off in enumerate(OFFSETS):
        key = "+%.2f" % off
        per = {}
        pooled = Counter()
        gain_j = set()
        for r in cyc:
            name, stamp = r["slice"], r["stamp"]
            matched = run_[name]["M"].get(stamp, set())
            c = per.setdefault(name, Counter())
            for cd in r["cands"]:
                o = cd["o"][oi]
                if o is None:
                    c["fault"] += 1
                    continue
                c["calls"] += 1
                tgt = cd["role"] >= 0
                c["target_calls" if tgt else "nontarget_calls"] += 1
                if not cd["bran"]:
                    c["calls_without_first_tierB"] += 1
                for cl, j in o:
                    if tgt:
                        if cl == "W" and j == cd["role"]:
                            c["T_rescued_cands"] += 1
                            gain_j.add((name, stamp, j))
                            c["_resc_" + name + "_" + stamp + "_" + str(j)] += 0
                        elif cl == "W":
                            c["T_other_text_WSJT_decode"] += 1
                            if j not in matched:
                                gain_j.add((name, stamp, j))                     # a real new decode of ANOTHER unpublished WSJT-X signal
                                c["T_other_is_unpublished_WSJT_decode(real_gain_elsewhere)"] += 1
                        elif cl == "L":
                            c["T_other_text_lean_dup"] += 1
                        else:
                            c["T_other_text_UNKNOWN(false)"] += 1
                    else:
                        c["N_valid_outputs"] += 1
                        if cl == "W" and j not in matched:
                            c["N_unpublished_WSJT_decode(real_gain_elsewhere)"] += 1
                            gain_j.add((name, stamp, j))
                        elif cl == "W":
                            c["N_dup_of_published_WSJT_decode"] += 1
                        elif cl == "L":
                            c["N_dup_of_lean_published"] += 1
                        else:
                            c["N_UNKNOWN(false)"] += 1
        out = {}
        for name in per:
            c = per[name]
            d = {k: v for k, v in c.items() if not k.startswith("_resc_")}
            out[name] = d
            pooled.update(d)
        # de-duplicated per WSJT-X decode: targets' own rescues only (strict) and everything real (incl. other unpublished decodes reached)
        strict = defaultdict(set)
        allg = defaultdict(set)
        for r in cyc:
            name, stamp = r["slice"], r["stamp"]
            matched = run_[name]["M"].get(stamp, set())
            for cd in r["cands"]:
                o = cd["o"][oi]
                if not o:
                    continue
                for cl, j in o:
                    if cl == "W" and j not in matched:
                        allg[name].add((stamp, j))
                        if cd["role"] == j:
                            strict[name].add((stamp, j))
        gain = {name: {"rescued_target_decodes_dedup": len(strict[name]), "pp_of_slice": round(100 * len(strict[name]) / WS_TOTAL[name], 3),
                       "all_unpublished_WSJT_decodes_reached_dedup": len(allg[name]), "pp_all": round(100 * len(allg[name]) / WS_TOTAL[name], 3)} for name in WS_TOTAL}
        ps = sum(len(strict[n]) for n in WS_TOTAL)
        pa = sum(len(allg[n]) for n in WS_TOTAL)
        gain["pooled"] = {"rescued_target_decodes_dedup": ps, "pp": round(100 * ps / 24910, 3), "all_reached_dedup": pa, "pp_all": round(100 * pa / 24910, 3)}
        # false outputs: strict = unknown text; broad = every CRC-valid output on a non-target (spec item 2) + other-text outputs on targets (spec item 1 FALSE_T)
        strict_false = pooled["T_other_text_UNKNOWN(false)"] + pooled["N_UNKNOWN(false)"]
        broad_false = pooled["N_valid_outputs"] + pooled["T_other_text_WSJT_decode"] + pooled["T_other_text_lean_dup"] + pooled["T_other_text_UNKNOWN(false)"]
        # NOISE beside
        n_calls = sum(1 for r in nz for cd in r["cands"] if cd["o"][oi] is not None)
        n_valid = sum(1 for r in nz for cd in r["cands"] if cd["o"][oi])
        n_valid_unk = sum(1 for r in nz for cd in r["cands"] if cd["o"][oi])
        # cost: measured per batch (CPU of the whole loop / calls)
        cpu = sum(list(r["cpu"].values())[oi] for r in cyc)
        ncall = sum(r["n_cands"] for r in cyc)
        mean_cpu = cpu / max(1, ncall)
        cost = {}
        for name, n in FG.SLICES:
            cycles = len(run_[name]["stamps"])
            calls = sum(r["n_cands"] for r in cyc if r["slice"] == name)
            cost[name] = {"second_calls_per_cycle": round(calls / cycles, 1), "cpu_s_per_cycle": round(calls / cycles * mean_cpu, 2), "fgF_cpu_s_per_cycle": run_[name]["arm"].get("cpu_s_per_cycle"),
                          "pct_of_fgF_cpu": round(100 * calls / cycles * mean_cpu / run_[name]["arm"]["cpu_s_per_cycle"], 1)}
        rep[key] = {"per_slice_counts": out, "pooled_counts": dict(pooled), "gain": gain, "false_strict_unknown_text": strict_false, "false_broad_item1_plus_item2": broad_false,
                    "NOISE_2000": {"candidates": n_calls, "CRC_valid_second_call_outputs_candidates": n_valid},
                    "cost": {"mean_cpu_s_per_call": round(mean_cpu, 5), "calls": ncall, **cost},
                    "rule": {"gain_pp_pooled": gain["pooled"]["pp"], "gain_ge_0.26": gain["pooled"]["pp"] >= GAIN_BAR_PP,
                             "false_strict_over_RESCUED": round(strict_false / max(1, ps), 3), "false_strict_le_0.1": strict_false <= FALSE_BAR * ps,
                             "false_broad_over_RESCUED": round(broad_false / max(1, ps), 3), "false_broad_le_0.1": broad_false <= FALSE_BAR * ps}}
    json.dump(rep, open(os.path.join(OUT, "tb_start_p2_report.json"), "w"), indent=1)
    return rep


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--report", action="store_true")
    ap.add_argument("--workers", type=int, default=14)
    a = ap.parse_args()
    if a.run:
        run(a)
    if a.report:
        r = report()
        for k in ("+0.05", "+0.03", "+0.07"):
            print(k, json.dumps({x: r[k][x] for x in ("pooled_counts", "gain", "false_strict_unknown_text", "false_broad_item1_plus_item2", "NOISE_2000", "rule")}, indent=0))
            print("  cost", json.dumps(r[k]["cost"]))
        print("population", json.dumps(r["population"]))


if __name__ == "__main__":
    main()
