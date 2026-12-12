#!/usr/bin/env python3
"""OSD-RESCUE replay analysis (spec 2026-12-12-2005 section 3): night 20261205_2153 on OUR capture, one binary, decoder.osdRescue OFF against ON (today's defaults in both arms).

  python -I osd_rescue_replay.py [ON-label]        # default ON (the first run); ON2 = the re-run after amendment 2, against the same OFF arm

Reads _qa-scratch\\osd-rescue\\runs\\{OFF,ON}-{rows.csv,cycles.csv,summary.txt}; rows.csv is text-bearing and is read by code only (HK-037 / NFR-021). Output = counts.
No-trace OSD rows are judged ONLY by tests the gate did not use: the pair seen LATER (a later cycle, a non-OSD row of ours or any WSJT-X row) and grid consistency; the same for a seeded sample of
2,000 rows matched by both programs. Also: the OFF arm against START-CUT's ON arm (flag off must change nothing).
"""
import collections
import csv
import json
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import call_check as CC           # noqa: E402
import osd_cc as O                # noqa: E402
import sm_lean_analyze as S       # noqa: E402

AC = S.AC
RUNS = r"D:\Projects\claude\_qa-scratch\osd-rescue\runs"
BEFORE = r"D:\Projects\claude\_qa-scratch\start-cut\runs\ON-rows.csv"
SEED_Y, N_Y = 20261221, 2000


def rows(path):
    out = []
    with open(path, encoding="utf-8", errors="replace") as fh:
        for ln in fh:
            c = ln.rstrip("\n").split("\t")
            if len(c) >= 6 and c[0] != "stamp":
                out.append({"ts": c[0], "freq": c[1], "dt": c[2], "snr": float(c[3]), "batch": int(c[4]), "message": c[5], "osd": len(c) > 6 and c[6] == "1"})
    return out


def key(r):
    return (r["ts"], AC.normalize_hash_tokens(r["message"]))


def band(x):
    return "> 0 dB" if x > 0 else ("-10..0 dB" if x > S.STRONG_DB else "<= -10 dB")


def arm(label):
    r = rows(os.path.join(RUNS, "%s-rows.csv" % label))
    cyc = list(csv.DictReader(open(os.path.join(RUNS, "%s-cycles.csv" % label), newline="")))
    kv = dict(x.split("=") for x in open(os.path.join(RUNS, "%s-summary.txt" % label)).read().split())
    n = len(cyc)
    f = lambda name: [float(c[name]) for c in cyc]
    pct = lambda v, p: round(sorted(v)[int(p * (len(v) - 1))], 2)
    total = lambda name: int(sum(x for x in f(name) if x >= 0))
    return r, {"cycles": n, "rows": len(r), "process_cpu_s_per_cycle": round(float(kv["processCpuS"]) / n, 3),
               "lean_cpu_s_per_cycle": round(sum(f("leanCpuMs")) / n / 1000.0, 3), "osd_cpu_s_per_cycle": round(sum(f("osdCpuMs")) / n / 1000.0, 4),
               "osd_wall_ms_median": pct(f("osdWallMs"), 0.5), "osd_wall_ms_p95": pct(f("osdWallMs"), 0.95), "osd_wall_ms_max": pct(f("osdWallMs"), 1.0),
               "decode_wall_ms_median": pct(f("wallMs"), 0.5), "decode_wall_ms_p95": pct(f("wallMs"), 0.95), "decode_wall_ms_max": pct(f("wallMs"), 1.0),
               "abandoned_cycles": sum(1 for c in cyc if int(c["abandoned"]) > 0), "rounds_run": total("roundsRun"),
               "n_osd_attempts": total("osdAttempts"), "n_osd_crc": total("osdCrc"), "n_osd_rows_before_gate": total("osdRows"),
               "n_osd_published": total("osdPublished"), "osd_gated_out": total("osdGatedOut")}


def main():
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    off_rows, off = arm("OFF")
    label = sys.argv[1] if len(sys.argv) > 1 else "ON"
    on_rows, on = arm(label)
    out = {"OFF": off, "ON": on}

    full = lambda r: (r["ts"], r["freq"], r["dt"], r["snr"], r["batch"], r["message"])
    a, b = collections.Counter(map(full, off_rows)), collections.Counter(map(full, rows(BEFORE)))
    out["flag_off_against_START-CUT_ON_arm"] = {"OFF_rows": sum(a.values()), "before_rows": sum(b.values()), "identical": sum((a & b).values())}

    plain = collections.Counter(full(r) for r in on_rows if not r["osd"])
    out["non_OSD_ON_against_OFF_row_and_batch"] = {"ON_non_OSD_rows": sum(plain.values()), "OFF_rows": sum(a.values()), "identical": sum((plain & a).values()),
                                                   "only_in_ON": sum((plain - a).values()), "only_in_OFF": sum((a - plain).values())}

    def flags(rs):
        avail, f = collections.Counter(key(r) for r in rs), [False] * len(wsx)
        for i, r in enumerate(wsx):
            if avail[key(r)] > 0:
                avail[key(r)] -= 1
                f[i] = True
        return f

    f_off, f_on = flags(off_rows), flags(on_rows)
    gained = [i for i in range(len(wsx)) if f_on[i] and not f_off[i]]
    lost = [i for i in range(len(wsx)) if f_off[i] and not f_on[i]]
    out["matched"] = {"OFF": sum(f_off), "ON": sum(f_on), "gained": len(gained), "lost": len(lost), "net": len(gained) - len(lost),
                      "gained_by_WSJT-X_SNR": dict(collections.Counter(band(wsx[i]["snr"]) for i in gained)),
                      "lost_by_WSJT-X_SNR": dict(collections.Counter(band(wsx[i]["snr"]) for i in lost))}

    # OSD rows: non-OSD rows take their WSJT-X counterparts first
    avail = collections.Counter(key(r) for r in wsx)
    in_cycle = collections.defaultdict(set)
    for r in wsx:
        in_cycle[r["ts"]].add(AC.normalize_hash_tokens(r["message"]))
    for r in on_rows:
        if not r["osd"] and avail[key(r)] > 0:
            avail[key(r)] -= 1
    osd = [r for r in on_rows if r["osd"]]
    matched, no_trace, other = [], [], 0
    for r in osd:
        if avail[key(r)] > 0:
            avail[key(r)] -= 1
            matched.append(r)
        elif key(r)[1] not in in_cycle[r["ts"]]:
            no_trace.append(r)
        else:
            other += 1
    out["osd_rows"] = {"published": len(osd), "matched_by_WSJT-X": len(matched), "matched_share_pct": round(100.0 * len(matched) / len(osd), 1) if osd else None,
                       "no_trace": len(no_trace), "text_in_WSJT-X_but_already_counted": other, "by_batch": dict(collections.Counter(r["batch"] for r in osd)),
                       "no_trace_by_type": dict(collections.Counter(O.kind_of(r["message"]) for r in no_trace)),
                       "no_trace_by_our_SNR": dict(collections.Counter(band(r["snr"]) for r in no_trace))}

    # the tests the gate did not use
    pool = [(r["ts"], r["message"]) for r in on_rows if not r["osd"]] + [(r["ts"], r["message"]) for r in wsx]
    pair_times, grids = collections.defaultdict(list), collections.defaultdict(list)
    for ts, msg in pool:
        t = O.when(ts)
        calls = CC.fields(msg)[0]
        for i, x in enumerate(calls):
            for y in calls[i + 1:]:
                pair_times[frozenset((x, y))].append(t)
        g = O.grid_of(msg)
        if g and g[0]:
            grids[g[0]].append((ts, g[1]))

    def judge(rs):
        res = collections.Counter()
        for r in rs:
            calls, nf = CC.fields(r["message"])
            t = O.when(r["ts"])
            pair = None
            if nf == 2 and len(calls) == 2:
                pair = any(u > t for u in pair_times.get(frozenset(calls), []))
                res["pair testable"] += 1
                res["pair seen later"] += pair
            g, grid = O.grid_of(r["message"]), None
            if g and g[0]:
                elsewhere = {x for ts, x in grids.get(g[0], []) if ts != r["ts"]}
                res["has a grid"] += 1
                if not elsewhere:
                    res["grid: no other to compare"] += 1
                else:
                    grid = g[1] in elsewhere
                    res["grid consistent" if grid else "grid DIFFERS"] += 1
            res["rows"] += 1
            res["passes a test (pair later or grid consistent)" if pair or grid else "passes neither"] += 1
        return dict(res)

    both = []
    avail = collections.Counter(key(r) for r in wsx)
    for r in on_rows:
        if not r["osd"] and avail[key(r)] > 0:
            avail[key(r)] -= 1
            both.append(r)
    out["no_trace_tests"] = {"OSD_no_trace": judge(no_trace), "OSD_matched": judge(matched), "yardstick_2000_matched": judge(random.Random(SEED_Y).sample(both, N_Y))}
    json.dump(out, open(os.path.join(RUNS, "osd-rescue-summary%s.json" % ("" if label == "ON" else "-" + label)), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
