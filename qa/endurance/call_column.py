#!/usr/bin/env python3
"""CALL-COLUMN (Architect spec 2026-12-13-1423, #362 a): how many of our OWS-only rows look real, judged by whether the station was heard at all.

    d = call_column(ours_rows, ref_rows)     # rows as anova_common.parse_all_txt returns them; d holds numbers only
    format_line(d)                           # the line for a report

U        our OWS-only rows, counted as ows_only_pct counts them (anova_common.match_pairs's key; surplus copies of a key are OWS-only too).
POOL     the reference's (WSJT-X's) rows of the same run. Our own rows are not in it: live ALL.TXT has no batch marker, so a repeat of ours would vouch for itself.
TESTS    T-SEEN: every call of the row is in another decode of the pool (the row's own cycle + same text excluded).
         T-PAIR: two-call rows also need both calls together in another decode. PASS = both. A row with only hashed calls is not testable.
ANCHORS  K-REAL, a seeded 2,000 of the matched rows against the same pool; K-FALSE, the constant measured 2026-12-12-1628 section 2 (random words from noise positions).
ESTIMATE per stratum (one-call rows, two-call rows), each against K-REAL's rate in the same stratum (amendment 1):
         (PASS(U) - K-FALSE) / (PASS(K-REAL) - K-FALSE), capped to [0, 1]. The headline is the two weighted by U's testable rows;
         it is None when a stratum that U has rows in has no usable K-REAL rate.
HK-037 / NFR-021: texts and calls stay inside call_column(); only counts leave it.
"""
from __future__ import annotations

import collections
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import anova_common as ac  # noqa: E402

K_FALSE = 0.0001                       # 2026-12-12-1628 section 2: 0.01 % of random words from noise positions pass
SEED_KREAL, N_KREAL = 20261213, 2000
DXPEDITION = "RR73;"


def fields(message: str):
    """(testable calls, number of call fields). The rules of qa/decoder-rebuild/call_check.py fields(), copied because that module loads study tooling on import
    (test_call_column.py holds the two to the same answers)."""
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


def _split(ours_rows, ref_rows):
    """(matched, ours_only) over our rows, one match per reference row of the same (cycle, text) key, as ac.match_pairs pairs them."""
    left = collections.Counter((r["ts"], ac.normalize_hash_tokens(r["message"])) for r in ref_rows)
    matched, only = [], []
    for r in ours_rows:
        key = (r["ts"], ac.normalize_hash_tokens(r["message"]))
        if left[key] > 0:
            left[key] -= 1
            matched.append(r)
        else:
            only.append(r)
    return matched, only


def call_column(ours_rows, ref_rows) -> dict:
    matched, only = _split(ours_rows, ref_rows)
    where = collections.defaultdict(set)
    for r in ref_rows:
        me = (r["ts"], ac.normalize_hash_tokens(r["message"]))
        for c in fields(r["message"])[0]:
            where[c].add(me)

    def tally(rows):
        testable, passed = collections.Counter(), collections.Counter()     # by stratum
        for r in rows:
            calls, nf = fields(r["message"])
            if not calls:
                continue
            stratum = "two_call" if nf == 2 and len(calls) == 2 else "one_call"   # as call_check.py splits them
            testable[stratum] += 1
            me = {(r["ts"], ac.normalize_hash_tokens(r["message"]))}
            seen = all(where.get(c, set()) - me for c in calls)
            pair = nf != 2 or len(calls) != 2 or bool((where.get(calls[0], set()) & where.get(calls[1], set())) - me)
            passed[stratum] += bool(seen and pair)
        return testable, passed

    pool_order = sorted(matched, key=lambda r: (r["ts"], r["message"], r["freq_hz"]))
    kreal = random.Random(SEED_KREAL).sample(pool_order, min(N_KREAL, len(pool_order)))
    u_testable, u_pass = tally(only)
    k_testable, k_pass = tally(kreal)
    strata, weighted = {}, []
    for s in ("one_call", "two_call"):
        share_s = None
        if u_testable[s] and k_testable[s] and k_pass[s] / k_testable[s] > K_FALSE:
            share_s = min(1.0, max(0.0, (u_pass[s] / u_testable[s] - K_FALSE) / (k_pass[s] / k_testable[s] - K_FALSE)))
        if u_testable[s]:
            weighted.append((u_testable[s], share_s))
        strata.update({f"{s}_testable": u_testable[s], f"{s}_pass": u_pass[s], f"{s}_kreal_testable": k_testable[s], f"{s}_kreal_pass": k_pass[s],
                       f"{s}_estimated_real_share": None if share_s is None else round(share_s, 4)})
    u_testable, u_pass, k_testable, k_pass = (sum(c.values()) for c in (u_testable, u_pass, k_testable, k_pass))
    share = None
    if weighted and all(v is not None for _n, v in weighted):
        share = sum(n * v for n, v in weighted) / u_testable
    return {**strata, "our_rows": len(ours_rows), "ref_rows": len(ref_rows), "ows_only_rows": len(only), "testable": u_testable, "not_testable": len(only) - u_testable,
            "pass": u_pass, "matched_rows": len(matched), "kreal_rows": len(kreal), "kreal_testable": k_testable, "kreal_pass": k_pass,
            "k_false": K_FALSE, "estimated_real_share": None if share is None else round(share, 4)}


def format_line(d: dict) -> str:
    pct = lambda a, b: f"{100 * a / b:.1f} %" if b else "not available"
    share = "not available" if d["estimated_real_share"] is None else f"{d['estimated_real_share']:.2f}"
    return (f"OWS-only {pct(d['ows_only_rows'], d['our_rows'])} ({d['ows_only_rows']:,} rows): {d['testable']:,} testable, "
            f"PASS {pct(d['pass'], d['testable'])} (matched rows {pct(d['kreal_pass'], d['kreal_testable'])}), estimated real share {share}. "
            "Pool: WSJT-X's log; a station WSJT-X never heard counts as not seen.")
