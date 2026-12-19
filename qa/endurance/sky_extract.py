"""SKY-NIGHTS section 2 (QA 2026-12-16): per-UTC-hour sky extract for one night, numbers only, written as <night>-gathered/sky.csv (HK-016).

Columns: date, hour, wsjtx_decodes, wsjtx_calls, wsjtx_snr_med, noise_level_dbfs_med, noise_hum_db_med (the app's noise-levels.csv: larger of hum50/hum100 over floor), kp, hp30,
xray_long_max, bz_min, wind_speed_mean, then foF2 and MUF(3000) medians for each of the nearest three ionosondes (Dourbes DB049, Fairford FF051, Juliusruh JR055).
Sky files are dc1's /var/lib/tbd-sky/data (copied read-only into the job folder). Counts only from ALL.TXT (HK-037). Usage: python sky_extract.py --night 20261215_2102 --sky <dir> [--out <csv>]
"""
from __future__ import annotations

import argparse
import csv
import datetime as dt
import glob
import statistics as st
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import sky_nights as sn  # noqa: E402

STATIONS = ("DB049", "FF051", "JR055")


def med(v):
    v = [x for x in v if x is not None]
    return round(st.median(v), 3) if v else None


def fl(x):
    try:
        return float(x)
    except (TypeError, ValueError):
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--night", required=True)
    ap.add_argument("--sky", required=True)
    ap.add_argument("--out")
    a = ap.parse_args()
    g = sn.ART / f"{a.night}_endurance_run-gathered"
    corpus = sn.ART / f"{a.night}_endurance_run"
    start = dt.datetime.strptime(a.night, "%Y%m%d_%H%M")
    wj = sn.parse_wsjtx(g / "wsjt-x" / "ALL.TXT")
    hp, kp, _, _ = sn.load_sky(Path(a.sky))
    key = lambda t: (t.strftime("%y%m%d"), t.hour)  # noqa: E731
    lev, hum = {}, {}
    nl = corpus / "noise-levels.csv"
    if nl.is_file():
        for r in csv.DictReader(open(nl, encoding="utf-8")):
            t = dt.datetime.strptime(r["utc"], "%y%m%d_%H%M%S")
            lev.setdefault(key(t), []).append(fl(r["level_dbfs"]))
            hum.setdefault(key(t), []).append(max(fl(r["hum50_db"]), fl(r["hum100_db"])))
    fast = {}
    for f in sorted(glob.glob(str(Path(a.sky) / "fast-*.csv"))):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            t = dt.datetime.strptime(r["bin_utc"], "%Y-%m-%dT%H:%M:%SZ")
            e = fast.setdefault(key(t), {"x": [], "b": [], "w": []})
            e["x"].append(fl(r["xray_long_max"])); e["b"].append(fl(r["bz_min"])); e["w"].append(fl(r["wind_speed"]))
    iono = {}
    for f in sorted(glob.glob(str(Path(a.sky) / "iono-*.csv"))):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            if r["station"] in STATIONS:
                t = dt.datetime.strptime(r["obs_utc"], "%Y-%m-%dT%H:%M:%SZ")
                e = iono.setdefault((r["station"],) + key(t), {"f": [], "m": []})
                e["f"].append(fl(r["fof2_mhz"])); e["m"].append(fl(r["mufd_mhz"]))
    cols = ["date", "hour", "wsjtx_decodes", "wsjtx_calls", "wsjtx_snr_med", "noise_level_dbfs_med", "noise_hum_db_med", "kp", "hp30", "xray_long_max", "bz_min", "wind_speed_mean"]
    for s in STATIONS:
        cols += [f"{s}_foF2_mhz", f"{s}_mufd_mhz"]
    out = Path(a.out) if a.out else g / "sky.csv"
    with open(out, "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(cols)
        for (d, h), (n, calls, snr, s0, s1) in sorted(wj.items()):
            t = dt.datetime.strptime(d, "%y%m%d") + dt.timedelta(hours=h)
            if t < start.replace(minute=0, second=0):
                continue
            k = (d, h)
            fe = fast.get(k, {})
            row = [d, h, n, len(calls), st.median(snr) if snr else None, med(lev.get(k, [])), med(hum.get(k, [])), sn.hour_kp(kp, d, h), sn.hour_hp30(hp, d, h),
                   max((x for x in fe.get("x", []) if x is not None), default=None), min((x for x in fe.get("b", []) if x is not None), default=None),
                   med(fe.get("w", []))]
            for s in STATIONS:
                e = iono.get((s,) + k, {})
                row += [med(e.get("f", [])), med(e.get("m", []))]
            w.writerow(row)
    print("wrote", out)


if __name__ == "__main__":
    main()
