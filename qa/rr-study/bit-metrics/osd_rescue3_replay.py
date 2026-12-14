#!/usr/bin/env python3
"""OSD-RESCUE3 replay analysis (spec 2026-12-14-1602 section 4): night 20261212_2351, one binary (83589f17), decoder.osdRescueOrder3 OFF against ON.

  python osd_rescue3_replay.py

Reads _qa-scratch/osd-rescue3/runs/{OFF,ON,S40OFF}-{rows.csv,cycles.csv,summary.txt,withheld.txt}; rows.csv holds message text and is read by code only
(HK-037 / NFR-021). Output = counts. New unlisted rows: the CALL-COLUMN line (qa/endurance/call_column.py), and, to compare with the desk's F3, GATE-WIDE's
T-PAIR / T-GRID (pool = WSJT-X's ALL.TXT + the OFF arm's non-OSD rows), as the OSD-WEAK replay judged them.
"""
from __future__ import annotations

import collections
import csv
import json
import os
import statistics
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_report as R  # noqa: E402  (brings bm_study as S, call_check as CC)
import call_check_grid as GR  # noqa: E402

S, CC = R.S, R.CC
sys.path.insert(0, os.path.join(S.REPO, "qa", "endurance"))
import call_column as COL  # noqa: E402

RUNS = r"D:\Projects\claude\_qa-scratch\osd-rescue3\runs"
S40_BEFORE = r"D:\Projects\claude\_qa-scratch\tb-cost\runs\S40-rows.csv"      # main 1704c58c, same settings
LIB = r"D:\Projects\claude\_qa-scratch\osd-rescue3\harness\bin\Release\net10.0\libft8.dll"
MATCH_HZ = 10.0
norm = S.norm


def rows(path):
    out = []
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) >= 7 and c[0] != "stamp":
                out.append({"ts": c[0], "f": float(c[1]), "dt": float(c[2]), "snr": float(c[3]), "batch": int(c[4]), "m": c[5], "osd": c[6] == "1",
                            "path": c[7] if len(c) > 7 else None})
    return out


def arm(label):
    p = os.path.join(RUNS, label)
    with open(p + "-cycles.csv", newline="") as fh:
        cyc = list(csv.DictReader(fh))
    kv = dict(x.split("=") for x in open(p + "-summary.txt").read().split())
    col = lambda k: [float(c[k]) for c in cyc]
    pct = lambda v, q: round(sorted(v)[int(q * (len(v) - 1))], 3)
    lean = [x / 1000 for x in col("leanCpuMs")]
    withheld = dict(x.split("=") for x in open(p + "-withheld.txt").read().split())
    return rows(p + "-rows.csv"), {"cycles": len(cyc), "rows": int(sum(col("rows"))), "decoder_cpu_s_median": round(statistics.median(lean), 4),
                                   "decoder_cpu_s_mean": round(statistics.fmean(lean), 4), "process_cpu_s_per_cycle": round(float(kv["processCpuS"]) / len(cyc), 4),
                                   "wall_ms_median": pct(col("wallMs"), 0.5), "wall_ms_p95": pct(col("wallMs"), 0.95), "wall_ms_max": pct(col("wallMs"), 1.0),
                                   "abandoned_cycles": sum(int(c["abandoned"]) > 0 for c in cyc), "osd_published": int(sum(col("osdPublished"))),
                                   "osd_gated_out": int(sum(col("osdGatedOut"))), "withheld_by_path": {k: int(v) for k, v in withheld.items()}}


def main():
    off, off_i = arm("OFF")
    on, on_i = arm("ON")
    ws = S.read_night()["ws"]
    ws_total = sum(len(v) for v in ws.values())
    res = {"OFF": off_i, "ON": on_i, "wsjtx_rows": ws_total, "libft8_sha256": S.sha(LIB)}

    full = lambda r: (r["ts"], r["f"], r["dt"], r["snr"], r["batch"], r["m"])
    a, b = collections.Counter(full(r) for r in off if not r["osd"]), collections.Counter(full(r) for r in on if not r["osd"])
    res["non_OSD_rows"] = {"OFF": sum(a.values()), "ON": sum(b.values()), "identical": sum((a & b).values()), "only_OFF": sum((a - b).values()), "only_ON": sum((b - a).values())}

    key = lambda r: (r["ts"], norm(r["m"]))

    def minus(x, y):
        have = collections.Counter(key(r) for r in y)
        out = []
        for r in x:
            if have[key(r)] > 0:
                have[key(r)] -= 1
            else:
                out.append(r)
        return out

    def matched(r):
        return any(norm(w["message"]) == norm(r["m"]) and abs(w["freq_hz"] - r["f"]) <= MATCH_HZ for w in ws.get(r["ts"], []))

    new, lost = minus(on, off), minus(off, on)
    total = lambda rs: sum(matched(r) for r in rs)
    res["matched"] = {"OFF": total(off), "ON": total(on), "gained": total(new), "lost": total(lost), "net": total(new) - total(lost),
                      "net_pp_of_wsjtx": round(100 * (total(new) - total(lost)) / ws_total, 4), "gained_by_path": dict(collections.Counter(r["path"] for r in new if matched(r)))}
    res["rows_new"] = {"total": len(new), "OSD": sum(r["osd"] for r in new), "by_path": dict(collections.Counter(r["path"] for r in new))}
    res["rows_lost"] = {"total": len(lost), "OSD": sum(r["osd"] for r in lost)}
    res["OSD_RESCUE3_rows"] = {"shown": sum(r["path"] == "OsdRescue3" for r in on), "shown_matched": sum(r["path"] == "OsdRescue3" and matched(r) for r in on),
                               "withheld": on_i["withheld_by_path"].get("OsdRescue3", 0), "in_OFF": sum(r["path"] == "OsdRescue3" for r in off)}

    unlisted = [r for r in new if not any(norm(w["message"]) == norm(r["m"]) for w in ws.get(r["ts"], []))]
    as_ac = lambda r: {"ts": r["ts"], "message": r["m"], "freq_hz": r["f"]}
    ref = [w for rs in ws.values() for w in rs]
    col = COL.call_column([as_ac(r) for r in on if matched(r)] + [as_ac(r) for r in unlisted], ref)
    res["unlisted_new"] = {"rows": len(unlisted), "call_column": col, "call_column_line": COL.format_line(col).replace("OWS-only", "New unlisted rows")}

    pool = [(st, w["message"]) for st, rs in ws.items() for w in rs] + [(r["ts"], r["m"]) for r in off if not r["osd"]]
    where, sent = collections.defaultdict(set), collections.defaultdict(list)
    for ts, msg in pool:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, norm(msg)))
        g = GR.sender_grid(msg)
        if g:
            sent[g[0]].append((ts, norm(msg), g[1]))
    c = collections.Counter()
    for r in unlisted:
        ts, msg = r["ts"], r["m"]
        calls, nf = CC.fields(msg)
        tests = []
        if nf == 2 and len(calls) == 2:
            tests.append(bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {(ts, norm(msg))}))
        g = GR.sender_grid(msg)
        if g:
            others = {grid for t2, n2, grid in sent.get(g[0], []) if (t2, n2) != (ts, norm(msg))}
            if others:
                tests.append(g[1] in others)
        c["nj" if nf == 3 or not tests else ("pass" if all(tests) else "fail")] += 1
    res["unlisted_new"]["T_PAIR_T_GRID"] = {k: c[k] for k in ("pass", "fail", "nj")}

    s40, before = rows(os.path.join(RUNS, "S40OFF-rows.csv")), rows(S40_BEFORE)
    a, b = collections.Counter(full(r) for r in before), collections.Counter(full(r) for r in s40)
    res["flag_off_against_main_on_S40"] = {"main_rows": sum(a.values()), "new_build_rows": sum(b.values()), "identical": sum((a & b).values())}
    res["script_sha256"] = S.sha(os.path.abspath(__file__))
    with open(os.path.join(HERE, "osd_rescue3_replay.json"), "w", encoding="utf-8") as fh:
        json.dump(res, fh, indent=1)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
