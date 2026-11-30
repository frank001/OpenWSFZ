"""AP-PLAYBACK T_E sweep with the cross-cycle SHADOW null (Architect ASK 1, 2026-11-30). Offline; counts only (NFR-021).

For every tested template in probe.csv (kind live / shadow): detected at factor f  <=>  S_E* >= f * T_E  and  S_P >= T_P  and  not vetoed (as the stage applies them today).
New at f = detected at f and not detected at 1.0.  Live templates carry the prior's text (joined from the harness nc.tsv: same cycle - age, kind = prior batch, freq, dt within 0.05 s), so a new live
detection is B-confirmed when B decoded that text in that cycle (and 'not in A' when A did not). Shadow detections are false alarms by construction (opposite-parity priors).
TRAIN = the first 200 cycles, HELD-OUT = the last 200; the factor is picked on TRAIN: the lowest factor whose new shadow detections are <= 10 % of its new live ones.
New detections are also counted de-duplicated on (cycle, text) where the text is known (live only).

    python ap_te_sweep.py --nb-run <dir of the aps NB run> --nq-run <dir of the aps NQ run> --main-run <ap-playback main run dir> --a .. --b .. --d .. --out <json>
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

FACTORS = (1.0, 0.9, 0.8, 0.7, 0.6, 0.5)      # the pick is restricted to the first four (the Architect's); 0.6 and 0.5 are reported beyond it
FMT = "%y%m%d_%H%M%S"
TRAIN_FALSE_SHARE = 0.10


def shift(stamp: str, cycles: int) -> str:
    return (dt.datetime.strptime(stamp, FMT) - dt.timedelta(seconds=15 * cycles)).strftime(FMT)


def thresholds(run: str) -> dict:
    thr = {}
    for line in open(run + r"\xc.csv", encoding="utf8", errors="replace"):
        m1, m2 = re.search(r"threshold=([\d.]+)", line), re.search(r"parityThreshold=([\d.]+)", line)
        if m1 and m2:
            thr[line.split(",", 1)[0]] = (float(m1.group(1)), float(m2.group(1)))
    return thr


def load_probe(run: str) -> list:
    out = []
    for r in csv.DictReader(open(run + r"\probe.csv", encoding="utf8")):
        out.append((r["stamp"], r["kind"], float(r["s_e_star"]), float(r["s_p"]), int(r["prior_age_cycles"]), int(float(r["prior_freq_hz"])), float(r["prior_dt_s"]),
                    int(r["prior_batch"]), r["vetoed"] == "1"))
    return out


def harness_rows(run: str) -> dict:
    h = collections.defaultdict(list)
    for line in open(run + r"\nc.tsv", encoding="utf8"):
        t = line.rstrip("\n").split("\t")
        h[t[0]].append((int(t[1]), int(float(t[3])), float(t[4]), ac.normalize_hash_tokens(t[10].strip())))
    return h


def prior_text(h: dict, stamp: str, age: int, freq: int, dtv: float, batch: int):
    for kind, f, d, text in h.get(shift(stamp, age), []):
        if kind == batch and f == freq and abs(d - dtv) <= 0.05:
            return text
    return None


def analyse(run: str, thr: dict, cycles: list, bset=None, aset=None) -> dict:
    probe = load_probe(run)
    h = harness_rows(run)
    half = {c: ("TRAIN" if i < len(cycles) // 2 else "HELD-OUT") for i, c in enumerate(cycles)}
    res: dict = {}
    for part in ("TRAIN", "HELD-OUT", "ALL"):
        res[part] = {"cycles": sum(1 for c in cycles if part == "ALL" or half[c] == part),
                     "templates": {"live": 0, "shadow": 0}, "detected_at_1.0": {"live": 0, "shadow": 0}}
        for f in FACTORS[1:]:
            res[part]["x%.1f" % f] = {"new_live": 0, "new_shadow": 0, "new_live_dedup_cycle_text": 0, "new_live_text_known": 0, "new_B_confirmed": 0, "new_B_confirmed_not_in_A": 0}
    seen = collections.defaultdict(set)
    for (stamp, kind, se, sp, age, pf, pdt, pb, veto) in probe:
        if stamp not in half or stamp not in thr:
            continue
        te, tp = thr[stamp]
        parts = ("ALL", half[stamp])
        text = prior_text(h, stamp, age, pf, pdt, pb) if kind == "live" else None
        for part in parts:
            res[part]["templates"][kind] += 1
        det1 = se >= te and sp >= tp and not veto
        if det1:
            for part in parts:
                res[part]["detected_at_1.0"][kind] += 1
            continue
        for f in FACTORS[1:]:
            if se >= f * te and sp >= tp and not veto:
                for part in parts:
                    c = res[part]["x%.1f" % f]
                    c["new_" + kind] += 1
                    if kind == "live" and text is not None:
                        c["new_live_text_known"] += 1
                        if (stamp, text) not in seen[(part, f)]:
                            seen[(part, f)].add((stamp, text))
                            c["new_live_dedup_cycle_text"] += 1
                            if bset is not None and (stamp, text) in bset:
                                c["new_B_confirmed"] += 1
                                if aset is not None and (stamp, text) not in aset:
                                    c["new_B_confirmed_not_in_A"] += 1
    return res


def main() -> None:
    ap = argparse.ArgumentParser()
    for k in ("nb-run", "nq-run", "main-run", "a", "b", "d", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args()
    _w, plays = load_playlog(a.main_run)
    s2o = {p["slot_stamp"]: p["wav"] for p in plays}
    cyc_nb = [p["wav"] for p in plays]
    LA, LB = lines(a.a, s2o), lines(a.b, s2o)
    aset = {(o, t) for o, t, *_ in LA}
    bset = {(o, t) for o, t, *_ in LB}
    res = {"NB": analyse(a.nb_run, thresholds(a.nb_run), cyc_nb, bset, aset)}
    thr_q = thresholds(a.nq_run)
    cyc_nq = sorted(thr_q)
    res["NQ"] = analyse(a.nq_run, thr_q, cyc_nq)
    # TRAIN pick on NB
    pick = 1.0
    for f in FACTORS[1:4]:
        c = res["NB"]["TRAIN"]["x%.1f" % f]
        if c["new_live"] > 0 and c["new_shadow"] <= TRAIN_FALSE_SHARE * c["new_live"]:
            pick = f
    res["TRAIN_pick_factor"] = pick
    res["HELD_OUT_at_pick"] = None if pick == 1.0 else res["NB"]["HELD-OUT"]["x%.1f" % pick]
    print(json.dumps(res, indent=1))
    json.dump(res, open(a.out, "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
