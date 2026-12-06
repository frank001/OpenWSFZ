#!/usr/bin/env python3
"""STRONG-MISS (lean) part B, second level (Architect spec 2026-12-06-1256 section 2.5): where do the B-DECODER rows die inside the lean decoder?

  python -I sm_lean_probe.py

Input: runs\\P-OWS-probe.tsv (numbers only: the lean probe rows of a replay of the night on our capture, whole night in order, by the harness in sm_lean_tools\\SmReplay.Program.cs built over a
SCRATCH copy of main 370129c8 whose only change is `Probe: true` on the lean request and a sink; never committed), targets.tsv (the 2,314 B-DECODER rows: index, cycle, frequency, SNR, group).
HK-037 / NFR-021: the WSJT-X text is read only to take each row's DT and the neighbour list; nothing textual is printed or written. Output = counts.

Definitions (spec 2.5, no bars, diagnostic): a candidate is "near" a target when |df| <= 6.25 Hz and |dt_probe - (DT_wsjtx + OFFSET)| <= 0.16 s; OFFSET is the median of probe time minus WSJT-X DT over the rows lean
PUBLISHED (probe outcomes A_OK, B_OK, CQ_OK, QSO_OK) that match a WSJT-X row within 3.2 Hz (the decoder's time convention differs from WSJT-X's by a constant; its spread is printed).
Classes, first match wins:  PUBLISHED-NEAR (a different decode published there)  >  UNPACK (CRC-valid, FTZ_PG_UNPACK)  >  GATED (CRC-valid, unpacked, dropped by a gate; the gate named) / DUP (the DR-3 rule)
 >  TRIED-FAILED (tier A / B / CQ-AP ran or was budgeted and gave no CRC-valid payload)  >  NOT-KEPT (a residual candidate outside every patch)  >  LOW-ONLY (only a floor-0 row)  >  NO-CAND.
Crowded G3/G4: the nearest >= 15 dB stronger WSJT-X neighbour (as in the B classes): was a SUB row (fit and subtraction) near it, in which round, and how deep (supp_db); lean published at its position or not.
"""
import collections
import csv
import json
import statistics
import sys

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import sm_lean_analyze as S  # noqa: E402

AC = S.AC
SC = S.SC
TOL_HZ, TOL_S, CAL_HZ = 6.25, 0.16, 3.2
K_SUB, K_CAND, K_LOW = 1, 2, 3
PUBLISHED = {1, 5, 8, 16}                      # A_OK, B_OK, CQ_OK, QSO_OK
DUP, GATE, NOT_KEPT = 10, 11, {12, 13}
FAILED = {2, 3, 4, 6, 7, 9, 14, 15, 17}        # A_BP, A_CRC, B_NE, B_BP, B_CRC, CQ_FAIL, B_SKIP, B_NOC3, QSO_FAIL
GATE_NAME = {1: "UNPACK", 2: "T1-F1B", 3: "RESIDUAL-F1B", 4: "CAPACITY"}
SUPP_GOOD_DB = 10.0                            # descriptive split only (no bar): footprint power reduced by at least this much


def load_probe():
    by = collections.defaultdict(list)
    with open(SC + r"\runs\P-OWS-probe.tsv", newline="") as fh:
        for r in csv.DictReader(fh, delimiter="\t"):
            by[r["stamp"]].append((int(r["kind"]), int(r["round"]), float(r["freq"]), float(r["time"]), float(r["suppdb"]), int(r["kept"]), int(r["outcome"]), int(r["gate"])))
    return by


def main():
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    live = AC.parse_all_txt(S.G + r"\owsfz\ALL.TXT")
    ann = S.classify(wsx, live)
    probe = load_probe()
    # V: the probe run publishes what the plain replay published (the probe flag must not change decoding)
    plain = collections.Counter(S.key(r) for r in S.read_tsv(S.OWS_ROWS))
    pr = collections.Counter(S.key(r) for r in S.read_tsv(SC + r"\runs\P-OWS-rows.csv"))
    same = sum(min(c, pr[k]) for k, c in plain.items())
    print(json.dumps({"probe_run_vs_plain_replay": {"plain_rows": sum(plain.values()), "probe_rows": sum(pr.values()), "identical": same,
                                                     "frac": round(same / sum(plain.values()), 5)}}))
    # time offset calibration
    off = []
    for a in ann:
        r = wsx[a["i"]]
        if not a["matched"]:
            continue
        for k, rd, f, t, sd, kept, oc, g in probe.get(r["ts"], []):
            if k == K_CAND and oc in PUBLISHED and abs(f - r["freq_hz"]) <= CAL_HZ:
                off.append(t - r["dt"])
                break
    OFFSET = statistics.median(off)
    spread = statistics.quantiles(off, n=20)
    cal = {"n": len(off), "median_s": round(OFFSET, 3), "p5_s": round(spread[0], 3), "p95_s": round(spread[-1], 3)}
    print(json.dumps({"time_offset_calibration": cal}))
    tg = []
    for l in list(open(SC + r"\targets.tsv"))[1:]:
        i, st, fr, sn, gp = l.rstrip("\n").split("\t")
        tg.append((int(i), st, float(fr), float(sn), gp))
    byts = collections.defaultdict(list)
    for i, r in enumerate(wsx):
        byts[r["ts"]].append(i)

    def near(rows, f, dt, kinds):
        return [x for x in rows if x[0] in kinds and abs(x[2] - f) <= TOL_HZ and abs(x[3] - (dt + OFFSET)) <= TOL_S]

    cls_by_grp = collections.defaultdict(collections.Counter)
    gate_by_grp = collections.defaultdict(collections.Counter)
    round_failed = collections.Counter()
    snr_band = collections.defaultdict(collections.Counter)
    cls = {}
    for i, st, fr, sn, gp in tg:
        rows = probe.get(st, [])
        dt = wsx[i]["dt"]
        c = near(rows, fr, dt, {K_CAND})
        if any(x[6] in PUBLISHED for x in c):
            k = "PUBLISHED-NEAR"
        elif any(x[6] == GATE and x[7] == 1 for x in c):
            k = "UNPACK"
        elif any(x[6] == GATE for x in c):
            k = "GATED"
            gate_by_grp[gp][GATE_NAME.get(next(x[7] for x in c if x[6] == GATE), "other")] += 1
        elif any(x[6] == DUP for x in c):
            k = "DUP"
        elif any(x[6] in FAILED for x in c):
            k = "TRIED-FAILED"
            round_failed[min(x[1] for x in c if x[6] in FAILED)] += 1
        elif any(x[6] in NOT_KEPT for x in c):
            k = "NOT-KEPT"
        elif near(rows, fr, dt, {K_LOW}):
            k = "LOW-ONLY"
        else:
            k = "NO-CAND"
        cls[i] = k
        cls_by_grp[gp][k] += 1
        band = "> 0 dB" if sn > 0 else "-10..0 dB"
        snr_band[band][k] += 1
    tot = collections.Counter()
    for g in cls_by_grp.values():
        tot.update(g)
    out = {"targets": len(tg), "classes_all": dict(tot), "classes_by_group": {g: dict(c) | {"n": sum(c.values())} for g, c in sorted(cls_by_grp.items())},
           "gated_by_gate": {g: dict(c) for g, c in gate_by_grp.items()}, "tried_failed_first_round": dict(round_failed), "classes_by_snr": {b: dict(c) for b, c in snr_band.items()}}
    # crowded neighbours: fitted and subtracted?
    nb = {}
    for g in ("G3", "G4"):
        n = with_sub = published_near = 0
        rounds, supp = collections.Counter(), []
        for i, st, fr, sn, gp in tg:
            if gp != g:
                continue
            r = wsx[i]
            best = None
            for j in byts[st]:
                if j != i and wsx[j]["snr"] >= r["snr"] + S.NEIGHBOUR_DB:
                    d = abs(wsx[j]["freq_hz"] - r["freq_hz"])
                    if best is None or d < best[0]:
                        best = (d, j)
            j = best[1]
            nr = wsx[j]
            rows = probe.get(st, [])
            n += 1
            if near(rows, nr["freq_hz"], nr["dt"], {K_CAND}) and any(x[6] in PUBLISHED for x in near(rows, nr["freq_hz"], nr["dt"], {K_CAND})):
                published_near += 1
            subs = near(rows, nr["freq_hz"], nr["dt"], {K_SUB})
            if subs:
                with_sub += 1
                s0 = min(subs, key=lambda x: x[1])
                rounds[s0[1]] += 1
                if s0[4] > -900:
                    supp.append(s0[4])
        nb[g] = {"B-DECODER_rows": n, "neighbour_published_by_lean": published_near, "neighbour_has_SUB_row": with_sub, "first_SUB_round": dict(rounds),
                 "supp_db_median": round(statistics.median(supp), 1) if supp else None,
                 "supp_db_below_%d" % SUPP_GOOD_DB: sum(1 for x in supp if x < SUPP_GOOD_DB), "supp_db_known": len(supp)}
    out["crowded_neighbours"] = nb
    json.dump(out, open(SC + r"\out\b_probe.json", "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
