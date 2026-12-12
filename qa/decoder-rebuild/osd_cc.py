#!/usr/bin/env python3
"""OSD-CC (spec 2026-12-12-1755): filter the desk OSD's words with CALL-CHECK. Desk only, on files already kept; no OSD is re-run. Night 20261205_2153.

  python -I osd_cc.py

WORDS  _qa-scratch/bit-profile/gatesep-words.jsonl: the desk words of GATE-SEP. It holds the G5 positions (724) and the noise positions (20,000). The other TRIED-FAILED strong rows (G3, G4) have
       no words on file (STRONG-RESCUE kept outcome codes only), so they are NOT in this study. G5 is a SUBSET of the 1,545 TW rows.
ARMS   amp OSD2 b2 and dB OSD1 b2 at the probe position (attempts 1..6), each with no soft cut and at GATE-SEP's keep-50 % cut.
ORDER  as a decoder would: attempts in order; a word the publish filter refuses is skipped; a BP word is published (BP is never gated); an OSD word is published if it passes the cut and the gate;
       otherwise the next attempt is tried.
CODES  1 true (WSJT-X's message of the position), 2 a real other message (WSJT-X's or ours, same cycle), 3 false. As STRONG-RESCUE.
GATES  G-NIGHT (CALL-CHECK as run on 1535: whole night, our OFF rows + WSJT-X, shape and region and seen and pair; not buildable);
       G-LIVE(W) (causal: our own batch 1+2 rows of SHADOW-2, EARLIER cycles within W; every call seen, two-call also the pair in one row);
       G-LIVE+GRID(60) (also: a grid that differs from every grid that sender showed in the window fails). A word with a hashed call field fails every gate.
CONTROL  before anything is gated, the ungated, unfiltered counts must equal STRONG-RESCUE's table, else the run stops.
HK-037 / NFR-021: texts and calls stay in this process and in files under _qa-scratch; only counts are written to the summary and printed.
"""
import bisect
import collections
import datetime as dt
import json
import os
import random
import re
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B           # noqa: E402
import bit_profile_gatesep as G   # noqa: E402
import call_check as CC           # noqa: E402
import sm_lean_analyze as S       # noqa: E402
import start_cut_floor as C       # noqa: E402

AC = B.AC
OUT = r"D:\Projects\claude\_qa-scratch\osd-cc"
TOOL = os.path.join(OUT, "tool", "bin", "Release", "net10.0", "Ft8.FitProbe.exe")
SHADOW_ROWS = r"D:\Projects\claude\_qa-scratch\call-check\runs\shadow-rows.csv"
PROBE_ATTEMPTS = len(G.R.STARTS)
CUTS = {"amp": 0.01478, "dB": 0.01995}                                   # GATE-SEP "keep 50%" soft_cut, checked against its summary below
CONTROL = {"amp": (179, 401, 15279), "dB": (162, 20, 629)}               # STRONG-RESCUE probe, no limit: G5 true, G5 false, NW false
RETRIES_A_NIGHT = 62510                                                  # STRONG-RESCUE section 4: round 0, strong only
SEED_K, N_KREAL = 20261220, 2000
GATES = ("none", "G-NIGHT", "G-LIVE(15)", "G-LIVE(60)", "G-LIVE(night)", "G-LIVE+GRID(60)")
WINDOW = {"G-LIVE(15)": 15, "G-LIVE(60)": 60, "G-LIVE(night)": None, "G-LIVE+GRID(60)": 60}
GRID = re.compile(r"^[A-R]{2}[0-9]{2}$")
REPORT = re.compile(r"^(R?[+-][0-9]{2}|RRR|RR73|73)$")


def when(ts):
    return dt.datetime.strptime(ts, "%y%m%d_%H%M%S").timestamp()


def grid_of(message):
    """(sender, grid) or None."""
    calls, nf = CC.fields(message)
    t = message.split()
    if not calls or len(calls) != nf or len(t) < 2 or not GRID.match(t[-1]) or t[-1] == "RR73":
        return None
    return (calls[0] if t[0] in ("CQ", "QRZ", "DE") else calls[-1] if nf == 2 else None), t[-1]


def kind_of(message):
    calls, nf = CC.fields(message)
    t = message.split()
    if t and t[0] in ("CQ", "QRZ", "DE"):
        return "one-call (CQ)"
    return "two-call" if nf == 2 else "other"


def differs(word, truth):
    """Which field of a false word differs from WSJT-X's message at the position."""
    a, b = CC.fields(word)[0], CC.fields(truth)[0]
    wa, ta = word.split()[-1], truth.split()[-1]
    if a != b:
        n = len(set(a) - set(b))
        return "no call shared" if not set(a) & set(b) else "one call differs" if n == 1 else "calls differ (order or number)"
    if wa == ta:
        return "same calls and last field, another field differs"
    if REPORT.match(wa) and REPORT.match(ta):
        return "report / sign-off"
    if GRID.match(wa) or GRID.match(ta):
        return "grid"
    return "other"


class Pool:
    def __init__(self, rows):
        calls, pairs, grids = collections.defaultdict(list), collections.defaultdict(list), collections.defaultdict(list)
        self.night = collections.defaultdict(set)
        for ts, msg in rows:
            t = when(ts)
            found = CC.fields(msg)[0]
            for c in found:
                calls[c].append(t)
                self.night[c].add((ts, AC.normalize_hash_tokens(msg)))
            for i, a in enumerate(found):
                for b in found[i + 1:]:
                    pairs[frozenset((a, b))].append(t)
            g = grid_of(msg)
            if g and g[0]:
                grids[g[0]].append((t, g[1]))
        self.calls = {k: sorted(v) for k, v in calls.items()}
        self.pairs = {k: sorted(v) for k, v in pairs.items()}
        self.grids = {k: sorted(v) for k, v in grids.items()}

    @staticmethod
    def within(times, t, minutes):
        """Any time strictly earlier than t and, with a window, no older than it."""
        lo = 0 if minutes is None else bisect.bisect_left(times, t - 60 * minutes)
        return lo < bisect.bisect_left(times, t)


class Gates:
    def __init__(self, night, live, judged):
        self.night, self.live, self.judged = night, live, judged

    def passes(self, gate, message, ts):
        if gate == "none":
            return True
        calls, nf = CC.fields(message)
        if not calls or len(calls) != nf:
            return False
        two = nf == 2
        if gate == "G-NIGHT":
            me = {(ts, AC.normalize_hash_tokens(message))}
            if not all(self.judged[c][0] and self.judged[c][1] and self.night.night.get(c, set()) - me for c in calls):
                return False
            return not two or bool((self.night.night.get(calls[0], set()) & self.night.night.get(calls[1], set())) - me)
        t, w = when(ts), WINDOW[gate]
        if not all(Pool.within(self.live.calls.get(c, []), t, w) for c in calls):
            return False
        if two and not Pool.within(self.live.pairs.get(frozenset(calls), []), t, w):
            return False
        if gate == "G-LIVE+GRID(60)":
            g = grid_of(message)
            if g and g[0]:
                seen = {x for u, x in self.live.grids.get(g[0], []) if t - 60 * w <= u < t}
                if seen and g[1] not in seen:
                    return False
        return True

    def why_not_live60(self, message, ts):
        calls, nf = CC.fields(message)
        if not calls or len(calls) != nf:
            return "hashed call field"
        t = when(ts)
        if not all(Pool.within(self.live.calls.get(c, []), t, None) for c in calls):
            return "a callsign never seen earlier"
        if not all(Pool.within(self.live.calls.get(c, []), t, 60) for c in calls):
            return "a callsign seen earlier, not in the last 60 min"
        return "the pair not seen in the last 60 min"


def run_tool(*a):
    print(subprocess.run([TOOL, *a], capture_output=True, text=True, check=True).stdout.strip())


def main():
    d, gen = B.lib(), G.R.gen()
    unpack = G.unpacker()
    summ = json.load(open(os.path.join(B.OUT, "gatesep-summary.json")))
    for metric, order in G.ARMS:
        assert summ["arms"]["%s OSD%d" % (metric, order)]["cuts"]["keep 50%"]["soft_cut"] == CUTS[metric], "the cut differs from GATE-SEP's summary"

    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    heard = collections.defaultdict(set)
    for path in (S.G + r"\wsjt-x\ALL.TXT", S.G + r"\owsfz\ALL.TXT"):
        for r in AC.parse_all_txt(path):
            for c in B.codewords(d, gen, r["message"])[0]:
                heard[r["ts"]].add(G.hexpay(c[:77]))
    recs = [json.loads(line) for line in open(G.WORDS)]
    g5 = [r for r in recs if r["set"] == "TW"]
    nw = [r for r in recs if r["set"] == "NW"]
    assert (len(g5), len(nw)) == (724, G.R.N_NW)
    for r in g5:                                                         # the position's WSJT-X message is wsx[i]: prove it on every true word
        mine = {G.hexpay(c[:77]) for c in B.codewords(d, gen, wsx[r["i"]]["message"])[0]}
        assert wsx[r["i"]]["ts"] == r["stamp"] and all(w[6] in mine for a in r["arms"].values() for w in a["words"] if w[2])

    def code(rec, w):
        return 1 if w[2] else 2 if w[6] in heard[rec["stamp"]] else 3

    # control: unfiltered, ungated, probe
    for metric, _order in G.ARMS:
        first = lambda r, m=metric: next((code(r, w) for w in r["arms"][m]["words"] if w[0] <= PROBE_ATTEMPTS), 0)
        got = (sum(first(r) == 1 for r in g5), sum(first(r) == 3 for r in g5), sum(first(r) == 3 for r in nw))
        print("control %s: %s, STRONG-RESCUE %s" % (metric, got, CONTROL[metric]))
        assert got == CONTROL[metric], "the control failed: the words on file do not reproduce STRONG-RESCUE"

    # texts, publish filter
    pays = sorted({w[6] for r in g5 + nw for a in r["arms"].values() for w in a["words"] if w[0] <= PROBE_ATTEMPTS})
    text = {h: unpack(h) for h in pays}
    fin, fout = os.path.join(OUT, "texts.tsv"), os.path.join(OUT, "plausible.tsv")
    with open(fin, "w", encoding="utf-8") as fh:
        for k, h in enumerate(pays):
            if text[h] is not None and "\t" not in text[h] and "\n" not in text[h]:
                fh.write("%d\t%s\n" % (k, text[h]))
    run_tool("plausible", fin, fout, CC.GRAMMAR)
    good = {pays[int(k)] for k, ok in (line.split() for line in open(fout, encoding="utf-8")) if ok == "1"}

    # pools and the shape/region judgement (G-NIGHT only)
    off = C.read(os.path.join(C.RUNS, "OFF-rows.csv"))
    shadow = C.read(SHADOW_ROWS)
    night = Pool([(r["ts"], r["message"]) for r in wsx] + [(r["ts"], r["message"]) for r in off if r["batch"] <= 2])
    live = Pool([(r["ts"], r["message"]) for r in shadow if r["batch"] <= 2])
    matched, _ = C.split(shadow, [C.key(r) for r in wsx])
    kreal = random.Random(SEED_K).sample([r for r in matched if r["batch"] <= 2], N_KREAL)

    calls = sorted({c for h in good for c in CC.fields(text[h])[0]} | {c for r in kreal for c in CC.fields(r["message"])[0]})
    regions = os.path.join(OUT, "callsign-regions.copy.json")
    shutil.copyfile(CC.REGIONS_SRC, regions)
    cin, cout = os.path.join(OUT, "calls.txt"), os.path.join(OUT, "judged.tsv")
    with open(cin, "w", encoding="utf-8") as fh:
        fh.write("\n".join(calls) + "\n")
    run_tool("calls", cin, cout, CC.GRAMMAR, regions)
    judged = {}
    for line in open(cout, encoding="utf-8"):
        k, p, r = line.split()
        judged[calls[int(k)]] = (p == "1", r == "1")
    gates = Gates(night, live, judged)

    def publish(rec, metric, cut, gate, bp_only=False):
        """(source 'BP'/'OSD'/None, code, payload, attempts used)."""
        a = rec["arms"][metric]
        for w in a["words"]:
            att, order, soft, h = w[0], w[1], w[3], w[6]
            if att > PROBE_ATTEMPTS:
                break
            if h not in good or (order and (bp_only or soft > cut)):
                continue
            if order and not gates.passes(gate, text[h], rec["stamp"]):
                continue
            return ("OSD" if order else "BP"), code(rec, w), h, att
        return None, 0, None, min(PROBE_ATTEMPTS, a["attempts"])

    refused = {}
    for metric, _o in G.ARMS:
        words = [w for r in g5 + nw for w in r["arms"][metric]["words"] if w[0] <= PROBE_ATTEMPTS]
        refused[metric] = {"words": len(words), "refused_by_publish_filter": sum(w[6] not in good for w in words)}

    out = {"positions": {"G5": len(g5), "NW": len(nw)}, "control": "passed", "filter": refused, "arms": {}, "pool_rows": {"live": sum(r["batch"] <= 2 for r in shadow)}}
    pct = lambda a, b: round(100.0 * a / b, 2) if b else None
    for metric, _order in G.ARMS:
        for cut_name, cut in (("no cut", 1.0), ("keep 50%", CUTS[metric])):
            arm = "%s OSD%d %s" % (metric, dict(G.ARMS)[metric], cut_name)
            base = [publish(r, metric, cut, "none") for r in g5]
            bp = [publish(r, metric, cut, "none", bp_only=True) for r in g5]
            r_osd = [k for k, p in enumerate(base) if p[0] == "OSD" and p[1] == 1]
            r_osd_x = [k for k in r_osd if bp[k][1] != 1]
            f_cand = [k for k, p in enumerate(base) if p[0] == "OSD" and p[1] == 3]
            false_words = [(r["stamp"], w[6]) for r in g5 for w in r["arms"][metric]["words"]
                           if w[0] <= PROBE_ATTEMPTS and w[1] and w[3] <= cut and w[6] in good and code(r, w) == 3]
            res = {"R-OSD": len(r_osd), "R-OSD-X": len(r_osd_x), "F-CAND_positions": len(f_cand), "F-CAND_distinct_words": len(set(false_words)),
                   "BP_true_positions": sum(p[1] == 1 for p in bp), "BP_false_positions": sum(p[1] == 3 for p in bp), "gates": {}}
            for gate in GATES:
                got = [publish(r, metric, cut, gate) for r in g5]
                noise = [publish(r, metric, cut, gate) for r in nw]
                kept = [k for k in r_osd if got[k][1] == 1]
                kept_x = [k for k in r_osd_x if got[k][1] == 1]
                passed = [k for k, p in enumerate(got) if p[0] == "OSD" and p[1] == 3]
                nw_passed = sum(p[0] == "OSD" and p[1] == 3 for p in noise)
                nw_att = sum(p[3] for p in noise)
                split = {}
                for name in ("two-call", "one-call (CQ)", "other"):
                    of = lambda ks, src: sum(kind_of(text[src[k][2]]) == name for k in ks)
                    split[name] = {"R-OSD": of(r_osd, base), "R-OSD_kept": of(kept, got), "R-OSD-X": of(r_osd_x, base), "R-OSD-X_kept": of(kept_x, got),
                                   "F-CAND": of(f_cand, base), "F-CAND_passed": of(passed, got),
                                   "F-NW_passed": sum(p[0] == "OSD" and p[1] == 3 and kind_of(text[p[2]]) == name for p in noise)}
                wrong_words = set(false_words)
                row = {"R-OSD_kept": len(kept), "R-OSD_kept_pct": pct(len(kept), len(r_osd)), "R-OSD-X_kept": len(kept_x), "R-OSD-X_kept_pct": pct(len(kept_x), len(r_osd_x)),
                       "F-CAND_passed": len(passed), "F-CAND_passed_pct_of_F-CAND": pct(len(passed), len(f_cand)),
                       "F-CAND_distinct_words_passing": sum(gates.passes(gate, text[h], st) for st, h in wrong_words),
                       "F-NW_passed": nw_passed, "F-NW_attempts": nw_att, "F-NW_per_million_attempts": round(1e6 * nw_passed / nw_att, 2),
                       "F-NW_real_other": sum(p[0] == "OSD" and p[1] == 2 for p in noise), "G5_real_other": sum(p[0] == "OSD" and p[1] == 2 for p in got),
                       "per_night": {"extra_true": len(kept_x), "false_optimistic": round(nw_passed / len(nw) * RETRIES_A_NIGHT, 1),
                                     "false_optimistic_upper_if_zero": round(3 / len(nw) * RETRIES_A_NIGHT, 1) if not nw_passed else None,
                                     "false_pessimistic": round(len(passed) / len(g5) * RETRIES_A_NIGHT, 1)},
                       "by_type": split, "F-CAND_passing_field_differs": dict(collections.Counter(differs(text[got[k][2]], wsx[g5[k]["i"]]["message"]) for k in passed)),
                       # ADDED AFTER the first results (post hoc, not in the spec): "false" is decided on the 77 payload bits, but the same text can be packed more than one way
                       "F-CAND_passing_with_the_same_text_as_WSJT-X": sum(AC.normalize_hash_tokens(text[got[k][2]]) == AC.normalize_hash_tokens(wsx[g5[k]["i"]]["message"]) for k in passed),
                       "F-CAND_passing_same_text_and_call_fields": dict(collections.Counter(kind_of(text[got[k][2]]) for k in passed
                                                                                          if text[got[k][2]] == wsx[g5[k]["i"]]["message"]))}
                res["gates"][gate] = row
            live60 = [publish(r, metric, cut, "G-LIVE(60)") for r in g5]
            res["R-OSD-X_failing_G-LIVE(60)_because"] = dict(collections.Counter(
                gates.why_not_live60(text[base[k][2]], g5[k]["stamp"]) for k in r_osd_x if live60[k][1] != 1))
            out["arms"][arm] = res

    # post hoc: of ALL ungated F-CAND positions, how many carry WSJT-X's own text
    for metric, _order in G.ARMS:
        for cut_name, cut in (("no cut", 1.0), ("keep 50%", CUTS[metric])):
            arm = "%s OSD%d %s" % (metric, dict(G.ARMS)[metric], cut_name)
            base = [publish(r, metric, cut, "none") for r in g5]
            out["arms"][arm]["F-CAND_same_text_as_WSJT-X"] = sum(p[0] == "OSD" and p[1] == 3 and AC.normalize_hash_tokens(text[p[2]]) == AC.normalize_hash_tokens(wsx[g5[k]["i"]]["message"])
                                                                 for k, p in enumerate(base))

    out["K-REAL_reference_pass_pct"] = {gate: pct(sum(gates.passes(gate, r["message"], r["ts"]) for r in kreal), len(kreal)) for gate in GATES}
    json.dump(out, open(os.path.join(OUT, "osd-cc-summary.json"), "w"), indent=1)

    for arm, res in out["arms"].items():
        print("\n%s: R-OSD %d, R-OSD-X %d, F-CAND %d positions" % (arm, res["R-OSD"], res["R-OSD-X"], res["F-CAND_positions"]))
        for gate, x in res["gates"].items():
            p = x["per_night"]
            print("  %-16s R-OSD %4d (%5s%%) X %4d (%5s%%) F-CAND %4d (%5s%%) F-NW %5d | night: +%d, false %.1f / %.1f"
                  % (gate, x["R-OSD_kept"], x["R-OSD_kept_pct"], x["R-OSD-X_kept"], x["R-OSD-X_kept_pct"], x["F-CAND_passed"], x["F-CAND_passed_pct_of_F-CAND"],
                     x["F-NW_passed"], p["extra_true"], p["false_optimistic"], p["false_pessimistic"]))
    print("\nK-REAL", out["K-REAL_reference_pass_pct"])


if __name__ == "__main__":
    main()
