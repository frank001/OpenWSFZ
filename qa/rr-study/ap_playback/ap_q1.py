"""AP-PLAYBACK Architect Q1 (the 255): where does the cross-cycle stage lose a target whose prior text the daemon had 30/60/90 s earlier?  Counts only (NFR-021).

Targets: B-only decodes (against A) that the daemon does not have, with the SAME text in the daemon's ALL.TXT at cycle i-2, i-4 or i-6 (the followup's "xc_prior_in_daemon").
Rows, exclusive, first match wins (Architect's message 2026-11-30):
  (a) prior not in the store: no harness row at all for that text at i-2/-4/-6 ('no_harness_row'), or only batch 3/4 rows ('chained'), or the text is hashed ('hashed')
  (b) in the store, but no probe row (template not tested: budget, or excluded)
  (c) tested, S_E* < T_E     (d) S_E* >= T_E, S_P < T_P     (e) clears both, vetoed (R14)     (f) clears both, not vetoed (detected; not published: should be 0)
Join: the target's prior = a harness (nc.tsv) row with kind 1 or 2 and the same text at cycle i-age; its probe row = the one at cycle i with that age, prior_freq_hz equal and prior_dt within 0.05 s (the store's dt differs from nc.tsv's by 0, +-0.02 or +-0.04 s) and the same batch.
If several priors qualify the best (largest S_E*) probe row decides.  T_E and T_P are read per cycle from xc.csv.
"""
from __future__ import annotations

import argparse
import collections
import csv
import datetime as dt
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), "endurance"))
import anova_common as ac  # noqa: E402
from ap_check import load_playlog  # noqa: E402
from ap_followup import lines  # noqa: E402

RUN = r"D:\Projects\claude\_qa-scratch\lc-base\runs\ap_NB_L_n400"
FMT = "%y%m%d_%H%M%S"


def shift(stamp: str, cycles: int) -> str:
    return (dt.datetime.strptime(stamp, FMT) - dt.timedelta(seconds=15 * cycles)).strftime(FMT)


def band(x: float) -> str:
    return "<0.5" if x < 0.5 else "0.5-0.7" if x < 0.7 else "0.7-0.8" if x < 0.8 else "0.8-0.9" if x < 0.9 else "0.9-1.0"


def dfband(d: float) -> str:
    d = abs(d)
    return "<=3" if d <= 3 else "3-10" if d <= 10 else "10-50" if d <= 50 else ">50"


def main() -> None:
    ap = argparse.ArgumentParser()
    for k in ("run-dir", "a", "b", "d", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args()
    _w, plays = load_playlog(a.run_dir)
    s2o = {p["slot_stamp"]: p["wav"] for p in plays}
    order = {p["wav"]: i for i, p in enumerate(plays)}
    LA, LB, LD = lines(a.a, s2o), lines(a.b, s2o), lines(a.d, s2o)
    A = collections.Counter((o, t) for o, t, *_ in LA)
    D = collections.Counter((o, t) for o, t, *_ in LD)
    Bc = collections.Counter((o, t) for o, t, *_ in LB)
    G = Bc - A
    dtxt = collections.defaultdict(set)
    for o, t, *_ in LD:
        dtxt[t].add(order[o])
    # harness rows: (stamp, text) -> list of (kind, freq, dt)
    hrows = collections.defaultdict(list)
    for line in open(RUN + r"\nc.tsv", encoding="utf8"):
        t = line.rstrip("\n").split("\t")
        hrows[(t[0], ac.normalize_hash_tokens(t[10].strip()))].append((int(t[1]), int(float(t[3])), float(t[4])))
    # probe rows by (stamp, age)
    probe = collections.defaultdict(list)
    for r in csv.DictReader(open(RUN + r"\probe.csv", encoding="utf8")):
        probe[(r["stamp"], int(r["prior_age_cycles"]))].append((int(float(r["prior_freq_hz"])), float(r["prior_dt_s"]), float(r["s_e_star"]), float(r["s_p"]), r["vetoed"] == "1", int(r["prior_batch"])))
    thr = {}
    for line in open(RUN + r"\xc.csv", encoding="utf8", errors="replace"):
        st = line.split(",", 1)[0]
        m1, m2 = re.search(r"threshold=([\d.]+)", line), re.search(r"parityThreshold=([\d.]+)", line)
        if m1 and m2:
            thr[st] = (float(m1.group(1)), float(m2.group(1)))
    base = collections.Counter()
    for (stp, _age), lst in probe.items():
        te = thr.get(stp, (None, None))[0]
        if te:
            for (_qf, _qd, se, sp, veto, _qb) in lst:
                base[band(se / te) if se < te else ">=1"] += 1
    pool = collections.Counter()
    for (stp, _age), lst in probe.items():
        te, tp = thr.get(stp, (None, None))
        if te:
            for (_qf, _qd, se, sp, veto, _qb) in lst:
                if se < te and sp >= tp and not veto:
                    for x in (0.9, 0.8, 0.7):
                        if se >= x * te:
                            pool[x] += 1
    conf = collections.Counter()
    rows = collections.Counter()
    c_ratio, c_df, d_ratio, e_info = collections.Counter(), collections.Counter(), collections.Counter(), collections.Counter()
    n = 0
    b_sub = collections.Counter()
    f_sub = collections.Counter()
    seen = set()
    for o, t, mark, snr, dtt, f in LB:
        k = (o, t)
        if G[k] <= 0 or D[k] > 0 or k in seen:
            continue
        i = order[o]
        if not any((i - j) in dtxt[t] for j in (2, 4, 6)):
            continue
        seen.add(k)
        n += 1
        TE, TP = thr.get(o, (None, None))
        if "<" in t:
            rows["(a) hashed"] += 1
            continue
        elig, anyrow = [], False
        for age in (2, 4, 6):
            for kind, pf, pdt in hrows.get((shift(o, age), t), []):
                anyrow = True
                if kind in (1, 2):
                    elig.append((age, pf, pdt, kind))
        if not anyrow:
            rows["(a) no harness row"] += 1
            continue
        if not elig:
            rows["(a) only chained (batch 3/4)"] += 1
            continue
        best = None
        for age, pf, pdt, pk in elig:
            for (qf, qd, se, sp, veto, qb) in probe.get((o, age), []):
                if qf == pf and qb == pk and abs(qd - pdt) <= 0.05 and (best is None or se > best[0]):
                    best = (se, sp, veto, pf)
        if best is None:
            rows["(b) in store, not tested"] += 1
            kinds = sorted({kd for kd, _pf, _pd in hrows.get((o, t), [])})
            b_sub["harness published the same text this cycle (kinds %s)" % (kinds,) if kinds else "no harness row for this text this cycle"] += 1
            continue
        se, sp, veto, pf = best
        if TE is None:
            rows["(?) no threshold for cycle"] += 1
            continue
        if se < TE:
            rows["(c) S_E* < T_E"] += 1
            c_ratio[band(se / TE)] += 1
            if sp >= TP and not veto:
                for x in (0.9, 0.8, 0.7):
                    if se >= x * TE:
                        conf[x] += 1
            c_df[dfband(f - pf)] += 1
        elif sp < TP:
            rows["(d) S_E* >= T_E, S_P < T_P"] += 1
            d_ratio[band(sp / TP)] += 1
        elif veto:
            rows["(e) vetoed (R14)"] += 1
        else:
            rows["(f) detected, not published"] += 1
            f_sub["harness has this text this cycle, kinds %s" % (sorted({kd for kd, _a, _b in hrows.get((o, t), [])}),)] += 1
    res = {"targets": n, "rows": dict(sorted(rows.items())), "c_SE_over_TE": dict(sorted(c_ratio.items())), "c_target_vs_prior_freq_gap_hz": dict(sorted(c_df.items())),
           "d_SP_over_TP": dict(sorted(d_ratio.items())), "b_split": dict(sorted(b_sub.items())), "f_split": dict(sorted(f_sub.items())), "baseline_all_tested_SE_over_TE": base, "if_T_E_lowered_to_x_times: templates newly passing E, P and the veto (pool)": {str(k): v for k, v in sorted(pool.items())}, "of_which_B_confirmed_targets_in_(c)": {str(k): v for k, v in sorted(conf.items())}}
    print(json.dumps(res, indent=1))
    json.dump(res, open(a.out, "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
