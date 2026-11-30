"""AP-PLAYBACK step 0(b): OpenWSFZ-only / WSJT-X-only / matched by message type (CQ / MyCall / other), whole night and block NB (spec section 2).
Disk only. Message text is read inside this script and never printed or written; the station call is read from the untracked station config and never printed.

Matching: exactly Section 4's (anova_common.parse_all_txt, key = (stamp, normalize_hash_tokens(message)), one-to-one by multiset); the free check proves it.
Types, by the first token: 'CQ'; the station's call ('MyCall'); anything else ('other').
"""
from __future__ import annotations

import collections
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
import station_paths as _sp  # noqa: E402
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), 'endurance'))
import anova_common as ac  # noqa: E402

NIGHT = r"D:\Projects\claude\OpenWSFZ\artefacts\20261128_0038_endurance_run-gathered"
OWS = NIGHT + r"\owsfz\ALL.TXT"
WSJ = NIGHT + r"\wsjt-x\ALL.TXT"
NB_FIRST, NB_LAST = "261128_080645", "261128_094630"
SECTION4 = {"matched": 58644, "ows_only": 2613, "wsjtx_only": 6203}      # the night's Section 4 (free check)


def _rows(path: str) -> list:
    """[(stamp, 0, normalised text, '')] with Section 4's own parser and key (anova_common.parse_all_txt + normalize_hash_tokens)."""
    return [(r['ts'], 0, ac.normalize_hash_tokens(r['message']), '') for r in ac.parse_all_txt(path)]


def mycall() -> str:
    return json.load(open(_sp.station_config(), encoding="utf8"))["tx"]["callsign"].strip().upper()


def mtype(text: str, my: str) -> str:
    first = text.split(" ", 1)[0].upper() if text else ""
    if first == "CQ":
        return "CQ"
    if first == my:
        return "MyCall"
    return "other"


def tally(ows: list, wsj: list, my: str, lo: str | None = None, hi: str | None = None) -> dict:
    o: dict = collections.defaultdict(collections.Counter)
    w: dict = collections.defaultdict(collections.Counter)
    for s, _f, t, _m in ows:
        if (lo is None or lo <= s <= hi):
            o[s][t] += 1
    for s, _f, t, _m in wsj:
        if (lo is None or lo <= s <= hi):
            w[s][t] += 1
    c = {k: collections.Counter() for k in ("matched", "ows_only", "wsjtx_only")}
    for s in set(o) | set(w):
        common = o[s] & w[s]
        for t, n in common.items():
            c["matched"][mtype(t, my)] += n
        for t, n in (o[s] - common).items():
            c["ows_only"][mtype(t, my)] += n
        for t, n in (w[s] - common).items():
            c["wsjtx_only"][mtype(t, my)] += n
    return {k: {"total": sum(v.values()), **{x: v.get(x, 0) for x in ("CQ", "MyCall", "other")}} for k, v in c.items()}


def main() -> None:
    my = mycall()
    ows, wsj = _rows(OWS), _rows(WSJ)
    whole = tally(ows, wsj, my)
    nb = tally(ows, wsj, my, NB_FIRST, NB_LAST)
    res = {"whole_night": whole, "NB": nb, "section4_free_check": {k: whole[k]["total"] == v for k, v in SECTION4.items()},
           "section4_expected": SECTION4, "lines": {"ows": len(ows), "wsjtx": len(wsj)}}
    # C_max: CQ + MyCall OpenWSFZ-only on NB, next to M / W of NB
    m, w_ = nb["matched"]["total"], nb["matched"]["total"] + nb["wsjtx_only"]["total"]
    res["NB_C_max"] = nb["ows_only"]["CQ"] + nb["ows_only"]["MyCall"]
    res["NB_M_over_W"] = round(m / w_, 4)
    print(json.dumps(res, indent=1))
    if len(sys.argv) > 1:
        json.dump(res, open(sys.argv[1], "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
