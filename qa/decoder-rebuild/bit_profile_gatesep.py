#!/usr/bin/env python3
"""GATE-SEP (#347), ruling 2026-12-12-1235 section 2: can OSD's true words be told from its false ones?

  python -I bit_profile_gatesep.py collect [--workers N]     # every CRC-valid word of every attempt, with features
  python -I bit_profile_gatesep.py report                    # unpack, lean's publish filter, cuts, live scale

Arms: amp metric + desk OSD2, and dB metric + desk OSD1; both b2 over the 25 points, attempt order as STRONG-RESCUE (spec 5a). Rows: G5 (724), CW (463), NW-LARGE (20,000).
BP runs first at every attempt; OSD only when BP gives no CRC-valid word.
Features per OSD word: soft = sum of |LLR| over NON-ERASED bits where the word disagrees with the hard decision, over the total |LLR|; nhard over non-erased bits; OSD order (flips within the most
reliable basis). No nhard or corr gate is applied at collection.
lean's publish filter (b9ac3af1): Ft8Decoder.MapLeanRow drops a row only by the per-cycle text de-duplication and IsPlausibleMessage(msg, grammarStore) (Ft8Decoder.cs:852, defined :1255);
the region lookup (:858 on) labels the row and drops nothing. The filter is called on the text of the same vendored unpacker (desk_unpack.c), with the night's callsign grammar.
Cuts: on soft alone, at the value that keeps 50 / 75 / 90 % of the OSD-extra true words (G5 rows that BP b2 25 does not get and an OSD word does; each row's cut value is its smallest soft
among true words). BP words are never cut by soft.
HK-037 / NFR-021: payloads and texts are message content; they stay in files under _qa-scratch and in memory. Printed output is numbers only.
"""
import argparse
import collections
import ctypes as ct
import json
import os
import subprocess
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B           # noqa: E402
import bit_profile_rescue as R    # noqa: E402

ARMS = (("amp", 2), ("dB", 1))
POINTS = R.POINTS[:25]
WORDS = os.path.join(B.OUT, "gatesep-words.jsonl")
UNPACK_DLL = os.path.join(B.OUT, "unpack", "desk_unpack.dll")
FILTER_EXE = os.path.join(B.OUT, "filter", "bin", "Release", "net10.0", "FilterCheck.exe")
GRAMMAR = os.path.join(B.S.SC, "out", "night-callsign-grammar.json")
LIVE = {"round 0 strong-only": 62510, "all rounds strong-only": 115993}        # STRONG-RESCUE section 4
KEEP = (0.50, 0.75, 0.90)


def hexpay(bits):
    return "%020x" % int("".join(map(str, bits + [0, 0, 0])), 2)


def work(item):
    stamp, rows = item
    d = B.lib()
    wf = B.waterfall(B.read_wav(stamp))
    out = []
    for row in rows:
        truth = {tuple(c[:77]) for c in row["cws"]} if row["set"] != "NW" else set()
        rec = {"i": row["i"], "set": row["set"], "stamp": stamp, "arms": {}}
        for metric, order in ARMS:
            words, n_att = [], 0
            for df, dt in POINTS:
                base = R.extract(wf, metric == "amp", row["f"] + df * B.STEP_HZ, row["t"] + dt * B.STEP_S)
                if base is None:
                    continue
                for start in R.STARTS:
                    x = base
                    if start:
                        x = base.copy()
                        x[:3 * start] = 0.0
                    if not np.any(x != x[0]):
                        continue
                    n_att += 1
                    got = R.bp(d, x)
                    if got is not None and any(got):
                        words.append([n_att, 0, int(tuple(got) in truth), 0.0, 0, 0, hexpay(got)])
                        continue
                    cw = R.osd().decode(x)[order - 1]
                    if cw is None:
                        continue
                    c = cw.astype(bool)
                    hard = x >= 0
                    wrong = (hard != c) & (x != 0)
                    mag = np.abs(x)
                    piv = R.osd().piv
                    bits = [int(v) for v in cw[:77]]
                    words.append([n_att, order, int(tuple(bits) in truth), float(mag[wrong].sum() / mag.sum()), int(wrong.sum()),
                                  int(((x > 0)[piv] != c[piv]).sum()), hexpay(bits)])
            rec["arms"][metric] = {"attempts": n_att, "words": words}
        out.append(rec)
    return out


def collect(workers):
    rows, info = B.load_population()
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    _heard, freqs = R.heard_by_cycle()
    todo = [r for r in rows if r["set"] == "CW" or (r["set"] == "TW" and saved[r["i"]]["group"] == "G5")] + R.nw_large(freqs, info)
    by = collections.defaultdict(list)
    for r in todo:
        by[r["stamp"]].append({k: r[k] for k in ("i", "set", "f", "t", "cws")})
    print("rows %d cycles %d" % (len(todo), len(by)), flush=True)
    with ProcessPoolExecutor(max_workers=workers) as ex, open(WORDS, "w") as fh:
        for n, part in enumerate(ex.map(work, sorted(by.items()), chunksize=1)):
            for rec in part:
                fh.write(json.dumps(rec) + "\n")
            if n % 200 == 0:
                print("cycles %d/%d" % (n, len(by)), flush=True)
    print("done; DLL %s" % B.sha256(B.DLL)[:8])


def unpacker():
    d = ct.CDLL(UNPACK_DLL)
    d.desk_unpack.argtypes = [ct.c_char_p, ct.c_char_p, ct.c_int]

    def unpack(hx):
        out = ct.create_string_buffer(128)
        n = d.desk_unpack(bytes.fromhex(hx), out, 128)
        return None if n < 0 else out.value.decode("ascii", "replace").rstrip()
    return unpack


def report():
    d, gen = B.lib(), R.gen()
    unpack = unpacker()
    heard = collections.defaultdict(set)
    check = [0, 0]
    for path in (B.S.G + r"\wsjt-x\ALL.TXT", B.S.G + r"\owsfz\ALL.TXT"):
        for r in B.AC.parse_all_txt(path):
            cws = B.codewords(d, gen, r["message"])[0]
            for c in cws:
                heard[r["ts"]].add(hexpay(c[:77]))
            if cws and "<" not in r["message"]:
                check[0] += 1
                check[1] += unpack(hexpay(cws[0][:77])) == r["message"]
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    recs = [json.loads(l) for l in open(WORDS)]

    # lean's filter, once per distinct payload
    pays = sorted({w[6] for r in recs for a in r["arms"].values() for w in a["words"]})
    fin, fout = os.path.join(B.OUT, "gatesep-texts.tsv"), os.path.join(B.OUT, "gatesep-plausible.tsv")
    with open(fin, "w", encoding="utf-8") as fh:
        for k, hx in enumerate(pays):
            t = unpack(hx)
            if t is not None and "\t" not in t and "\n" not in t:
                fh.write("%d\t%s\n" % (k, t))
    done = subprocess.run([FILTER_EXE, fin, fout, GRAMMAR], capture_output=True, text=True, check=True).stdout.strip()
    good = set()
    for line in open(fout, encoding="utf-8"):
        k, ok = line.split()
        if ok == "1":
            good.add(pays[int(k)])

    g5 = [r for r in recs if r["set"] == "TW"]
    nw = [r for r in recs if r["set"] == "NW"]
    cw = [r for r in recs if r["set"] == "CW"]
    assert (len(g5), len(nw), len(cw)) == (724, R.N_NW, 463)

    def first(rec, metric, t, filt, bp_only=False, max_att=None):
        """(code, attempts used): code 1 true, 2 real other, 3 false, 0 nothing."""
        a = rec["arms"][metric]
        limit = a["attempts"] if max_att is None else min(max_att, a["attempts"])
        for att, kind, is_true, soft, _ne, _order, hx in a["words"]:
            if att > limit:
                break
            if kind and (bp_only or soft > t):
                continue
            if filt and hx not in good:
                continue
            return (1 if is_true else 2 if hx in heard[rec["stamp"]] else 3), att
        return 0, limit

    def tally(metric, t, filt, bp_only=False, max_att=None):
        res = {"g5": [first(r, metric, t, filt, bp_only, max_att) for r in g5], "nw": [first(r, metric, t, filt, bp_only, max_att) for r in nw],
               "cw": [first(r, metric, t, filt, bp_only, max_att) for r in cw]}
        false = sum(c == 3 for c, _ in res["nw"])
        att = sum(a for _, a in res["nw"])
        row = {"g5_true": sum(c == 1 for c, _ in res["g5"]), "g5_false": sum(c == 3 for c, _ in res["g5"]), "cw_true": sum(c == 1 for c, _ in res["cw"]),
               "cw_false": sum(c == 3 for c, _ in res["cw"]), "nw_false": false, "nw_real": sum(c == 2 for c, _ in res["nw"]), "nw_attempts": att,
               "false_per_million": round(1e6 * false / att, 2), "attempts_per_failed_candidate": round(att / len(nw), 1)}
        for name, n in LIVE.items():
            row["false_per_night " + name] = round(false / len(nw) * n, 1)          # NW false per position = per failed candidate retried
            if false == 0:
                row["false_per_night_upper " + name] = round(3 / len(nw) * n, 1)
        return row, res["g5"]

    out = {"unpacker_check": {"wsjtx_and_live_rows_without_hash": check[0], "same_text": check[1]}, "filter_run": done,
           "distinct_payloads": len(pays), "pass_filter": len(good), "arms": {}}
    for metric, order in ARMS:
        bp_row, bp_g5 = tally(metric, 0.0, False, bp_only=True)
        true_soft = {}
        for k, r in enumerate(g5):
            s = [w[3] for w in r["arms"][metric]["words"] if w[1] and w[2]]
            if s and bp_g5[k][0] != 1:
                true_soft[k] = min(s)
        vals = sorted(true_soft.values())
        arm = {"osd_order": order, "osd_extra_true_rows": len(vals), "BP b2 25": bp_row,
               "BP b2 25 + filter": tally(metric, 0.0, True, bp_only=True)[0],
               "BP b2 probe": tally(metric, 0.0, False, bp_only=True, max_att=len(R.STARTS))[0],
               "BP b2 probe + filter": tally(metric, 0.0, True, bp_only=True, max_att=len(R.STARTS))[0],
               "no cut": tally(metric, 1.0, False)[0], "no cut + filter": tally(metric, 1.0, True)[0], "cuts": {}}
        for p in KEEP:
            t = vals[max(0, int(np.ceil(p * len(vals))) - 1)]
            for filt in (False, True):
                row, g = tally(metric, t, filt)
                row["soft_cut"] = round(t, 5)
                row["osd_extra_kept"] = sum(1 for k in true_soft if g[k][0] == 1)
                arm["cuts"]["keep %d%%%s" % (p * 100, " + filter" if filt else "")] = row
        # separation at a glance: the soft distance of OSD words, true (G5) against false (NW)
        tv = sorted(min(w[3] for w in r["arms"][metric]["words"] if w[1] and w[2]) for r in g5 if any(w[1] and w[2] for w in r["arms"][metric]["words"]))
        fv = sorted(min(w[3] for w in r["arms"][metric]["words"] if w[1] and not w[2] and w[6] not in heard[r["stamp"]])
                    for r in nw if any(w[1] and not w[2] and w[6] not in heard[r["stamp"]] for w in r["arms"][metric]["words"]))
        q = lambda v: {p: round(v[int(p / 100 * (len(v) - 1))], 4) for p in (1, 5, 25, 50, 75, 95)} if v else {}
        arm["soft_true_G5_per_row"] = {"n": len(tv), **q(tv)}
        arm["soft_false_NW_smallest_per_row"] = {"n": len(fv), **q(fv)}
        out["arms"]["%s OSD%d" % (metric, order)] = arm
    json.dump(out, open(os.path.join(B.OUT, "gatesep-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["collect", "report"])
    ap.add_argument("--workers", type=int, default=14)
    a = ap.parse_args()
    collect(a.workers) if a.mode == "collect" else report()


if __name__ == "__main__":
    main()
