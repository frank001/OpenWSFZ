#!/usr/bin/env python3
"""FLOOR desk count (ruling 2026-12-12-1508 section 2a; go: the Captain). Counts only from the replay rows already on file; no new run.

  python -I start_cut_floor.py

The rows carry stamp, frequency, DT, SNR, batch (1 = round 0, 2 = subtract-and-retry rounds, 3 and 4 = cross-cycle) and text. They carry NEITHER the decoding tier NOR a start-retry mark. So:
 (1) by batch, plus the CQ share (an upper bound on CQ-AP, which only yields CQ messages) on the OFF arm itself; a tier split is shown from the 12-06 probe run of the SAME night on an OLDER build
     (370129c8, no T1-ROUND0), labelled as a stand-in.
 (2) CQ messages in the added no-trace rows.
 (3) "start-retry publishes" = the rows only the ON arm has (a stand-in: a retry word that replaced a decode of the same message is not in it). Floor on OUR SNR.
HK-037 / NFR-021: text is compared and tested for a leading "CQ " in memory; nothing textual is printed.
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


def read(path):
    out = []
    with open(path, encoding="utf-8", errors="replace") as fh:
        for ln in fh:
            c = ln.rstrip("\n").split("\t")
            if len(c) >= 6 and c[0] != "stamp":
                out.append({"ts": c[0], "freq": float(c[1]), "dt": float(c[2]), "snr": float(c[3]), "batch": int(c[4]), "message": c[5]})
    return out


def key(r):
    return (r["ts"], AC.normalize_hash_tokens(r["message"]))


def split(rows, wsx_keys):
    """(matched, no-trace) with the multiset key, in row order."""
    avail = collections.Counter(wsx_keys)
    m, n = [], []
    for r in rows:
        if avail[key(r)] > 0:
            avail[key(r)] -= 1
            m.append(r)
        else:
            n.append(r)
    return m, n


def only(a, b):
    """Rows of a that b does not account for (multiset on the key)."""
    have = collections.Counter(key(r) for r in b)
    out = []
    for r in a:
        if have[key(r)] > 0:
            have[key(r)] -= 1
        else:
            out.append(r)
    return out


def is_cq(r):
    return r["message"].startswith("CQ ")


def by(rows, fn):
    return dict(collections.Counter(fn(r) for r in rows))


def main():
    wsx = [key(r) for r in AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")]
    off, on = read(os.path.join(RUNS, "OFF-rows.csv")), read(os.path.join(RUNS, "ON-rows.csv"))
    off_m, off_n = split(off, wsx)
    batch = lambda r: "batch %d" % r["batch"]
    out = {"1_off_arm": {"matched": len(off_m), "no_trace": len(off_n), "matched_by_batch": by(off_m, batch), "no_trace_by_batch": by(off_n, batch),
                         "matched_CQ": sum(map(is_cq, off_m)), "no_trace_CQ": sum(map(is_cq, off_n))}}

    # stand-in tier split: the 12-06 probe run (same night, older build); published candidates joined to its own rows on cycle, frequency and time
    probe = collections.defaultdict(list)
    with open(os.path.join(S.SC, "runs", "P-OWS-probe.tsv"), newline="") as fh:
        for q in csv.DictReader(fh, delimiter="\t"):
            if q["kind"] == "2" and q["outcome"] in ("1", "5", "8", "16"):
                probe[q["stamp"]].append((float(q["freq"]), float(q["time"]), {"1": "tier A", "5": "tier B", "8": "CQ-AP", "16": "QSO-AP"}[q["outcome"]]))
    old = read(os.path.join(S.SC, "runs", "P-OWS-rows.csv"))

    def tier(r):
        if r["batch"] >= 3:
            return "cross-cycle"
        c = [((r["freq"] - f) / 3.2) ** 2 + ((r["dt"] - t) / 0.1) ** 2 for f, t, _ in probe.get(r["ts"], [])]
        if not c or min(c) > 2.0:
            return "not joined"
        return probe[r["ts"]][c.index(min(c))][2]

    old_m, old_n = split(old, wsx)
    out["1_stand_in_tier_split_older_build"] = {"matched": by(old_m, tier), "no_trace": by(old_n, tier)}

    added, gone = only(on, off), only(off, on)
    add_m, add_n = split(added, wsx)
    gone_m, gone_n = split(gone, wsx)
    out["2_added_rows"] = {"only_in_ON": len(added), "matched": len(add_m), "no_trace": len(add_n), "no_trace_CQ": sum(map(is_cq, add_n)), "matched_CQ": sum(map(is_cq, add_m)),
                           "only_in_OFF": len(gone), "net_no_trace": len(add_n) - len(gone_n), "net_no_trace_CQ": sum(map(is_cq, add_n)) - sum(map(is_cq, gone_n))}
    floors = {}
    for f in (None, -15, -12, -10):
        keep = (lambda r: True) if f is None else (lambda r, f=f: r["snr"] >= f)
        m, n = sum(map(keep, add_m)), sum(map(keep, add_n))
        floors["none" if f is None else "our SNR >= %d" % f] = {"gains": m, "no_trace": n, "gains_per_no_trace": round(m / n, 2) if n else None}
    out["3_floor"] = floors
    json.dump(out, open(os.path.join(RUNS, "floor-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
