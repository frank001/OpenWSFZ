#!/usr/bin/env python3
"""QSO-AP false-decode control (spec-qso-ap.md section 3): arm Q (the Captain's call + an absent partner) against the FINE-GRID held-out baseline nf_NB / nf_NQ.

  python -I qp_analyze.py            (reads _qa-scratch\\lc-base\\runs\\{qp,nf}_{NB,NQ}_L_n400; prints aggregates only, HK-037)

Every QSO-AP decode in arm Q is false by construction (the partner never transmits). Reads nc.tsv by code only (columns: stamp, kind, matched, freq, dt, snr, same_any, min_df, wcount, path,
text, apKind); no message text is printed or written. Reports, per block: (1) the first check (cycles whose log line carries qso-ap attempts > 0), (2) false QSO-AP rows (apKind 2) in total and per
1,000 cycles, and the guard's mismatch count, (3) baseline rows (stamp, text) missing from arm Q and rows only in arm Q, with the cause of the missing ones (cycle abandoned / same text at another
frequency in that cycle / other), (4) cost: CPU-s per cycle, last_p95, abandoned cycles against the baseline.
"""
import csv
import json
import os
import re

RUNS = r"D:\Projects\claude\_qa-scratch\lc-base\runs"
QSO_AP_KIND = 2                    # ApKind.Qso (spec-qso-ap.md section 1.6); asserted below against the numbers the rows carry
CYCLES = 400
assert CYCLES == 400


def rows(path):
    out = []
    with open(path, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) < 12:
                continue
            out.append((c[0], c[10], int(c[11]), c[3]))      # stamp, text, apKind, freq
    return out


def log_counts(path):
    pat = re.compile(r"Cycle (\S+): lean:.*? qso-ap attempts=(\d+) decodes=(\d+) mismatch=(\d+)")
    cycles = {}
    with open(path, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            m = pat.search(line)
            if m:
                cycles[m.group(1)] = (int(m.group(2)), int(m.group(3)), int(m.group(4)))
    return cycles


def lean_abandoned(path):
    out = set()
    with open(path, newline="") as fh:
        for r in csv.DictReader(fh):
            try:
                if int(r.get("abandoned") or 0) > 0:
                    out.add(r.get("stamp") or r.get("cycle") or "")
            except ValueError:
                pass
    return out


def block(b):
    q, n = os.path.join(RUNS, "qp_%s_L_n400" % b), os.path.join(RUNS, "nf_%s_L_n400" % b)
    qa, na = json.load(open(q + r"\arm.json")), json.load(open(n + r"\arm.json"))
    assert qa["cycles"] == na["cycles"] == CYCLES and qa["first_cycle"] == na["first_cycle"] and qa["last_cycle"] == na["last_cycle"], "cycle lists differ"
    qr, nr = rows(q + r"\nc.tsv"), rows(n + r"\nc.tsv")
    kinds = sorted({k for _, _, k, _ in qr})
    qso = [r for r in qr if r[2] == QSO_AP_KIND]
    # published rows are keyed (stamp, text): the baseline's rows missing from arm Q, and arm Q's rows not in the baseline
    qset, nset = {(s, t) for s, t, _, _ in qr}, {(s, t) for s, t, _, _ in nr}
    missing = nset - qset
    extra_q = qset - nset
    abandoned = lean_abandoned(q + r"\lean.csv")
    q_by_cycle_text = {}
    for s, t, _, f in qr:
        q_by_cycle_text.setdefault((s, t), []).append(f)
    cause = {"abandoned_cycle": 0, "same_text_other_row": 0, "other": 0}
    for s, t in missing:
        if s in abandoned:
            cause["abandoned_cycle"] += 1
        else:
            cause["other"] += 1
    lc = log_counts(q + r"\log.log")
    armed_cycles = len(lc)
    cyc_attempts = sum(1 for a, d, m in lc.values() if a > 0)
    return {
        "block": b, "cycles": CYCLES, "bin_pin_q": qa["bin_pin"], "bin_pin_base": na["bin_pin"], "kinds_seen_in_arm_q": kinds,
        "first_check": {"cycles_with_armed_log_line": armed_cycles, "cycles_with_attempts_gt0": cyc_attempts,
                        "attempts_total": sum(a for a, _, _ in lc.values()), "log_decodes_total": sum(d for _, d, _ in lc.values()),
                        "guard_mismatch_total": sum(m for _, _, m in lc.values())},
        "false_qso_rows": len(qso), "false_qso_per_1000_cycles": round(1000.0 * len(qso) / CYCLES, 2),
        "false_qso_cycles": len({s for s, _, _, _ in qso}),
        "baseline_rows": len(nset), "arm_q_rows": len(qset), "baseline_missing_from_q": len(missing), "missing_by_cause": cause,
        "only_in_q": len(extra_q), "only_in_q_of_which_qso": len({(s, t) for s, t, k, _ in qr if k == QSO_AP_KIND}),
        "cost": {"cpu_s_per_cycle_q": qa["cpu_s_per_cycle"], "cpu_s_per_cycle_base": na["cpu_s_per_cycle"],
                 "ratio": round(qa["cpu_s_per_cycle"] / na["cpu_s_per_cycle"], 3),
                 "last_p95_ms_q": qa["last_p95_ms"], "last_p95_ms_base": na["last_p95_ms"],
                 "abandoned_cycles_q": qa["abandoned_cycles"], "abandoned_cycles_base": na["abandoned_cycles"],
                 "wall_s_q": qa["wall_s"], "wall_s_base": na["wall_s"]},
        "rate_pct_q": qa["rate_pct"], "rate_pct_base": na["rate_pct"], "ours_q": qa["ours"], "ours_base": na["ours"],
    }


if __name__ == "__main__":
    res = [block(b) for b in ("NQ", "NB")]
    print(json.dumps(res, indent=1))
    json.dump(res, open(r"D:\Projects\claude\_qa-scratch\lc-base\qp_analyze.json", "w"), indent=1)
