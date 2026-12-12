#!/usr/bin/env python3
"""CALL-CHECK (spec 2026-12-12-1535 section 1 with amendment 1a): are the rows with no trace in WSJT-X real, judged WITHOUT WSJT-X as the oracle? Night 20261205_2153.

  python -I call_check.py

POPULATIONS  U-SC   the rows only the START-CUT ON arm has that WSJT-X lacks (the spec's "net +162" is a difference of counts, not a set; this set is the added no-trace rows)
             U-XC   OFF arm, no trace, batches 3+4 (cross-cycle)          U-REST  OFF arm, no trace, batches 1+2
             K-REAL 2,000 OFF rows matched with WSJT-X (seed 20261219)
             K-FALSE the distinct CRC-valid words of GATE-SEP's noise positions that are no real signal of that cycle and that IsPlausibleMessage accepts (refused ones counted)
CALL FIELDS  CQ/QRZ/DE: the one call (a modifier skipped); a DXpedition text: its three calls; otherwise the first two tokens (a leading "TU;" skipped). "<...>" is not testable; "<CALL>" is CALL.
TESTS, over a row's testable fields
  T-SHAPE  every call parses with lean's grammar (Ft8Decoder.IsParsedCallsign, the night's grammar) and its base call has a region (CallsignRegionStore.TryGetRegion, the daemon's file)
  T-SEEN   every call appears in ANOTHER decode that night, any time, any frequency (same cycle and same text excluded)
  T-PAIR   two-call rows only: both calls together in another decode that night
  BOTH     T-SHAPE and T-SEEN, and T-PAIR where the row has two calls
THE POOL     WSJT-X's ALL.TXT plus our OFF arm's batches 1+2. Batches 3+4 are left OUT: a cross-cycle row is a copy of an earlier text, so a false seed would be "seen" through its own copy.
ESTIMATE     real share = (U - K-FALSE) / (K-REAL - K-FALSE) on the BOTH rate, overall and by one-call / two-call rows. U-XC gets no estimate (not discriminating by construction).
HK-037 / NFR-021: texts and calls stay in this process and in files under _qa-scratch; only counts are written to the summary.
"""
import collections
import ctypes as ct
import json
import os
import random
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B           # noqa: E402
import bit_profile_gatesep as G   # noqa: E402
import sm_lean_analyze as S       # noqa: E402
import start_cut_floor as C       # noqa: E402

AC = B.AC
OUT = r"D:\Projects\claude\_qa-scratch\call-check\calls"
TOOL = os.path.join(OUT, "bin", "Release", "net10.0", "Ft8.FitProbe.exe")
GRAMMAR = os.path.join(S.SC, "out", "night-callsign-grammar.json")
REGIONS_SRC = os.path.join(os.environ["APPDATA"], "OpenWSFZ", "callsign-regions.json")
SEED_K, N_KREAL = 20261219, 2000
DXPEDITION = "RR73;"


def fields(message):
    """(testable calls, number of call fields)."""
    t = message.split()
    if t and t[0] == "TU;":
        t = t[1:]
    if not t:
        return [], 0
    if t[0] in ("CQ", "QRZ", "DE"):
        rest = t[1:]
        if len(rest) >= 2 and (rest[0].isdigit() or (rest[0].isalpha() and len(rest[0]) <= 4)):
            rest = rest[1:]
        raw = rest[:1]
    elif len(t) >= 4 and t[1] == DXPEDITION:
        raw = [t[0], t[2], t[3]]
    else:
        raw = t[:2]
    calls = [x.strip("<>").upper() for x in raw if x != "<...>"]
    return calls, len(raw)


def kfalse():
    """(plausible texts, refused count, excluded-as-real count) from GATE-SEP's noise words."""
    d, gen = B.lib(), G.R.gen()
    unpack = G.unpacker()
    heard = collections.defaultdict(set)
    for path in (S.G + r"\wsjt-x\ALL.TXT", S.G + r"\owsfz\ALL.TXT"):
        for r in AC.parse_all_txt(path):
            for c in B.codewords(d, gen, r["message"])[0]:
                heard[r["ts"]].add(G.hexpay(c[:77]))
    recs = [json.loads(l) for l in open(G.WORDS)]
    pays = sorted({w[6] for r in recs for a in r["arms"].values() for w in a["words"]})     # the index order GATE-SEP's plausibility file used
    good = {pays[int(k)] for k, ok in (l.split() for l in open(os.path.join(B.OUT, "gatesep-plausible.tsv"))) if ok == "1"}
    seen, real = set(), set()
    for r in recs:
        if r["set"] != "NW":
            continue
        for a in r["arms"].values():
            for w in a["words"]:
                (real if w[6] in heard[r["stamp"]] else seen).add(w[6])
    seen -= real
    texts = [t for t in (unpack(h) for h in sorted(seen & good)) if t]
    return texts, len(seen - good), len(real)


def judge_calls(calls):
    """{call: (parsed, region)} from the C# tool (lean's own grammar and the daemon's region store)."""
    regions = os.path.join(OUT, "callsign-regions.copy.json")
    shutil.copyfile(REGIONS_SRC, regions)                                                  # a copy: the store may seed or rewrite its file
    fin, fout = os.path.join(OUT, "calls.txt"), os.path.join(OUT, "judged.tsv")
    with open(fin, "w", encoding="utf-8") as fh:
        fh.write("\n".join(calls) + "\n")
    print(subprocess.run([TOOL, fin, fout, GRAMMAR, regions], capture_output=True, text=True, check=True).stdout.strip())
    out = {}
    for line in open(fout, encoding="utf-8"):
        k, p, r = line.split()
        out[calls[int(k)]] = (p == "1", r == "1")
    return out


def main():
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    wsx_keys = [C.key(r) for r in wsx]
    off = C.read(os.path.join(C.RUNS, "OFF-rows.csv"))
    on = C.read(os.path.join(C.RUNS, "ON-rows.csv"))
    off_m, off_n = C.split(off, wsx_keys)
    _am, sc = C.split(C.only(on, off), wsx_keys)
    pops = {"K-REAL": random.Random(SEED_K).sample(off_m, N_KREAL),
            "U-SC": sc,
            "U-REST": [r for r in off_n if r["batch"] <= 2],
            "U-XC": [r for r in off_n if r["batch"] >= 3]}
    texts, refused, excluded_real = kfalse()
    pops["K-FALSE"] = [{"ts": "-", "message": t} for t in texts]

    pool = [(r["ts"], AC.normalize_hash_tokens(r["message"]), r["message"]) for r in wsx]
    pool += [(r["ts"], AC.normalize_hash_tokens(r["message"]), r["message"]) for r in off if r["batch"] <= 2]
    where = collections.defaultdict(set)
    for ts, norm, msg in pool:
        for c in fields(msg)[0]:
            where[c].add((ts, norm))

    every = sorted({c for v in pops.values() for r in v for c in fields(r["message"])[0]})
    j = judge_calls(every)

    res = {}
    for name, rows in pops.items():
        tot = collections.Counter()
        for r in rows:
            calls, nf = fields(r["message"])
            tot["rows"] += 1
            if not calls:
                tot["not testable (all hashed)"] += 1
                continue
            me = (r["ts"], AC.normalize_hash_tokens(r["message"]))
            shape = all(j[c][0] and j[c][1] for c in calls)
            seen = all(where.get(c, set()) - {me} for c in calls)
            two = nf == 2 and len(calls) == 2
            pair = bool(two and (where.get(calls[0], set()) & where.get(calls[1], set())) - {me})
            both = shape and bool(seen) and (pair if two else True)
            k = "two-call" if two else "one-call"
            tot["testable"] += 1
            tot["T-SHAPE"] += shape
            tot["T-SEEN"] += bool(seen)
            tot["testable " + k] += 1
            tot["BOTH " + k] += both
            tot["T-PAIR (two-call)"] += pair
            tot["BOTH"] += both
        rate = lambda a, b="testable": round(tot[a] / tot[b], 4) if tot[b] else None
        res[name] = {"rows": tot["rows"], "not_testable": tot["not testable (all hashed)"], "testable": tot["testable"], "T-SHAPE": rate("T-SHAPE"), "T-SEEN": rate("T-SEEN"),
                     "T-PAIR_of_two_call": rate("T-PAIR (two-call)", "testable two-call"), "BOTH": rate("BOTH"),
                     "one-call": {"n": tot["testable one-call"], "BOTH": rate("BOTH one-call", "testable one-call")},
                     "two-call": {"n": tot["testable two-call"], "BOTH": rate("BOTH two-call", "testable two-call")}}

    def share(u, path):
        g = lambda name: res[name]["BOTH"] if path is None else res[name][path]["BOTH"]
        return None if None in (g(u), g("K-REAL"), g("K-FALSE")) or g("K-REAL") == g("K-FALSE") else round((g(u) - g("K-FALSE")) / (g("K-REAL") - g("K-FALSE")), 3)

    for u in ("U-SC", "U-REST"):
        res[u]["estimated_real_share"] = {"overall": share(u, None), "one-call": share(u, "one-call"), "two-call": share(u, "two-call")}
    res["U-XC"]["estimated_real_share"] = "not discriminating by construction (spec 1a): a cross-cycle row copies an earlier text"
    out = {"populations": res, "K-FALSE_refused_by_IsPlausibleMessage": refused, "K-FALSE_excluded_as_a_real_signal": excluded_real, "distinct_calls_judged": len(every)}
    json.dump(out, open(os.path.join(OUT, "call-check-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
