#!/usr/bin/env python3
"""REMOVE-CLASSIC A/B (spec docs/decoder-rebuild/spec-remove-classic.md section 7; Architect request 2026-11-29): arm A = main 2241eb59 (tag rcA), arm B = feat/remove-classic 8c0d45db (tag rcB), the S40/H40/H20 slices of the
FINE-GRID replay (170/240/240 cycles), same harness options, same runner (lc_base_run.py).

  python -I remove_classic_ab.py     -> printed tables + D:\\Projects\\claude\\_qa-scratch\\remove-classic-ab\\ab.json (aggregates only)

Rows are keyed on (cycle stamp, message text) INSIDE this script only (HK-037); every printed number is a count or a mean. nc.tsv columns (harness Program.cs:716): stamp,kind,matched,freq,dt,snr,same_any,min_df,wcount,path,text,...
LOST = rows of A absent from B; GAINED = rows of B absent from A; CHANGED = common rows whose (freq, dt, snr) differ. Reference for 'no change' = the xn / xr pair (FG-LOSS, same slices): xr lost 0/0/0, gained 4/9/20 against xn.
"""
import csv
import json
import os

SC = r"D:\Projects\claude\_qa-scratch"
RUNS = os.path.join(SC, "lc-base", "runs")
OUT = os.path.join(SC, "remove-classic-ab", "ab.json")
SLICES = (("S40", 170), ("H40", 240), ("H20", 240))
REF = {"S40": (0, 4), "H40": (0, 9), "H20": (0, 20)}   # FG-LOSS xn -> xr: (lost, gained); the pair's slices are these three (arm.json first/last cycle checked below)
assert sum(n for _, n in SLICES) == 650


def load_rows(tag, name, n):
    d = os.path.join(RUNS, "%s_%s_L_n%d" % (tag, name, n))
    arm = json.load(open(os.path.join(d, "arm.json")))
    rows = {}
    with open(os.path.join(d, "nc.tsv"), encoding="utf-8", newline="") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) < 11:
                continue
            key = (c[0], c[10].strip())
            rows[key] = (c[3], c[4], c[5], c[2])   # freq, dt, snr, matched
    return arm, rows


def main():
    res = {}
    tot = {"lost": 0, "gained": 0, "changed": 0, "common": 0}
    for name, n in SLICES:
        armA, A = load_rows("rcA", name, n)
        armB, B = load_rows("rcB", name, n)
        assert armA["first_cycle"] == armB["first_cycle"] and armA["last_cycle"] == armB["last_cycle"] and armA["cycles"] == armB["cycles"] == n
        assert armA["rc"] == 0 and armB["rc"] == 0
        lost = [k for k in A if k not in B]
        gained = [k for k in B if k not in A]
        common = [k for k in A if k in B]
        changed = [k for k in common if A[k][:3] != B[k][:3]]
        lost_m = sum(1 for k in lost if A[k][3] == "1")
        gained_m = sum(1 for k in gained if B[k][3] == "1")
        r = {"cycles": n, "rowsA": len(A), "rowsB": len(B), "common": len(common), "lost": len(lost), "gained": len(gained), "changed": len(changed),
             "lost_matched": lost_m, "gained_matched": gained_m,
             "A": {k: armA[k] for k in ("ours", "matched", "wsjtx_decodes", "rate_pct", "ours_only_pct", "cpu_s_per_cycle", "last_median_ms", "last_p95_ms", "abandoned_cycles", "lean_error_cycles", "bin_pin")},
             "B": {k: armB[k] for k in ("ours", "matched", "wsjtx_decodes", "rate_pct", "ours_only_pct", "cpu_s_per_cycle", "last_median_ms", "last_p95_ms", "abandoned_cycles", "lean_error_cycles", "bin_pin")},
             "ref_xn_xr": {"lost": REF[name][0], "gained": REF[name][1]}}
        res[name] = r
        for k in ("lost", "gained", "changed", "common"):
            tot[k] += r[k]
        print("%s: rows A %d B %d | common %d lost %d (matched %d) gained %d (matched %d) changed %d | matched A %d B %d of %d | CPU/cycle A %.3f B %.3f | ref xn->xr lost %d gained %d" % (
            name, len(A), len(B), len(common), len(lost), lost_m, len(gained), gained_m, len(changed), armA["matched"], armB["matched"], armA["wsjtx_decodes"],
            armA["cpu_s_per_cycle"], armB["cpu_s_per_cycle"], REF[name][0], REF[name][1]))
    res["total"] = tot
    json.dump(res, open(OUT, "w"), indent=1)
    print("TOTAL", tot)


if __name__ == "__main__":
    main()
