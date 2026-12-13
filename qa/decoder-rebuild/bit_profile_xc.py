#!/usr/bin/env python3
"""XC-REACH (Part 2 of qa/rr-study/2026-12-12-1031-architect-to-qa-spec-bit-profile-xc-reach.md, with 3a/k3): why the cross-cycle prior missed an exact repeat.

  python -I bit_profile_xc.py

Inputs: the live ALL.TXT pair of night 20261205_2153 and the replay written by bit_profile_xc_replay.Program.cs (rows, XC probe records, XC log counts).
HK-037 / NFR-021: message text is compared and never printed or written. Output = counts.

The prior's rules at b9ac3af1 (each constant asserted here is the code's):
  feed      messages PUBLISHED in lean batches 1 and 2 only, never XC's own batch (Ft8Decoder.cs MapLean, "xcBatch > 0"; CrossCyclePriorStore.cs)
  ages      2, 4, 6 cycles = 30, 60, 90 s, nearest first, one template per text, no cap (CrossCyclePriorStore.LiveAges, Candidates)
  excluded  already published this cycle; "<...>" text; encoder refusal (CrossCycleTemplateStage.BuildTemplates)
  window    prior freq +- 3.0 Hz, prior dt - 0.6 (WSJT-X convention) +- 0.12 s (CrossCycleTemplateDetector FreqHalfWindowHz, DtHalfWindowS; PublishedMinusWsjtxDtS)
  accept    S* >= 2.1532 and S_P >= 2.2220253019230114 and no different decode within 3.125 Hz / 0.2 s (Ft8Decoder.cs thresholds; CrossCycleTemplateStage.IsVetoed)
  budget    no template starts after 13 s less the publish reserve; no residual = stage skipped
"""
import collections
import csv
import datetime as D
import json
import os

import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sm_lean_analyze as S  # noqa: E402

AC = S.AC
OUT = r"D:\Projects\claude\_qa-scratch\bit-profile"
AGES = (2, 4, 6)
FREQ_HALF_HZ, DT_HALF_S, DT_CONV_S = 3.0, 0.12, 0.6
T_E, T_P = 2.1532, 2.2220253019230114
EDGE = 1e-9


def shift(ts, seconds):
    return (D.datetime.strptime(ts, "%y%m%d_%H%M%S") - D.timedelta(seconds=seconds)).strftime("%y%m%d_%H%M%S")


def read_rows(path):
    rows = []
    with open(path, encoding="utf-8", errors="replace") as fh:       # read by code only (HK-037)
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) < 6 or c[0] == "stamp":
                continue
            rows.append({"ts": c[0], "freq": float(c[1]), "dt": float(c[2]), "batch": int(c[4]), "message": c[5]})
    return rows


def snr_bin(s):
    return "<=-15" if s <= -15 else "-15..-10" if s <= -10 else "-10..-5" if s <= -5 else "-5..0" if s <= 0 else "0..5" if s <= 5 else ">5"


def pct(v, p):
    v = sorted(v)
    return round(v[int(p * (len(v) - 1))], 3) if v else None


def main():
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    live = AC.parse_all_txt(S.G + r"\owsfz\ALL.TXT")
    ann = S.classify(wsx, live)
    live_keys = {S.key(r) for r in live}
    rep = read_rows(os.path.join(OUT, "xc-rows.csv"))
    rep_by = collections.defaultdict(list)
    for r in rep:
        rep_by[(r["ts"], AC.normalize_hash_tokens(r["message"]))].append(r)
    xc = collections.defaultdict(list)
    with open(os.path.join(OUT, "xc-xc.tsv"), newline="") as fh:
        for r in csv.DictReader(fh, delimiter="\t"):
            if r["kind"] == "0":
                xc[r["stamp"]].append(r)
    with open(os.path.join(OUT, "xc-xcline.csv"), newline="") as fh:
        line = {r["stamp"]: r for r in csv.DictReader(fh)}

    # the replay against live (the same check as 12-06's V1)
    lv = collections.Counter(S.key(r) for r in live)
    rp = collections.Counter(S.key(r) for r in rep)
    same = sum(min(c, rp[k]) for k, c in lv.items())
    against_rows = None
    if os.path.exists(S.OWS_ROWS):
        old = collections.Counter(S.key(r) for r in S.read_tsv(S.OWS_ROWS))
        against_rows = {"r_ows_rows": sum(old.values()), "replay_rows": sum(rp.values()), "identical": sum(min(c, rp[k]) for k, c in old.items())}

    pop = []
    for a in ann:
        if a["matched"]:
            continue
        r = wsx[a["i"]]
        msg = a["key"][1]
        ages = [n for n in AGES if (shift(r["ts"], 15 * n), msg) in live_keys]
        if ages:
            pop.append((r, msg, ages[0]))

    res = []
    for r, msg, live_age in pop:
        row = {"snr": snr_bin(r["snr"]), "gap": 15 * live_age}
        res.append(row)
        if (r["ts"], msg) in rep_by:
            row["class"] = "replay-decoded-it"
            continue
        prior = age = None
        xc_only = False
        for n in AGES:
            found = rep_by.get((shift(r["ts"], 15 * n), msg), [])
            fed = [x for x in found if x["batch"] in (1, 2)]
            if fed:
                prior, age = fed[0], n
                break
            xc_only = xc_only or bool(found)
        if "<" in r["message"]:
            row["class"], row["why"] = "X1", "hashed"
            continue
        if prior is None:
            row["class"], row["why"] = ("X1", "published earlier by XC only") if xc_only else ("no-prior-in-replay", None)
            continue
        df = abs(r["freq_hz"] - prior["freq"])
        ddt = abs(r["dt"] - (prior["dt"] - DT_CONV_S))
        row["df"], row["ddt"], row["age"] = df, ddt, age
        if df > FREQ_HALF_HZ + EDGE or ddt > DT_HALF_S + EDGE:
            row["class"] = "X2"
            row["why"] = "freq" if ddt <= DT_HALF_S + EDGE else "dt" if df <= FREQ_HALF_HZ + EDGE else "both"
            continue
        recs = [x for x in xc.get(r["ts"], []) if int(x["age"]) == age and abs(float(x["priorFreq"]) - prior["freq"]) < 0.01
                and abs(float(x["priorDt"]) - prior["dt"]) <= 0.051 and int(x["priorBatch"]) == prior["batch"]]
        ln = line.get(r["ts"])
        if not recs:
            if ln is None or ln["outcome"] != "ran" or int(ln["abandoned"] or 0) > 0:
                row["class"], row["why"] = "X3", "no stats line" if ln is None else ln["outcome"] if ln["outcome"] != "ran" else "abandoned"
            else:
                row["class"], row["why"] = "X6", "no probe record"
            continue
        passed = [x for x in recs if float(x["sstar"]) >= T_E and float(x["sp"]) >= T_P]
        if not passed:
            x = recs[0]
            row["class"], row["why"] = "X4", "S* below T_E" if float(x["sstar"]) < T_E else "S_P below T_P"
            continue
        row["class"], row["why"] = "X5", "vetoed" if all(x["vetoed"] == "1" for x in passed) else "detected, not published"

    n = len(res)
    out = {"wsx_rows": len(wsx), "population": n, "population_pp_of_wsx": round(100 * n / len(wsx), 3),
           "population_by_gap_s": dict(collections.Counter(x["gap"] for x in res)),
           "replay_vs_live": {"live_rows": sum(lv.values()), "reproduced": same}, "replay_vs_R_OWS": against_rows,
           "classes": dict(collections.Counter(x["class"] for x in res)),
           "classes_why": {c: dict(collections.Counter(str(x.get("why")) for x in res if x["class"] == c)) for c in sorted({x["class"] for x in res})},
           "by_gap_s": {g: dict(collections.Counter(x["class"] for x in res if x["gap"] == g)) for g in (30, 60, 90)},
           "by_snr": {b: dict(collections.Counter(x["class"] for x in res if x["snr"] == b)) for b in sorted({x["snr"] for x in res})},
           "drift": {c: {"n": len(v), "df_median": pct([x["df"] for x in v], .5), "df_p90": pct([x["df"] for x in v], .9),
                         "ddt_median": pct([x["ddt"] for x in v], .5), "ddt_p90": pct([x["ddt"] for x in v], .9)}
                     for c in sorted({x["class"] for x in res}) for v in [[x for x in res if x["class"] == c and "df" in x]] if v}}
    json.dump(out, open(os.path.join(OUT, "xc-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
