#!/usr/bin/env python3
"""OSD-CC step B (spec 2026-12-12-1755 section 8): the desk OSD over the 821 G3/G4 positions, truth by rendered text, and a live gate with no pair test. Night 20261205_2153.

  python -I osd_cc_b.py collect [--workers N]     # the SAME desk code as GATE-SEP (bit_profile_gatesep.work), at the probe position only; G3/G4 positions
  python -I osd_cc_b.py report                    # control first, then the gates over G3+G4 and over all 1,545 positions

ARMS    amp OSD2 b2 and dB OSD1 b2, attempts 1..6, no nhard limit, no soft cut. G5 words are the ones already on file.
TRUTH   a word is TRUE when its payload bits OR its rendered text (hash form normalised) equals WSJT-X's message of the position; REAL OTHER when its bits or text are another message of the same
        cycle (WSJT-X's or ours); otherwise WRONG TEXT. The bit-only counts are reported beside.
CONTROL ungated, unfiltered, bit truth, G3+G4: the first word per position must reproduce STRONG-RESCUE's TW minus G5 (true, false), else the run stops.
GATES   as osd_cc.py, plus G-LIVE-NOPAIR(W): every call field seen in an earlier pool row within W, no pair test.
HK-037 / NFR-021: texts and calls stay in this process and in files under _qa-scratch; only counts are written to the summary and printed.
"""
import argparse
import collections
import json
import os
import shutil
import sys
from concurrent.futures import ProcessPoolExecutor

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B           # noqa: E402
import bit_profile_gatesep as G   # noqa: E402
import call_check as CC           # noqa: E402
import osd_cc as O                # noqa: E402
import sm_lean_analyze as S       # noqa: E402
import start_cut_floor as C       # noqa: E402

AC = B.AC
WORDS34 = os.path.join(O.OUT, "words-g34.jsonl")
CONTROL34 = {"amp": (251 - 179, 985 - 401), "dB": (217 - 162, 47 - 20)}     # STRONG-RESCUE probe, no limit: (TW - G5) true, false
N_G34, N_ALL = 821, 1545
GATES = ("none", "G-NIGHT", "G-LIVE(60)", "G-LIVE(night)", "G-LIVE-NOPAIR(60)", "G-LIVE-NOPAIR(night)")
NOPAIR = {"G-LIVE-NOPAIR(60)": 60, "G-LIVE-NOPAIR(night)": None}


class Gates(O.Gates):
    def passes(self, gate, message, ts):
        if gate not in NOPAIR:
            return super().passes(gate, message, ts)
        calls, nf = CC.fields(message)
        if not calls or len(calls) != nf:
            return False
        t = O.when(ts)
        return all(O.Pool.within(self.live.calls.get(c, []), t, NOPAIR[gate]) for c in calls)


def work(item):
    G.POINTS = G.R.POINTS[:1]                       # the probe position; everything else is GATE-SEP's own function
    return G.work(item)


def collect(workers):
    rows, _info = B.load_population()
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    todo = [r for r in rows if r["set"] == "TW" and saved[r["i"]]["group"] in ("G3", "G4")]
    assert len(todo) == N_G34, len(todo)
    by = collections.defaultdict(list)
    for r in todo:
        by[r["stamp"]].append({k: r[k] for k in ("i", "set", "f", "t", "cws")})
    print("rows %d cycles %d" % (len(todo), len(by)), flush=True)
    with ProcessPoolExecutor(max_workers=workers) as ex, open(WORDS34, "w") as fh:
        for part in ex.map(work, sorted(by.items()), chunksize=1):
            for rec in part:
                fh.write(json.dumps(rec) + "\n")
    print("done; DLL %s" % B.sha256(B.DLL)[:8])


def report():
    d, gen = B.lib(), G.R.gen()
    unpack = G.unpacker()
    norm = AC.normalize_hash_tokens
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    heard, heard_text = collections.defaultdict(set), collections.defaultdict(set)
    for path in (S.G + r"\wsjt-x\ALL.TXT", S.G + r"\owsfz\ALL.TXT"):
        for r in AC.parse_all_txt(path):
            heard_text[r["ts"]].add(norm(r["message"]))
            for c in B.codewords(d, gen, r["message"])[0]:
                heard[r["ts"]].add(G.hexpay(c[:77]))
    on_file = [json.loads(line) for line in open(G.WORDS)]
    g5 = [r for r in on_file if r["set"] == "TW"]
    nw = [r for r in on_file if r["set"] == "NW"]
    g34 = [json.loads(line) for line in open(WORDS34)]
    assert (len(g5), len(g34), len(nw)) == (724, N_G34, G.R.N_NW) and not {r["i"] for r in g5} & {r["i"] for r in g34}
    for r in g5 + g34:
        mine = {G.hexpay(c[:77]) for c in B.codewords(d, gen, wsx[r["i"]]["message"])[0]}
        assert wsx[r["i"]]["ts"] == r["stamp"] and all(w[6] in mine for a in r["arms"].values() for w in a["words"] if w[2])

    # control: G3+G4, bit truth, unfiltered, ungated
    for metric, _order in G.ARMS:
        first = []
        for r in g34:
            w = next((w for w in r["arms"][metric]["words"] if w[0] <= O.PROBE_ATTEMPTS), None)
            first.append(0 if w is None else 1 if w[2] else 2 if w[6] in heard[r["stamp"]] else 3)
        got = (first.count(1), first.count(3))
        print("control %s G3+G4: %s, STRONG-RESCUE %s" % (metric, got, CONTROL34[metric]))
        assert got == CONTROL34[metric], "the control failed: stop and report"

    everything = g5 + g34 + nw
    pays = sorted({w[6] for r in everything for a in r["arms"].values() for w in a["words"] if w[0] <= O.PROBE_ATTEMPTS})
    text = {h: unpack(h) for h in pays}
    fin, fout = os.path.join(O.OUT, "texts-b.tsv"), os.path.join(O.OUT, "plausible-b.tsv")
    with open(fin, "w", encoding="utf-8") as fh:
        for k, h in enumerate(pays):
            if text[h] is not None and "\t" not in text[h] and "\n" not in text[h]:
                fh.write("%d\t%s\n" % (k, text[h]))
    O.run_tool("plausible", fin, fout, CC.GRAMMAR)
    good = {pays[int(k)] for k, ok in (line.split() for line in open(fout, encoding="utf-8")) if ok == "1"}

    off = C.read(os.path.join(C.RUNS, "OFF-rows.csv"))
    shadow = C.read(O.SHADOW_ROWS)
    night = O.Pool([(r["ts"], r["message"]) for r in wsx] + [(r["ts"], r["message"]) for r in off if r["batch"] <= 2])
    live = O.Pool([(r["ts"], r["message"]) for r in shadow if r["batch"] <= 2])
    calls = sorted({c for h in good for c in CC.fields(text[h])[0]})
    regions = os.path.join(O.OUT, "callsign-regions.copy.json")
    shutil.copyfile(CC.REGIONS_SRC, regions)
    cin, cout = os.path.join(O.OUT, "calls-b.txt"), os.path.join(O.OUT, "judged-b.tsv")
    with open(cin, "w", encoding="utf-8") as fh:
        fh.write("\n".join(calls) + "\n")
    O.run_tool("calls", cin, cout, CC.GRAMMAR, regions)
    judged = {}
    for line in open(cout, encoding="utf-8"):
        k, p, r = line.split()
        judged[calls[int(k)]] = (p == "1", r == "1")
    gates = Gates(night, live, judged)

    def code(rec, w, bits_only=False):
        h = w[6]
        if w[2] or (not bits_only and rec["set"] == "TW" and norm(text[h]) == norm(wsx[rec["i"]]["message"])):
            return 1
        if h in heard[rec["stamp"]] or (not bits_only and norm(text[h]) in heard_text[rec["stamp"]]):
            return 2
        return 3

    def publish(rec, metric, gate, bp_only=False):
        """(source, word or None, attempts used)."""
        a = rec["arms"][metric]
        for w in a["words"]:
            att, order, h = w[0], w[1], w[6]
            if att > O.PROBE_ATTEMPTS:
                break
            if h not in good or (order and bp_only):
                continue
            if order and not gates.passes(gate, text[h], rec["stamp"]):
                continue
            return ("OSD" if order else "BP"), w, att
        return None, None, min(O.PROBE_ATTEMPTS, a["attempts"])

    out = {"control": "passed", "positions": {"G5": len(g5), "G3+G4": len(g34), "all": len(g5) + len(g34), "NW": len(nw)}, "arms": {}}
    assert len(g5) + len(g34) == N_ALL
    for metric, order in G.ARMS:
        arm = "%s OSD%d" % (metric, order)
        res = {"sets": {}, "F-NW": {}}
        for gate in GATES:
            noise = [publish(r, metric, gate) for r in nw]
            n_false = sum(src == "OSD" and code(r, w) == 3 for r, (src, w, _a) in zip(nw, noise))
            res["F-NW"][gate] = {"passed": n_false, "attempts": sum(p[2] for p in noise), "false_a_night_optimistic": round(n_false / len(nw) * O.RETRIES_A_NIGHT, 1)}
        for name, recs in (("G3+G4", g34), ("G5", g5), ("all", g34 + g5)):
            x = {}
            for bits_only in (True, False):
                base = [publish(r, metric, "none") for r in recs]
                bp = [publish(r, metric, "none", bp_only=True) for r in recs]
                is_true = lambda r, p: p[0] is not None and code(r, p[1], bits_only) == 1
                is_false = lambda r, p: p[0] == "OSD" and code(r, p[1], bits_only) == 3
                r_osd_x = [k for k, r in enumerate(recs) if base[k][0] == "OSD" and is_true(r, base[k]) and not is_true(r, bp[k])]
                block = {"positions": len(recs), "R-OSD-X": len(r_osd_x), "F-CAND": sum(is_false(r, base[k]) for k, r in enumerate(recs)),
                         "BP_true": sum(is_true(r, p) for r, p in zip(recs, bp)), "gates": {}}
                for gate in GATES:
                    got = [publish(r, metric, gate) for r in recs]
                    kept = sum(is_true(recs[k], got[k]) for k in r_osd_x)
                    wrong = [k for k, r in enumerate(recs) if is_false(r, got[k])]
                    row = {"R-OSD-X_kept": kept, "kept_pct": round(100.0 * kept / len(r_osd_x), 1) if r_osd_x else None, "wrong_passed": len(wrong),
                           "wrong_by_type": dict(collections.Counter(O.kind_of(text[got[k][1][6]]) for k in wrong))}
                    if name == "all":
                        row["per_night"] = {"extra_true": kept, "false_optimistic": res["F-NW"][gate]["false_a_night_optimistic"],
                                            "false_pessimistic": round(len(wrong) / len(recs) * O.RETRIES_A_NIGHT, 1),
                                            "false_pessimistic_upper_if_zero": None if wrong else round(3 / len(recs) * O.RETRIES_A_NIGHT, 1)}
                    block["gates"][gate] = row
                x["bit truth" if bits_only else "text truth"] = block
            res["sets"][name] = x
        out["arms"][arm] = res
    json.dump(out, open(os.path.join(O.OUT, "osd-cc-b-summary.json"), "w"), indent=1)

    for arm, res in out["arms"].items():
        for name in ("G3+G4", "all"):
            for truth, b in res["sets"][name].items():
                print("\n%s | %s | %s: positions %d, R-OSD-X %d, F-CAND %d" % (arm, name, truth, b["positions"], b["R-OSD-X"], b["F-CAND"]))
                for gate, x in b["gates"].items():
                    p = x.get("per_night")
                    print("  %-22s X %4d (%5s%%) wrong %4d %s F-NW %5d%s" % (gate, x["R-OSD-X_kept"], x["kept_pct"], x["wrong_passed"], x["wrong_by_type"] if gate != "none" else "",
                          res["F-NW"][gate]["passed"], "" if p is None else " | night +%d, false %.1f / %.1f" % (p["extra_true"], p["false_optimistic"], p["false_pessimistic"])))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["collect", "report"])
    ap.add_argument("--workers", type=int, default=12)
    a = ap.parse_args()
    collect(a.workers) if a.mode == "collect" else report()


if __name__ == "__main__":
    main()
