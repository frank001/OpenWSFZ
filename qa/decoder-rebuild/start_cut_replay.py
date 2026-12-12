#!/usr/bin/env python3
"""START-CUT replay analysis (Architect spec 2026-12-12-1310 section 3): night 20261205_2153 on OUR capture, whole night in order, the new build with decoder.startCutRetry OFF against ON
(T1-ROUND0 ON in both). Derived from sm_lean_t1r0.py; same matching key and splits.

  python -I start_cut_replay.py

Reads _qa-scratch\\start-cut\\runs\\{OFF,ON}-{rows.csv,cycles.csv,summary.txt} (rows.csv is text-bearing: read by code only, HK-037 / NFR-021; output = counts).
Also compares the OFF arm with the kept T1-ROUND0 ON arm (flag off should change nothing but what later commits changed).
"""
import collections
import csv
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sm_lean_analyze as S  # noqa: E402

AC = S.AC
RUNS = r"D:\Projects\claude\_qa-scratch\start-cut\runs"


def band(x):
    return "> 0 dB" if x > 0 else ("-10..0 dB" if x > S.STRONG_DB else "<= -10 dB")


def rows(path):
    out = []
    with open(path, encoding="utf-8", errors="replace") as fh:
        for ln in fh:
            c = ln.rstrip("\n").split("\t")
            if len(c) >= 6 and c[0] != "stamp":
                out.append({"ts": c[0], "freq_hz": float(c[1]), "snr": float(c[3]), "message": c[5]})
    return out


def arm(label):
    r = rows(os.path.join(RUNS, "%s-rows.csv" % label))
    cyc = list(csv.DictReader(open(os.path.join(RUNS, "%s-cycles.csv" % label), newline="")))
    summ = open(os.path.join(RUNS, "%s-summary.txt" % label)).read().split()
    kv = dict(x.split("=") for x in summ)
    walls = sorted(float(c["wallMs"]) for c in cyc)
    n = len(cyc)
    return r, {"cycles": n, "rows": len(r), "processCpuS": float(kv["processCpuS"]), "cpuS_per_cycle_process": round(float(kv["processCpuS"]) / n, 3),
               "cpuS_per_cycle_lean_stats": round(sum(float(c["leanCpuMs"]) for c in cyc) / n / 1000.0, 3), "wall_ms_median": round(walls[n // 2]), "wall_ms_p95": round(walls[int(0.95 * n)]),
               "wall_ms_max": round(walls[-1]), "abandoned_cycles": sum(1 for c in cyc if int(c["abandoned"]) > 0),
               "round0_ungated_rows": sum(int(c["ungated0"]) for c in cyc if int(c["ungated0"]) >= 0), "cycles_with_round0_ungated": sum(1 for c in cyc if int(c["ungated0"]) > 0),
               "ungated_total_all_rounds": sum(int(c["ungatedAll"]) for c in cyc if int(c["ungatedAll"]) >= 0), "tierB_published": sum(int(c["bPub"]) for c in cyc),
               "n_start_retry": sum(int(c["startRetry"]) for c in cyc if int(c["startRetry"]) >= 0), "cycles_with_start_retry": sum(1 for c in cyc if int(c["startRetry"]) > 0)}


def main():
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    off_rows, off = arm("OFF")
    on_rows, on = arm("ON")
    out = {"OFF": off, "ON": on}
    f_off = [False] * len(wsx)
    f_on = [False] * len(wsx)
    for rows_, flags in ((off_rows, f_off), (on_rows, f_on)):
        avail = collections.Counter(S.key(r) for r in rows_)
        for i, r in enumerate(wsx):
            k = S.key(r)
            if avail[k] > 0:
                avail[k] -= 1
                flags[i] = True
    gained = [i for i in range(len(wsx)) if f_on[i] and not f_off[i]]
    lost = [i for i in range(len(wsx)) if f_off[i] and not f_on[i]]
    def cut(idx, pred):
        return sum(1 for i in idx if pred(wsx[i]))
    out["matched"] = {"OFF": sum(f_off), "ON": sum(f_on), "gained": len(gained), "lost": len(lost), "net": len(gained) - len(lost),
                      "gained_above_0dB": cut(gained, lambda r: r["snr"] > 0), "lost_above_0dB": cut(lost, lambda r: r["snr"] > 0),
                      "gained_strong_gt_-10": cut(gained, lambda r: r["snr"] > S.STRONG_DB), "lost_strong_gt_-10": cut(lost, lambda r: r["snr"] > S.STRONG_DB),
                      "gained_by_WSJT-X_SNR_band": dict(collections.Counter(band(wsx[i]["snr"]) for i in gained)),
                      "lost_by_WSJT-X_SNR_band": dict(collections.Counter(band(wsx[i]["snr"]) for i in lost))}
    # ours-only rows: rows of an arm that no WSJT-X row accounts for (multiset); the rise ON minus OFF, split (i) WSJT-X has the text in that cycle at all / (ii) no trace
    wcycle = collections.defaultdict(set)
    for r in wsx:
        wcycle[r["ts"]].add(AC.normalize_hash_tokens(r["message"]))

    def ours_only(rows_):
        avail = collections.Counter(S.key(r) for r in wsx)
        oo = []
        for r in rows_:
            k = S.key(r)
            if avail[k] > 0:
                avail[k] -= 1
            else:
                oo.append(r)
        return oo
    oo_off, oo_on = ours_only(off_rows), ours_only(on_rows)
    def split(oo):
        c = collections.Counter()
        for r in oo:
            c[("(i) WSJT-X decoded this text in the cycle" if AC.normalize_hash_tokens(r["message"]) in wcycle[r["ts"]] else "(ii) no trace in WSJT-X's cycle", band(r["snr"]))] += 1
        return c
    s_off, s_on = split(oo_off), split(oo_on)
    keys = sorted(set(s_off) | set(s_on))
    out["ours_only"] = {"OFF": len(oo_off), "ON": len(oo_on), "rise": len(oo_on) - len(oo_off),
                        "by_class_and_our_SNR_band_(OFF, ON, rise)": {"%s | %s" % k: [s_off[k], s_on[k], s_on[k] - s_off[k]] for k in keys}}
    # rows ON has that OFF lacks (multiset on the key) and rows OFF has that ON lacks: a text-level view independent of WSJT-X
    c_off, c_on = collections.Counter(S.key(r) for r in off_rows), collections.Counter(S.key(r) for r in on_rows)
    add = sum((c_on - c_off).values())
    drop = sum((c_off - c_on).values())
    out["rows_ON_minus_OFF"] = {"rows_only_in_ON": add, "rows_only_in_OFF": drop}
    prev = rows(S.SC + r"\runs\T-ON-rows.csv")
    c_prev = collections.Counter(S.key(r) for r in prev)
    out["OFF_vs_kept_T1ROUND0_ON"] = {"kept_rows": len(prev), "off_rows": len(off_rows), "identical": sum((c_prev & c_off).values())}
    json.dump(out, open(os.path.join(RUNS, "start-cut-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
