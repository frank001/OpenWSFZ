"""SKY-NIGHTS T3 (QA 2026-12-15): one night against the 5-minute space-weather series (X-ray long max, Bz min, wind speed).

WSJT-X decodes per 15 min (counted here from the gathered WSJT-X ALL.TXT; counts only, HK-037), capture level and hum from the night's spectrum_scan.json,
sky bins from dc1's fast-YYYY-MM-DD.csv (copied read-only into the job folder). Descriptive: Spearman per pair, before/after means around given instants, one PNG.
Usage: python sky_night_t3.py --night 20261213_2133 --sky <dir> --out <dir> [--step 02:50 --step 04:20]  (steps are UTC, the night's clock)
"""
from __future__ import annotations

import argparse
import csv
import datetime as dt
import json
import re
import statistics as st
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt  # noqa: E402

ART = Path(r"D:\Projects\claude\OpenWSFZ\worktrees\qa\artefacts")
BIN_MIN = 15
STEP_WINDOW_MIN = 30      # before/after window around a step instant
MIN_BINS = 8              # fewest 15-min bins for a correlation to be quoted


def floor_bin(t: dt.datetime) -> dt.datetime:
    return t.replace(minute=t.minute // BIN_MIN * BIN_MIN, second=0, microsecond=0)


def spearman(a, b):
    def rk(x):
        o = sorted(range(len(x)), key=lambda i: x[i]); r = [0.0] * len(x); i = 0
        while i < len(o):
            j = i
            while j + 1 < len(o) and x[o[j + 1]] == x[o[i]]:
                j += 1
            for k in range(i, j + 1):
                r[o[k]] = (i + j) / 2 + 1
            i = j + 1
        return r
    ra, rb = rk(a), rk(b); ma, mb = st.mean(ra), st.mean(rb)
    den = (sum((x - ma) ** 2 for x in ra) * sum((y - mb) ** 2 for y in rb)) ** 0.5
    return sum((x - ma) * (y - mb) for x, y in zip(ra, rb)) / den if den else float("nan")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--night", required=True)
    ap.add_argument("--sky", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--step", action="append", default=[])
    a = ap.parse_args()
    g = ART / f"{a.night}_endurance_run-gathered"
    start = dt.datetime.strptime(a.night, "%Y%m%d_%H%M")
    # WSJT-X decodes per 15 min
    dec = {}
    for ln in open(g / "wsjt-x" / "ALL.TXT", encoding="utf-8", errors="replace"):
        f = ln.split()
        if len(f) < 8 or f[2] != "Rx" or f[3] != "FT8" or not re.fullmatch(r"\d{6}_\d{6}", f[0]):
            continue
        t = dt.datetime.strptime(f[0], "%y%m%d_%H%M%S")
        if t >= start:
            b = floor_bin(t); dec[b] = dec.get(b, 0) + 1
    # level / hum per 15 min (median of the cycles in the bin)
    lv, hum, fl = {}, {}, {}
    for r in json.load(open(g / "spectrum_scan.json", encoding="utf-8"))["rows"]:
        t = dt.datetime.strptime(r["ts"], "%Y-%m-%dT%H:%M:%SZ")
        b = floor_bin(t)
        lv.setdefault(b, []).append(r["dbfs"]); fl.setdefault(b, []).append(r["floor_db"])
        hum.setdefault(b, []).append(max(r["hum1_over_floor_db"], r["hum2_over_floor_db"]))
    # sky: 5-min bins into 15-min (X-ray max, Bz min, wind mean)
    xr, bz, ws = {}, {}, {}
    for f in sorted(Path(a.sky).glob("fast-*.csv")):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            try:
                t = dt.datetime.strptime(r["bin_utc"], "%Y-%m-%dT%H:%M:%SZ")
                b = floor_bin(t)
                if r["xray_long_max"]: xr.setdefault(b, []).append(float(r["xray_long_max"]))
                if r["bz_min"]: bz.setdefault(b, []).append(float(r["bz_min"]))
                if r["wind_speed"]: ws.setdefault(b, []).append(float(r["wind_speed"]))
            except (ValueError, KeyError):
                pass
    bins = sorted(b for b in dec if b in lv and b in xr and b in bz and b in ws)
    # the first and last bins may be partial; drop them
    bins = bins[1:-1]
    S = {"decodes/15min": [dec[b] for b in bins], "level_dbfs": [st.median(lv[b]) for b in bins], "hum_over_floor_db": [st.median(hum[b]) for b in bins],
         "xray_long_max": [max(xr[b]) for b in bins], "bz_min": [min(bz[b]) for b in bins], "wind_speed": [st.mean(ws[b]) for b in bins]}
    res = {"night": a.night, "bins": len(bins), "from": bins[0].isoformat(), "to": bins[-1].isoformat(), "spearman": {}, "steps": {},
           "ranges": {k: [round(min(v), 3), round(max(v), 3)] for k, v in S.items()}}
    if len(bins) >= MIN_BINS:
        for sk in ("xray_long_max", "bz_min", "wind_speed"):
            for tg in ("decodes/15min", "level_dbfs", "hum_over_floor_db"):
                res["spearman"][f"{sk} vs {tg}"] = round(spearman(S[sk], S[tg]), 3)
    for hhmm in a.step:
        h, m = map(int, hhmm.split(":"))
        t0 = dt.datetime.combine(start.date(), dt.time(h, m))
        if t0 < start:
            t0 += dt.timedelta(days=1)
        w = dt.timedelta(minutes=STEP_WINDOW_MIN)
        pre = [i for i, b in enumerate(bins) if t0 - w <= b < t0]; post = [i for i, b in enumerate(bins) if t0 <= b < t0 + w]
        res["steps"][hhmm] = {k: [round(st.mean(v[i] for i in pre), 3) if pre else None, round(st.mean(v[i] for i in post), 3) if post else None] for k, v in S.items()}
    out = Path(a.out); out.mkdir(parents=True, exist_ok=True)
    (out / f"t3_{a.night}.json").write_text(json.dumps(res, indent=1), encoding="utf-8")
    fig, ax = plt.subplots(6, 1, figsize=(10, 12), sharex=True)
    for axx, (k, v) in zip(ax, S.items()):
        axx.plot(bins, v, lw=1.2); axx.set_ylabel(k, fontsize=8)
        if k == "xray_long_max": axx.set_yscale("log")
        for hhmm in a.step:
            h, m = map(int, hhmm.split(":")); t0 = dt.datetime.combine(start.date(), dt.time(h, m)); t0 += dt.timedelta(days=1) if t0 < start else dt.timedelta()
            axx.axvline(t0, color="gray", ls=":", lw=1)
    ax[0].set_title(f"Night {a.night}: WSJT-X decodes, capture level, hum and sky (5-min space weather, 15-min bins, UTC)")
    fig.autofmt_xdate(); fig.tight_layout(); fig.savefig(out / f"t3_{a.night}.png", dpi=110)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
