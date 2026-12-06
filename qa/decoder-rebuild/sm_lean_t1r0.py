#!/usr/bin/env python3
"""STRONG-MISS (lean) T1-ROUND0 replay analysis (Architect spec 2026-12-06-1636, section 1.4): the whole night 20261205_2153 on OUR capture, in order, the T1-ROUND0 build (cdd... a92960a9, shim 20260090)
with decoder.coherentFallbackPrimaryUngated OFF against ON.

  python -I sm_lean_t1r0.py

Reads runs\\T-OFF-{rows.csv,cycles.csv,summary.txt} and runs\\T-ON-* (rows.csv is tab-separated and text-bearing: read by code only, HK-037 / NFR-021; output = counts).
Key = (cycle, normalize_hash_tokens(text)), multiset in WSJT-X file order, as the B classes.
Reports: matched gained and lost (all SNR, WSJT-X SNR above 0 dB, strong > -10 dB); the rows ON adds that WSJT-X also decoded in that cycle (the spec's split (i)) and those with no trace in WSJT-X's cycle (ii),
split by our own SNR band; the round-0 ungated rows (the stats of the lean cycle, per cycle, summed); CPU-s per cycle (process CPU of the run / cycles, and the lean cycles' own CPU) and the p95 of the staged decode's wall time per cycle.
"""
import collections
import csv
import json
import statistics
import sys

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import sm_lean_analyze as S  # noqa: E402

AC = S.AC
SC = S.SC
REF_NEW, REF_NONE, REF_NONE_MAX = 186, 28, 45      # T1-DESK's reference (no bar): new matched messages; no-match rows, and with the 17 unreproduced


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
    r = rows(SC + r"\runs\T-%s-rows.csv" % label)
    cyc = list(csv.DictReader(open(SC + r"\runs\T-%s-cycles.csv" % label, newline="")))
    summ = open(SC + r"\runs\T-%s-summary.txt" % label).read().split()
    kv = dict(x.split("=") for x in summ)
    walls = sorted(float(c["wallMs"]) for c in cyc)
    n = len(cyc)
    return r, {"cycles": n, "rows": len(r), "processCpuS": float(kv["processCpuS"]), "cpuS_per_cycle_process": round(float(kv["processCpuS"]) / n, 3),
               "cpuS_per_cycle_lean_stats": round(sum(float(c["leanCpuMs"]) for c in cyc) / n / 1000.0, 3), "wall_ms_median": round(walls[n // 2]), "wall_ms_p95": round(walls[int(0.95 * n)]),
               "wall_ms_max": round(walls[-1]), "abandoned_cycles": sum(1 for c in cyc if int(c["abandoned"]) > 0),
               "round0_ungated_rows": sum(int(c["ungated0"]) for c in cyc if int(c["ungated0"]) >= 0), "cycles_with_round0_ungated": sum(1 for c in cyc if int(c["ungated0"]) > 0),
               "ungated_total_all_rounds": sum(int(c["ungatedAll"]) for c in cyc if int(c["ungatedAll"]) >= 0), "tierB_published": sum(int(c["bPub"]) for c in cyc)}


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
                      "lost_by_WSJT-X_SNR_band": dict(collections.Counter(band(wsx[i]["snr"]) for i in lost)),
                      "reference_T1-DESK_new_matched_no_bar": REF_NEW}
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
                        "by_class_and_our_SNR_band_(OFF, ON, rise)": {"%s | %s" % k: [s_off[k], s_on[k], s_on[k] - s_off[k]] for k in keys},
                        "reference_T1-DESK_no_match_rows": [REF_NONE, REF_NONE_MAX]}
    # rows ON has that OFF lacks (multiset on the key) and rows OFF has that ON lacks: a text-level view independent of WSJT-X
    c_off, c_on = collections.Counter(S.key(r) for r in off_rows), collections.Counter(S.key(r) for r in on_rows)
    add = sum((c_on - c_off).values())
    drop = sum((c_off - c_on).values())
    out["rows_ON_minus_OFF"] = {"rows_only_in_ON": add, "rows_only_in_OFF": drop}
    json.dump(out, open(SC + r"\out\t1r0.json", "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
