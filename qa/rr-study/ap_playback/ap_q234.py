"""AP-PLAYBACK Architect items 2-4 (counts only, NFR-021).

2) REALNESS: of the 723 B-only decodes the daemon lacks, how many are decoded by A or the daemon with the SAME text in a LATER cycle, 30/60/90 s on (i+2, i+4, i+6); the same rate for the
   base groups (i) matched A and daemon decodes, (ii) OpenWSFZ-only (against A) decodes that B confirmed. Only cycles with i+6 inside the run count, for every group.
3) THE 468 (no daemon prior with the same text): (r1) a daemon decode with the same CALL PAIR (any other text) 1-6 cycles earlier (15-90 s, either parity); else (r2) only the WSJT-X side
   (A or B) had an earlier decode of the same text or the same pair; else (r3) nothing earlier anywhere. Call pair = the two calls of a message, unordered; CQ: ('CQ', the call).
4) THE 189 strong (> -10 dB, WSJT-X's own SNR): mark mix; and whether another decode by A or B sits within +-3.125 Hz in the same cycle (masking).
"""
from __future__ import annotations

import argparse
import collections
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), "endurance"))
from ap_check import load_playlog  # noqa: E402
from ap_followup import lines  # noqa: E402

CALL = re.compile(r"^<?[A-Z0-9/]{3,}>?$")
GRID = re.compile(r"^[A-R]{2}[0-9]{2}([A-X]{2})?$")


def pair(text: str):
    t = text.split()
    if len(t) < 2:
        return None
    if t[0] == "CQ":
        for x in t[1:]:
            if len(x) >= 3 and any(ch.isdigit() for ch in x) and any(ch.isalpha() for ch in x) and not GRID.match(x) and CALL.match(x):
                return ("CQ", x)
        return None
    return frozenset((t[0], t[1])) if CALL.match(t[0]) and CALL.match(t[1]) else None


def main() -> None:
    ap = argparse.ArgumentParser()
    for k in ("run-dir", "a", "b", "d", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args()
    _w, plays = load_playlog(a.run_dir)
    s2o = {p["slot_stamp"]: p["wav"] for p in plays}
    order = {p["wav"]: i for i, p in enumerate(plays)}
    N = len(plays)
    LA, LB, LD = lines(a.a, s2o), lines(a.b, s2o), lines(a.d, s2o)
    A = collections.Counter((o, t) for o, t, *_ in LA)
    D = collections.Counter((o, t) for o, t, *_ in LD)
    Bc = collections.Counter((o, t) for o, t, *_ in LB)
    G = Bc - A
    txt_A, txt_D, txt_B = (collections.defaultdict(set) for _ in range(3))
    pair_D, pair_A, pair_B = (collections.defaultdict(set) for _ in range(3))
    for L, tx, pr in ((LA, txt_A, pair_A), (LD, txt_D, pair_D), (LB, txt_B, pair_B)):
        for o, t, *_ in L:
            tx[t].add(order[o])
            p = pair(t)
            if p is not None:
                pr[p].add(order[o])
    # groups
    def keys_of(counter_pos):
        return [k for k, n in counter_pos.items() if n > 0]
    g723 = [k for k in keys_of(G) if D[k] == 0]
    matched = keys_of(A & D)
    ows_b = keys_of((D - A) & Bc)

    def later(k):
        i = order[k[0]]
        if i + 6 >= N:
            return None
        return any((i + j) in txt_A[k[1]] or (i + j) in txt_D[k[1]] for j in (2, 4, 6))

    res: dict = {"723": len(g723)}
    for name, ks in (("723_B_only_not_daemon", g723), ("base_i_matched_A_and_daemon", matched), ("base_ii_ows_only_confirmed_by_B", ows_b)):
        ev = [later(k) for k in ks]
        ev = [x for x in ev if x is not None]
        res["T2_" + name] = {"evaluable(i+6 in run)": len(ev), "repeat_later_30/60/90s": sum(ev), "rate": round(sum(ev) / max(1, len(ev)), 4)}
    # the 723 by mark, for the realness rate
    mark_of = {}
    for o, t, m, *_ in LB:
        mark_of.setdefault((o, t), m or "none")
    byk = collections.defaultdict(lambda: [0, 0])
    for k in g723:
        v = later(k)
        if v is not None:
            byk[mark_of.get(k, "?")][0] += 1
            byk[mark_of.get(k, "?")][1] += bool(v)
    res["T2_723_by_mark(evaluable,repeats)"] = {m: v for m, v in sorted(byk.items())}
    # SNR-controlled comparison: repeat rate per SNR band (WSJT-X's own SNR: B's line for the 723, A's line for the matched base)
    def sb(x):
        return "<=-20" if x <= -20 else "-19..-15" if x <= -15 else "-14..-10" if x <= -10 else ">-10"
    snr_B, snr_A = {}, {}
    for o, t, m, snr, dt, f in LB:
        snr_B.setdefault((o, t), snr)
    for o, t, m, snr, dt, f in LA:
        snr_A.setdefault((o, t), snr)
    ctl = {}
    for name, ks, src in (("723", g723, snr_B), ("matched_base", matched, snr_A), ("ows_only_B_confirmed", ows_b, snr_B)):
        acc = collections.defaultdict(lambda: [0, 0])
        for k in ks:
            v = later(k)
            if v is None or k not in src:
                continue
            acc[sb(src[k])][0] += 1
            acc[sb(src[k])][1] += bool(v)
        ctl[name] = {b: {"n": n_, "repeats": r_, "rate": round(r_ / max(1, n_), 3)} for b, (n_, r_) in sorted(acc.items())}
    res["T2_snr_controlled"] = ctl
    # item 3: the 468 = 723 minus those with a daemon same-text prior 30/60/90 s earlier
    r3 = collections.Counter()
    t3_marks = collections.Counter()
    n468 = 0
    for k in g723:
        i = order[k[0]]
        t = k[1]
        if any((i - j) in txt_D[t] for j in (2, 4, 6)):
            continue
        n468 += 1
        p = pair(t)
        d_pair = p is not None and any((i - j) in pair_D[p] for j in range(1, 7))
        if d_pair:
            r3["r1 daemon decode with the same call pair 15-90 s earlier"] += 1
            t3_marks[mark_of.get(k, "?")] += 1
            continue
        w_same = any((i - j) in txt_A[t] or (i - j) in txt_B[t] for j in range(1, 7)) or (p is not None and any((i - j) in pair_A[p] or (i - j) in pair_B[p] for j in range(1, 7)))
        if w_same:
            r3["r2 only the WSJT-X side (A or B) had an earlier decode (same text or pair)"] += 1
        else:
            anyprior = any(x < i for x in txt_A[t] | txt_B[t] | txt_D[t]) or (p is not None and any(x < i for x in pair_A[p] | pair_B[p] | pair_D[p]))
            r3["r3 nothing earlier within 6 cycles (anywhere earlier: %s)" % anyprior] += 1
    res["T3"] = {"468": n468, "rows": dict(sorted(r3.items())), "r1_marks": dict(sorted(t3_marks.items()))}
    # item 4: the strong ones
    strong, marks4, mask = 0, collections.Counter(), collections.Counter()
    near_A_by_cycle = collections.defaultdict(list)
    for o, t, m, snr, dt, f in LA:
        near_A_by_cycle[o].append((f, t))
    near_B_by_cycle = collections.defaultdict(list)
    for o, t, m, snr, dt, f in LB:
        near_B_by_cycle[o].append((f, t))
    seen = set()
    for o, t, m, snr, dt, f in LB:
        k = (o, t)
        if k not in set(g723) or k in seen or snr <= -10:
            continue
        seen.add(k)
        strong += 1
        marks4[m or "none"] += 1
        other_a = any(abs(f2 - f) <= 3.125 and t2 != t for f2, t2 in near_A_by_cycle[o])
        other_b = any(abs(f2 - f) <= 3.125 and t2 != t for f2, t2 in near_B_by_cycle[o])
        mask["A has another decode within 3.125 Hz" if other_a else "B only has another decode within 3.125 Hz" if other_b else "no other A/B decode within 3.125 Hz"] += 1
    res["T4"] = {"strong(>-10dB)": strong, "marks": dict(sorted(marks4.items())), "masking": dict(sorted(mask.items()))}
    print(json.dumps(res, indent=1))
    json.dump(res, open(a.out, "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
