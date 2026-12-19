"""SKY-NIGHTS T1/T2 (QA 2026-12-15, Architect spec qa/rr-study/2026-12-15-2041-architect-to-qa-spec-sky-nights.md).

Per night: WSJT-X decodes per UTC hour, distinct calls, median SNR (counted here, counts out only: HK-037) against the sky indices copied from dc1
(`ssh dc1-claude`, read only) into the job folder. Per UTC hour: deviation of an hour's count from that clock hour's median over the nights, Spearman against Hp30.
Descriptive only. Usage: python sky_nights.py --sky <dir with indices.csv> --out <dir> NIGHT_STAMP [NIGHT_STAMP ...]
A night's WSJT-X ALL.TXT is artefacts/<stamp>_endurance_run-gathered/wsjt-x/ALL.TXT (gathered) or --wsjtx-live for the running night.
Only hours fully covered by the night are used (the first and last partial hours are dropped).
"""
from __future__ import annotations

import argparse
import collections
import csv
import datetime as dt
import json
import re
import statistics as st
from pathlib import Path

ART = Path(r"D:\Projects\claude\OpenWSFZ\worktrees\qa\artefacts")
CALL = re.compile(r"^(?:[A-Z0-9]{1,3}/)?[A-Z0-9]{1,2}[0-9][A-Z0-9]{0,3}[A-Z](?:/[A-Z0-9]{1,4})?$")
GRID = re.compile(r"[A-R]{2}[0-9]{2}")
NOT_CALLS = {"CQ", "DX", "RR73", "RRR", "73"}
MIN_NIGHTS_PER_HOUR = 4       # spec section 1: only hours present on at least 4 nights
HOUR_FULL_S = 3540            # an hour counts as covered when decodes span >= 59 min of it


def parse_wsjtx(path: Path):
    """{(date, hour): [n, calls set, snr list, first_s, last_s]} from a WSJT-X ALL.TXT (FT8 Rx lines only). Message text stays in this function."""
    hrs = {}
    for ln in open(path, encoding="utf-8", errors="replace"):
        f = ln.split()
        if len(f) < 8 or f[2] != "Rx" or f[3] != "FT8" or not re.fullmatch(r"\d{6}_\d{6}", f[0]):
            continue
        d, t = f[0][:6], f[0]
        key = (d, int(t[7:9]))
        sec = int(t[9:11]) * 60 + int(t[11:13])
        e = hrs.setdefault(key, [0, set(), [], sec, sec])
        e[0] += 1
        e[3] = min(e[3], sec)
        e[4] = max(e[4], sec)
        try:
            e[2].append(int(f[4]))
        except ValueError:
            pass
        for tok in f[7:]:
            if tok not in NOT_CALLS and CALL.match(tok) and not GRID.fullmatch(tok):
                e[1].add(tok)
    return hrs


def load_sky(sky_dir: Path):
    hp, kp, fobs, sn = {}, {}, {}, {}
    for r in csv.DictReader(open(sky_dir / "indices.csv", encoding="utf-8")):
        try:
            v = float(r["value"])
        except ValueError:
            continue
        t = dt.datetime.strptime(r["t_utc"], "%Y-%m-%dT%H:%M:%SZ")
        {"Hp30": hp, "Kp": kp, "Fobs": fobs, "SN": sn}.get(r["index"], {})[t] = v
    return hp, kp, fobs, sn


def hour_hp30(hp, day, hour):
    t0 = dt.datetime.strptime(day, "%y%m%d") + dt.timedelta(hours=hour)
    v = [hp[t] for t in (t0, t0 + dt.timedelta(minutes=30)) if t in hp]
    return sum(v) / len(v) if v else None


def hour_kp(kp, day, hour):
    t0 = dt.datetime.strptime(day, "%y%m%d") + dt.timedelta(hours=hour)
    cand = [t for t in kp if t <= t0 and (t0 - t) < dt.timedelta(hours=3)]
    return kp[max(cand)] if cand else None


def ranks(x):
    o = sorted(range(len(x)), key=lambda i: x[i])
    r = [0.0] * len(x)
    i = 0
    while i < len(o):
        j = i
        while j + 1 < len(o) and x[o[j + 1]] == x[o[i]]:
            j += 1
        for k in range(i, j + 1):
            r[o[k]] = (i + j) / 2 + 1
        i = j + 1
    return r


def spearman(a, b):
    ra, rb = ranks(a), ranks(b)
    ma, mb = st.mean(ra), st.mean(rb)
    num = sum((x - ma) * (y - mb) for x, y in zip(ra, rb))
    den = (sum((x - ma) ** 2 for x in ra) * sum((y - mb) ** 2 for y in rb)) ** 0.5
    return num / den if den else float("nan")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--sky", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--wsjtx-live", help="ALL.TXT of WSJT-X for a night still running (stamp given last)")
    ap.add_argument("nights", nargs="+")
    a = ap.parse_args()
    hp, kp, fobs, sn = load_sky(Path(a.sky))
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    rows = []
    t1 = []
    for stamp in a.nights:
        p = ART / f"{stamp}_endurance_run-gathered" / "wsjt-x" / "ALL.TXT"
        if a.wsjtx_live and stamp == a.nights[-1] and not p.is_file():
            p = Path(a.wsjtx_live)
        hrs = parse_wsjtx(p)
        start = dt.datetime.strptime(stamp, "%Y%m%d_%H%M")
        used = []
        for (d, h), (n, calls, snr, s0, s1) in sorted(hrs.items()):
            t = dt.datetime.strptime(d, "%y%m%d") + dt.timedelta(hours=h)
            # fully covered: the decodes span (nearly) the whole hour, and the hour is not the start hour
            if (s1 - s0) < HOUR_FULL_S - 60 or t <= start.replace(minute=0, second=0):
                continue
            hh = hour_hp30(hp, d, h)
            row = {"night": stamp, "date": d, "hour": h, "decodes": n, "calls": len(calls), "snr_med": st.median(snr) if snr else None, "hp30": hh, "kp": hour_kp(kp, d, h)}
            rows.append(row)
            used.append(row)
        if used:
            kps = [r["kp"] for r in used if r["kp"] is not None]
            hps = [r["hp30"] for r in used if r["hp30"] is not None]
            t1.append({"night": stamp, "hours": len(used), "decodes_per_h_mean": round(st.mean(r["decodes"] for r in used)), "calls_per_h_mean": round(st.mean(r["calls"] for r in used)),
                       "snr_med": st.median(r["snr_med"] for r in used if r["snr_med"] is not None), "kp_mean": round(st.mean(kps), 2) if kps else None, "kp_max": max(kps) if kps else None,
                       "hp30_mean": round(st.mean(hps), 2) if hps else None})
    # T2: deviation from the median over nights for the same clock hour
    byhour = collections.defaultdict(list)
    for r in rows:
        byhour[r["hour"]].append(r["decodes"])
    xs, ys = [], []
    for r in rows:
        vs = byhour[r["hour"]]
        if len(vs) >= MIN_NIGHTS_PER_HOUR and r["hp30"] is not None:
            r["dev"] = r["decodes"] / st.median(vs)
            xs.append(r["dev"])
            ys.append(r["hp30"])
    res = {"T1": t1, "T2": {"n": len(xs), "spearman_dev_vs_hp30": spearman(xs, ys) if len(xs) > 2 else None}, "sky_status_used": "see indices.csv status column (pre = preliminary)"}
    nk = [(r["kp_mean"], r["decodes_per_h_mean"]) for r in t1 if r["kp_mean"] is not None]
    if len(nk) > 2:
        res["T1_spearman_kp_vs_decodes_per_h"] = spearman([k for k, _ in nk], [d for _, d in nk])
    (out / "t1_t2.json").write_text(json.dumps(res, indent=1), encoding="utf-8")
    with open(out / "night_hours.csv", "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=["night", "date", "hour", "decodes", "calls", "snr_med", "hp30", "kp", "dev"])
        w.writeheader()
        for r in rows:
            w.writerow({k: r.get(k) for k in w.fieldnames})
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
