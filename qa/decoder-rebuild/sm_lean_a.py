#!/usr/bin/env python3
"""STRONG-MISS (lean) part A check replay (Architect spec 2026-12-06-1256, section 1.6 step 4 and section 10): the new build (cdd71251, shim 20260089) against `main` (370129c8)
on the G1 cycles of night 20261205_2153 (every cycle holding a WSJT-X row containing ';', plus the 4 cycles before each; our capture; cross-cycle state builds in order).

  python -I sm_lean_a.py

Reports (counts only; HK-037 / NFR-021: text is read here and never printed or written):
  - matched G1 rows of 184 (strong, wsx.snr > -10) and 212 (all SNR), by the same key as the B classes (ts, normalize_hash_tokens(text), multiset in WSJT-X file order)
    so a match = the non-hash tokens are byte-identical; plus the hash-field form (ours vs theirs) as a category count;
  - FALSE_NEW: contest-form rows we write that no WSJT-X row of that cycle accounts for (above 2: the Captain decides);
  - the change in non-G1 matched rows in those cycles, main vs new (a count, no bar);
  - tier-B counter sums (eligible/attempted/crc/f1b/gated/published/edge/skipped) main vs new (the harness reads the lean log line, not FTZ_B_* codes: a stated deviation).
"""
import collections
import csv
import json
import re
import sys

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import sm_lean_analyze as S  # noqa: E402

AC = S.AC
SC = S.SC
STRONG_DB = S.STRONG_DB
DESK_G1_STRONG, DESK_G1_ALL = 184, 212
CONTEST_RE = re.compile(r"^(TU; )?\S+ \S+ (R )?5[2-9]9 [0-9]{4}$")   # type 3 shape; type 0.1 is recognised by "RR73;"


def is_contest(t):
    return " RR73; " in t or t.startswith("TU; ") or bool(CONTEST_RE.match(t))


def rows_of(path, cycles):
    return [r for r in S.read_tsv(path) if r["ts"] in cycles]


def match_flags(wsx, rows):
    """Per WSJT-X row (file order): matched in `rows` (multiset on the key)."""
    avail = collections.Counter(S.key(r) for r in rows)
    out = []
    for r in wsx:
        k = S.key(r)
        m = avail[k] > 0
        if m:
            avail[k] -= 1
        out.append(m)
    return out


def tierb(path):
    tot = collections.Counter()
    for row in csv.DictReader(open(path, newline="")):
        for k in ("bElig", "bAtt", "bCrc", "bF1b", "bGated", "bPub", "bEdge", "bSkip"):
            tot[k] += int(row[k])
    return dict(tot)


def main():
    cycles = {l.strip().split("\\")[-1][:13] for l in open(SC + r"\list_g1_ows.txt") if l.strip()}
    g1_cycles = {s.strip() for s in open(SC + r"\cycles_g1.txt") if s.strip()}
    wsx_all = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    wsx = [r for r in wsx_all if r["ts"] in cycles]
    a0 = S.read_tsv(SC + r"\runs\A0-main-rows.csv")
    a1 = S.read_tsv(SC + r"\runs\A1-new-rows.csv")
    f0, f1 = match_flags(wsx, a0), match_flags(wsx, a1)
    isg1 = [";" in r["message"] for r in wsx]
    strong = [r["snr"] > STRONG_DB for r in wsx]
    out = {"cycles_replayed": len(cycles), "g1_cycles": len(g1_cycles), "wsx_rows_in_cycles": len(wsx)}
    g1_all = [i for i in range(len(wsx)) if isg1[i]]
    out["G1_rows_in_replayed_cycles"] = {"all_snr": len(g1_all), "strong": sum(1 for i in g1_all if strong[i])}
    out["G1_matched"] = {"main": {"all_snr": sum(f0[i] for i in g1_all), "strong": sum(f0[i] for i in g1_all if strong[i])},
                         "new": {"all_snr": sum(f1[i] for i in g1_all), "strong": sum(f1[i] for i in g1_all if strong[i])},
                         "bar_context": {"strong_total_on_night": DESK_G1_STRONG, "all_snr_total_on_night": DESK_G1_ALL}}
    # hash-field form of the matched G1 rows: ours vs theirs (category only)
    ours_by_key = collections.defaultdict(list)
    for r in a1:
        ours_by_key[S.key(r)].append(r["message"])
    form = collections.Counter()
    used = collections.Counter()
    for i in g1_all:
        if not f1[i]:
            continue
        k = S.key(wsx[i])
        o = ours_by_key[k][used[k]]
        used[k] += 1
        def kind(t):
            hs = [x for x in t.split() if x.startswith("<")]
            return "no-hash" if not hs else ("unresolved" if hs[0] == "<...>" else "bracketed")
        form[(kind(o), kind(wsx[i]["message"]))] += 1
    out["G1_matched_hash_form_(ours,theirs)"] = {str(k): v for k, v in form.items()}
    # FALSE_NEW: contest-form rows of ours that no WSJT-X row of the cycle accounts for
    wk = collections.Counter(S.key(r) for r in wsx)
    seen = collections.Counter()
    fn = []
    for r in a1:
        if not is_contest(r["message"]):
            continue
        k = S.key(r)
        seen[k] += 1
        if seen[k] > wk[k]:
            fn.append(r)
    out["FALSE_NEW"] = {"count": len(fn), "contest_form_rows_written": sum(1 for r in a1 if is_contest(r["message"])),
                        "rows(ts-cycle-index,freq,form)": [(r["ts"], int(r["freq_hz"]), "0.1" if " RR73; " in r["message"] else "3") for r in fn][:10],
                        "STOP_FOR_CAPTAIN": len(fn) > 2}
    # non-G1 matched rows, main vs new, in the replayed cycles
    non = [i for i in range(len(wsx)) if not isg1[i]]
    gain = sum(1 for i in non if f1[i] and not f0[i])
    lose = sum(1 for i in non if f0[i] and not f1[i])
    out["non_G1_matched"] = {"rows": len(non), "main": sum(f0[i] for i in non), "new": sum(f1[i] for i in non), "gained_by_new": gain, "lost_by_new": lose,
                             "strong_gained": sum(1 for i in non if f1[i] and not f0[i] and strong[i]), "strong_lost": sum(1 for i in non if f0[i] and not f1[i] and strong[i])}
    out["our_rows"] = {"main": len(a0), "new": len(a1)}
    out["tierB_sums"] = {"main": tierb(SC + r"\runs\A0-main-cycles.csv"), "new": tierb(SC + r"\runs\A1-new-cycles.csv")}
    json.dump(out, open(SC + r"\out\a_check.json", "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
