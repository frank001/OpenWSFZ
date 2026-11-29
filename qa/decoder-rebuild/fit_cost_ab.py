#!/usr/bin/env python3
"""FIT-COST A/B (spec docs/decoder-rebuild/spec-fit-cost.md section 6): arm A = main befff52d (tag fcA, libft8 efe4c524...), arm B = qa/sprint-fit-cost tip 72bcc0da
(feat/fit-cost 8f304942, tag fcB, libft8 a7a4f278..., shim 20260086), the S40/H40/H20 slices (170/240/240 cycles), the same harness source (NoClassic) built against each tree,
same runner (lc_base_run.py), one session, idle PC.

  python -I fit_cost_ab.py   -> printed tables + D:\\Projects\\claude\\_qa-scratch\\fit-cost-ab\\ab.json (aggregates only)

Rows are keyed on (cycle stamp, message text) INSIDE this script only (HK-037); every printed number is a count or a mean. nc.tsv columns: stamp,kind,matched,freq,dt,snr,...,text at 10.
lean.csv per-stage CPU columns (ms per cycle): fit_cpu_ms, decode_cpu_ms, xr_cpu_ms. Recommendation line (spec section 6, not a gate): rate B - A >= -0.30 pp and ours_only B - A <= +0.20 pp on every slice.
"""
import csv
import json
import os

SC = r"D:\Projects\claude\_qa-scratch"
RUNS = os.path.join(SC, "lc-base", "runs")
OUT = os.path.join(SC, "fit-cost-ab", "ab.json")
SLICES = (("S40", 170), ("H40", 240), ("H20", 240))
REF = {"S40": (0, 4), "H40": (0, 9), "H20": (0, 20)}   # FG-LOSS xn -> xr: (lost, gained)
RATE_BAR, OURS_BAR = -0.30, 0.20
PIN_A, PIN_B = "efe4c5245c72044b", "a7a4f2785867e747"
assert sum(n for _, n in SLICES) == 650


def load(tag, name, n):
    d = os.path.join(RUNS, "%s_%s_L_n%d" % (tag, name, n))
    arm = json.load(open(os.path.join(d, "arm.json")))
    rows = {}
    with open(os.path.join(d, "nc.tsv"), encoding="utf-8", newline="") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) < 11:
                continue
            rows[(c[0], c[10].strip())] = (c[3], c[4], c[5], c[2])
    st = {"fit": 0.0, "decode": 0.0, "xr": 0.0, "n": 0}
    with open(os.path.join(d, "lean.csv"), encoding="utf-8", newline="") as fh:
        for r in csv.DictReader(fh):
            st["fit"] += float(r["fit_cpu_ms"] or 0); st["decode"] += float(r["decode_cpu_ms"] or 0); st["xr"] += float(r["xr_cpu_ms"] or 0); st["n"] += 1
    assert st["n"] == n
    stage = {k: round(st[k] / n / 1000.0, 3) for k in ("fit", "decode", "xr")}
    return arm, rows, stage


def main():
    res = {}
    tot = {"lost": 0, "gained": 0, "changed": 0, "common": 0}
    allok = True
    for name, n in SLICES:
        armA, A, sA = load("fcA", name, n)
        armB, B, sB = load("fcB", name, n)
        assert armA["first_cycle"] == armB["first_cycle"] and armA["last_cycle"] == armB["last_cycle"] and armA["cycles"] == armB["cycles"] == n
        assert armA["rc"] == 0 and armB["rc"] == 0 and armA["bin_pin"] == PIN_A and armB["bin_pin"] == PIN_B
        lost = [k for k in A if k not in B]
        gained = [k for k in B if k not in A]
        common = [k for k in A if k in B]
        changed = [k for k in common if A[k][:3] != B[k][:3]]
        lost_m = sum(1 for k in lost if A[k][3] == "1")
        gained_m = sum(1 for k in gained if B[k][3] == "1")
        dr = armB["rate_pct"] - armA["rate_pct"]
        do = armB["ours_only_pct"] - armA["ours_only_pct"]
        ok = dr >= RATE_BAR and do <= OURS_BAR
        allok = allok and ok
        r = {"cycles": n, "rowsA": len(A), "rowsB": len(B), "common": len(common), "lost": len(lost), "gained": len(gained), "changed": len(changed),
             "lost_matched": lost_m, "gained_matched": gained_m, "rate_delta_pp": round(dr, 3), "ours_only_delta_pp": round(do, 3), "line_ok": ok,
             "stage_cpu_s_per_cycle": {"A": sA, "B": sB},
             "A": {k: armA[k] for k in ("ours", "matched", "wsjtx_decodes", "rate_pct", "ours_only_pct", "cpu_s_per_cycle", "last_median_ms", "last_p95_ms", "abandoned_cycles", "lean_error_cycles", "wall_s")},
             "B": {k: armB[k] for k in ("ours", "matched", "wsjtx_decodes", "rate_pct", "ours_only_pct", "cpu_s_per_cycle", "last_median_ms", "last_p95_ms", "abandoned_cycles", "lean_error_cycles", "wall_s")},
             "ref_xn_xr": {"lost": REF[name][0], "gained": REF[name][1]}}
        res[name] = r
        for k in ("lost", "gained", "changed", "common"):
            tot[k] += r[k]
        print("%s: rows A %d B %d | common %d lost %d (m %d) gained %d (m %d) changed %d | matched A %d B %d of %d | rate A %.3f B %.3f (%+.3f pp) | ours_only A %.3f B %.3f (%+.3f pp) | line %s" % (
            name, len(A), len(B), len(common), len(lost), lost_m, len(gained), gained_m, len(changed), armA["matched"], armB["matched"], armA["wsjtx_decodes"],
            armA["rate_pct"], armB["rate_pct"], dr, armA["ours_only_pct"], armB["ours_only_pct"], do, "OK" if ok else "OUTSIDE"))
        print("   CPU-s/cycle total A %.3f B %.3f (B/A %.3f) | fit A %.3f B %.3f (%.3f) | decode A %.3f B %.3f | xr A %.3f B %.3f | p95 ms A %d B %d (%.3f) | median ms A %d B %d | abandoned A %d B %d, error A %d B %d | ref xn->xr lost %d gained %d" % (
            armA["cpu_s_per_cycle"], armB["cpu_s_per_cycle"], armB["cpu_s_per_cycle"] / armA["cpu_s_per_cycle"], sA["fit"], sB["fit"], sB["fit"] / sA["fit"],
            sA["decode"], sB["decode"], sA["xr"], sB["xr"], armA["last_p95_ms"], armB["last_p95_ms"], armB["last_p95_ms"] / armA["last_p95_ms"],
            armA["last_median_ms"], armB["last_median_ms"], armA["abandoned_cycles"], armB["abandoned_cycles"], armA["lean_error_cycles"], armB["lean_error_cycles"], REF[name][0], REF[name][1]))
    res["total"] = tot
    res["line_ok_all"] = allok
    json.dump(res, open(OUT, "w"), indent=1)
    print("TOTAL", tot, "recommendation line met on every slice:", allok)


if __name__ == "__main__":
    main()
