"""PSK Reporter side of an endurance night (QA 2026-12-16): what our app uploaded against what PSK Reporter holds for those uploads. AGGREGATES ONLY (NFR-021, HK-037).

Sent side: the daemon log's `psk-reporter: datagram sent ... N record(s); excluded since the last datagram: ...` lines (counts). Held side: <corpus>/psk_reports.jsonl (the fetcher polled
the public retrieve API during the run; WSJT-X upload is OFF in its ini, so every report is ours). Sender callsigns and locators are used inside this script only (distinct counts,
great-circle distance buckets); the receiver's locator is never printed. WSJT-X cross-check: the share of reported senders that WSJT-X also decoded in the same UTC hour (counts of calls).
Usage: python psk_night_summary.py --night 20261215_2102
"""
from __future__ import annotations

import argparse
import collections
import datetime as dt
import glob
import json
import math
import re
import statistics as st
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import sky_nights as sn  # noqa: E402

EARTH_KM = 6371.0
DIST_EDGES_KM = (500, 1500, 3000, 6000)     # buckets: <500, 500-1500, 1500-3000, 3000-6000, >=6000


def grid_to_ll(g):
    g = g.strip()
    if len(g) < 4 or not re.fullmatch(r"[A-Ra-r]{2}[0-9]{2}([A-Xa-x]{2})?", g[:6] if len(g) >= 6 else g[:4]):
        return None
    g = g.upper()
    lon = (ord(g[0]) - 65) * 20 - 180 + int(g[2]) * 2
    lat = (ord(g[1]) - 65) * 10 - 90 + int(g[3])
    if len(g) >= 6 and re.fullmatch(r"[A-X]{2}", g[4:6]):
        lon += (ord(g[4]) - 65) * (2 / 24) + 1 / 24
        lat += (ord(g[5]) - 65) * (1 / 24) + 1 / 48
    else:
        lon += 1.0
        lat += 0.5
    return math.radians(lat), math.radians(lon)


def dist_km(a, b):
    (la, oa), (lb, ob) = a, b
    c = math.sin(la) * math.sin(lb) + math.cos(la) * math.cos(lb) * math.cos(oa - ob)
    return EARTH_KM * math.acos(max(-1.0, min(1.0, c)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--night", required=True)
    a = ap.parse_args()
    corpus = sn.ART / f"{a.night}_endurance_run"
    g = sn.ART / f"{a.night}_endurance_run-gathered"
    sent, excl = 0, collections.Counter()
    rx = re.compile(r"datagram sent at \S+: (\d+) record\(s\); excluded since the last datagram: (.*)$")
    ndg = 0
    for lf in sorted(glob.glob(str(corpus / "daemon-logs" / "*.log"))):
        for ln in open(lf, encoding="utf-8", errors="replace"):
            m = rx.search(ln)
            if m:
                ndg += 1
                sent += int(m.group(1))
                for k, v in re.findall(r"(\w+)=(\d+)", m.group(2)):
                    excl[k] += int(v)
    print(f"sent side: {ndg} datagrams, {sent} records; excluded since last datagram (sums): {dict(excl)}")
    rep = [json.loads(x) for x in open(corpus / "psk_reports.jsonl", encoding="utf-8")]
    t0 = int(dt.datetime.strptime(a.night, "%Y%m%d_%H%M").replace(tzinfo=dt.timezone.utc).timestamp())
    rep = [r for r in rep if int(r["flowStartSeconds"]) >= t0]
    print(f"held side: {len(rep)} reports at/after the start; modes {dict(collections.Counter(r['mode'] for r in rep))}; held/sent = {len(rep) / sent:.3f}" if sent else "no sent records")
    freqs = [int(r["frequency"]) for r in rep]
    print(f"frequency MHz min {min(freqs)/1e6:.4f} max {max(freqs)/1e6:.4f}")
    byh = collections.defaultdict(list)
    for r in rep:
        t = dt.datetime.fromtimestamp(int(r["flowStartSeconds"]), dt.timezone.utc)
        byh[(t.strftime("%y%m%d"), t.hour)].append(r)
    rx_ll = None
    for r in rep:
        rx_ll = grid_to_ll(r.get("receiverLocator", "")) or rx_ll
    wj = sn.parse_wsjtx(g / "wsjt-x" / "ALL.TXT")
    wj_calls = {}
    # calls per WSJT-X hour are held in parse_wsjtx's sets
    for k, v in wj.items():
        wj_calls[k] = v[1]
    allsnd, allseen = set(), 0
    print("hour | reports | distinct senders | median SNR | median km | share of senders also in WSJT-X that hour")
    buckets = collections.Counter()
    for k in sorted(byh):
        rs = byh[k]
        snd = {r["senderCallsign"] for r in rs}
        allsnd |= snd
        snrs = []
        for r in rs:
            try:
                snrs.append(int(r["sNR"]))
            except (ValueError, KeyError):
                pass
        ds = []
        for r in rs:
            s_ll = grid_to_ll(r.get("senderLocator", ""))
            if s_ll and rx_ll:
                d = dist_km(rx_ll, s_ll)
                ds.append(d)
                buckets[sum(d >= e for e in DIST_EDGES_KM)] += 1
        wc = wj_calls.get(k, set())
        share = len(snd & wc) / len(snd) if snd else float("nan")
        print(f"{k[0]} {k[1]:02d} | {len(rs)} | {len(snd)} | {st.median(snrs) if snrs else None} | {round(st.median(ds)) if ds else None} | {share:.2f}")
    dx = {r.get("senderDXCC") for r in rep if r.get("senderDXCC")}
    print(f"night: {len(allsnd)} distinct senders, {len(dx)} DXCC entities")
    lab = ["<500 km", "500-1500", "1500-3000", "3000-6000", ">=6000"]
    tot = sum(buckets.values())
    print("distance buckets (share of reports with locators):", {lab[i]: round(buckets[i] / tot, 3) for i in range(5)} if tot else None, "n", tot)


if __name__ == "__main__":
    main()
