#!/usr/bin/env python3
"""BIT-METRICS spec (e), for P-W (post-run addition): of the NEW right messages the new block gives at WSJT-X's positions, how many does the EXISTING tier B
(V3 then C1, J2, J3, N1, native REF library) give at the same position? Same for P-OWS as a control (selection says 0). Counts only (HK-037).

  python bm_pw_overlap.py
"""
from __future__ import annotations

import collections
import ctypes as C
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_study as S  # noqa: E402


def main():
    night = S.read_night()
    ours = collections.defaultdict(set)
    for line in open(os.path.join(S.OUT, "probe.jsonl"), encoding="utf-8"):
        p = json.loads(line)
        ours[p["stamp"]] = {S.norm(r["message"]) for r in night["ow"].get(p["stamp"], [])} | {S.norm(r["m"]) for r in p["results"]}
    by_pos = collections.defaultdict(dict)
    for line in open(os.path.join(S.OUT, "attempts.jsonl"), encoding="utf-8"):
        r = json.loads(line)
        by_pos[(r["pop"], r["stamp"], r["cf"], r["ct"])][r["set"]] = r
    d = S.ref()
    out = {}
    for pop in ("P-W", "P-OWS"):
        new = {}                                                                  # (stamp, message) -> positions, for block outputs that are right, new and pass the gate
        for key, sets in by_pos.items():
            if key[0] != pop:
                continue
            r = next(sets[n] for n in S.BM.ORDER if n in sets)
            if r["m"] is None or not r["f1b"] <= S.T1_DB:
                continue
            n = S.norm(r["m"])
            if n not in ours[r["stamp"]] and any(abs(w["freq_hz"] - r["f"]) <= 10 and S.norm(w["message"]) == n for w in night["ws"].get(r["stamp"], [])):
                new.setdefault((r["stamp"], n), []).append((r["cf"], r["ct"]))
        existing = 0
        for (stamp, n), positions in new.items():
            pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
            found = False
            for f, t in positions:
                res = S.B1.SetsResult()
                raw = (C.c_double * (5 * 174))()
                assert d.ft8_coherent_fallback_sets_at(S.pptr(pcm), len(pcm), float(f), float(t), 0, C.byref(res), raw) == 0
                for o in [res.v3] + list(res.sets):
                    if o.bp_rc == 0 and o.bp_crc_ok == 1:
                        m = S.unpack(bytes(o.a91))
                        found |= m is not None and S.norm(m) == n
            existing += int(found)
        out[pop] = {"NEW_right_after_gate": len(new), "also_given_by_existing_V3_C1_J2_J3_N1_at_the_same_position": existing, "only_the_new_block": len(new) - existing}
    json.dump(out, open(os.path.join(S.OUT, "pw_overlap.json"), "w"), indent=1)
    print(json.dumps(out))


if __name__ == "__main__":
    main()
