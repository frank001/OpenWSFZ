#!/usr/bin/env python3
"""BIT-METRICS counting (spec section 5 with 5a). Reads the scratch records of bm_study.py run; writes counts only (report_counts.json).

  python bm_report.py

Definitions
  right      CRC-valid, unpacks, and equals a WSJT-X message of the cycle within +-10 Hz (hashed calls normalised).
  NEW        the message is not in our published set of the cycle: our live ALL.TXT union the probe call's results (K1).
             NEW counts are unique (cycle, message); RAW counts are positions.
  stages     crc = CRC-valid and unpacks; gate = and F1b <= T1; pub = and lean's IsPlausibleMessage (no grammar store).
  block      at each position the first set of MX, PJ3, PJ2, PN1 with a CRC-valid output (as the walk would), then the same stages.
  CALL-CHECK for NEW rows that are not right: every call shape+region, seen in another decode of the night (WSJT-X or ours), two-call rows also the pair.
HK-037: texts stay in this process and in files under _qa-scratch.
"""
from __future__ import annotations

import collections
import json
import os
import random
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_study as S  # noqa: E402

sys.path.insert(0, os.path.join(S.REPO, "qa", "decoder-rebuild"))
import call_check as CC  # noqa: E402

OUT, ORDER = S.OUT, S.BM.ORDER
FILTER_SRC = r"D:\Projects\claude\_qa-scratch\strong-miss-lean\filtercheck\bin\Release\net10.0"
PUBLISH = os.path.dirname(S.SHIPPED)
SNR_BINS = ((-99, -18, "<-18"), (-18, -15, "-18..-16"), (-15, -12, "-15..-13"), (-12, -6, "-12..-7"), (-6, 99, ">=-6"))
STAGES = ("crc", "gate", "pub")


def plausible(texts):
    """{text: bool} from the shipped OpenWSFZ.Ft8.dll's IsPlausibleMessage (reflection; FilterCheck.exe beside the published assemblies, nothing built)."""
    d = os.path.join(OUT, "filtercheck")
    os.makedirs(d, exist_ok=True)
    for f in os.listdir(FILTER_SRC):
        shutil.copy2(os.path.join(FILTER_SRC, f), os.path.join(d, f))
    used = []
    for f in ("OpenWSFZ.Ft8.dll", "OpenWSFZ.Abstractions.dll"):
        src = os.path.join(PUBLISH, f)
        if os.path.exists(src):                       # a single-file publish has no loose assembly: then the build output beside it
            shutil.copy2(src, os.path.join(d, f))
        else:
            src = os.path.join(PUBLISH, "..", f)
            shutil.copy2(src, os.path.join(d, f))
        used.append((f, S.sha(os.path.join(d, f))))
    fin, fout = os.path.join(d, "in.tsv"), os.path.join(d, "out.tsv")
    with open(fin, "w", encoding="utf-8") as fh:
        fh.writelines(f"{i}\t{t}\n" for i, t in enumerate(texts))
    subprocess.run([os.path.join(d, "FilterCheck.exe"), fin, fout], check=True, capture_output=True)
    ok = dict(line.split() for line in open(fout, encoding="utf-8"))
    return {t: ok[str(i)] == "1" for i, t in enumerate(texts)}, used


def judge_calls(calls):
    CC.OUT = os.path.join(OUT, "calls")
    os.makedirs(CC.OUT, exist_ok=True)
    CC.GRAMMAR = os.path.join(CC.OUT, "callsign-grammar.copy.json")
    shutil.copyfile(os.path.join(os.environ["APPDATA"], "OpenWSFZ", "callsign-grammar.json"), CC.GRAMMAR)
    return CC.judge_calls(calls)


def snr_bin(x):
    return next(name for lo, hi, name in SNR_BINS if lo <= x < hi)


def main():
    info = json.load(open(os.path.join(OUT, "run_info.json")))
    night = S.read_night()
    probe = {}
    for line in open(os.path.join(OUT, "probe.jsonl"), encoding="utf-8"):
        r = json.loads(line)
        probe[r["stamp"]] = r
    ours, osd = {}, {}
    for stamp, p in probe.items():
        ours[stamp] = {S.norm(r["message"]) for r in night["ow"].get(stamp, [])} | {S.norm(r["m"]) for r in p["results"]}
        osd[stamp] = {S.norm(r["m"]) for r in p["results"] if r["tier"] == S.TIER_OSD}
    recs = [json.loads(l) for l in open(os.path.join(OUT, "attempts.jsonl"), encoding="utf-8")]
    ok, filter_used = plausible(sorted({r["m"] for r in recs if r["m"] is not None}))

    for r in recs:
        m = r["m"]
        r["unp"] = m is not None
        r["gate"] = r["f1b"] <= S.T1_DB
        r["ok"] = bool(m is not None and ok[m])
        r["n"] = S.norm(m) if m is not None else None
        r["ws"] = None
        if m is not None:
            for w in night["ws"].get(r["stamp"], []):
                if abs(w["freq_hz"] - r["f"]) <= 10 and S.norm(w["message"]) == r["n"]:
                    r["ws"] = w["snr"]
                    break
        r["new"] = m is not None and r["n"] not in ours[r["stamp"]]

    by_pos = collections.defaultdict(dict)
    for r in recs:
        by_pos[(r["pop"], r["stamp"], r["cf"], r["ct"])][r["set"]] = r
    block = [next(d[n] for n in ORDER if n in d) for d in by_pos.values()]

    def at(r, stage):
        return r["unp"] and (stage == "crc" or (r["gate"] and (stage == "gate" or r["ok"])))

    def table(rows):
        out = {"crc_valid_outputs": len(rows), "unpack_refused": sum(not r["unp"] for r in rows)}
        for st in STAGES:
            sel = [r for r in rows if at(r, st)]
            right = [r for r in sel if r["ws"] is not None]
            new_right = {(r["stamp"], r["n"]): r for r in right if r["new"]}
            new_other = {(r["stamp"], r["n"]) for r in sel if r["ws"] is None and r["new"]}
            out[st] = {"raw_positions": len(sel), "raw_right": len(right), "raw_right_already_published": sum(not r["new"] for r in right),
                       "raw_right_published_by_OSD": sum(r["n"] in osd[r["stamp"]] for r in right),
                       "NEW_right": len(new_right), "NEW_not_wsjtx": len(new_other),
                       "NEW_right_by_wsjtx_snr": {b: sum(snr_bin(r["ws"]) == b for r in new_right.values()) for _l, _h, b in SNR_BINS}}
        return out

    res = {"info": info, "filter_assemblies_sha256": filter_used, "pops": {}}
    for pop in ("P-OWS", "P-W", "NW"):
        res["pops"][pop] = {"positions": info["positions"][pop], **{n: table([r for r in recs if r["pop"] == pop and r["set"] == n]) for n in ORDER},
                            "BLOCK": table([r for r in block if r["pop"] == pop])}

    # ---- CALL-CHECK on the NEW non-WSJT-X rows (and a K-REAL context sample)
    where = collections.defaultdict(set)
    pool_rows = [(ts, r["message"]) for side in ("ws", "ow") for ts, rs in night[side].items() for r in rs]
    for ts, msg in pool_rows:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, S.norm(msg)))
    matched = []
    for ts, rs in sorted(night["ow"].items()):
        wk = {S.norm(w["message"]) for w in night["ws"].get(ts, [])}
        matched += [(ts, r["message"]) for r in rs if S.norm(r["message"]) in wk]
    kreal = random.Random(S.SEED_CYCLES).sample(matched, 2000)

    def cands(pop, rows):
        return {(r["stamp"], r["n"]): r["m"] for r in rows if r["pop"] == pop and r["ws"] is None and r["new"] and at(r, "crc")}

    groups = {}
    for pop in ("P-OWS", "P-W"):
        for name, rows in [(n, [r for r in recs if r["set"] == n]) for n in ORDER] + [("BLOCK", block)]:
            for st in STAGES:
                groups[f"{pop} {name} {st}"] = [(k[0], m) for k, m in cands(pop, [r for r in rows if at(r, st)]).items()]
    groups["K-REAL"] = kreal
    judged = judge_calls(sorted({c for g in groups.values() for _t, m in g for c in CC.fields(m)[0]}))

    def check(rows):
        tot = collections.Counter()
        for ts, msg in rows:
            calls, nf = CC.fields(msg)
            tot["rows"] += 1
            if not calls:
                tot["not_testable"] += 1
                continue
            me = (ts, S.norm(msg))
            shape = all(judged[c][0] and judged[c][1] for c in calls)
            seen = all(where.get(c, set()) - {me} for c in calls)
            pair = nf != 2 or len(calls) != 2 or bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {me})
            tot["pass" if shape and seen and pair else "fail"] += 1
        return {k: tot[k] for k in ("rows", "pass", "fail", "not_testable")}

    res["call_check"] = {k: check(v) for k, v in groups.items()}

    live = [(st, S.norm(r["message"])) for st in probe for r in night["ow"].get(st, [])]
    again = {st: {S.norm(r["m"]) for r in p["results"]} for st, p in probe.items()}
    res["probe_vs_live"] = {"live_rows": len(live), "also_published_by_probe_call": sum(m in again[st] for st, m in live),
                            "probe_rows": sum(len(p["results"]) for p in probe.values())}
    n_att = info["positions"]["P-OWS"]
    nw = res["pops"]["NW"]
    res["live_scale"] = {"cycles_run": info["cycles"], "cycles_in_night": info["cycles_in_night"], "p_ows_positions_per_cycle": round(n_att / info["cycles"], 2),
                         "attempts_per_night": round(n_att / info["cycles"] * info["cycles_in_night"]),
                         "noise_3_over_n": 3 / info["positions"]["NW"] if info["positions"]["NW"] else None,
                         "noise_block": {st: nw["BLOCK"][st]["raw_positions"] for st in STAGES}}
    json.dump(res, open(os.path.join(OUT, "report_counts.json"), "w"), indent=1)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
