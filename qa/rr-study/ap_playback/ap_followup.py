"""AP-PLAYBACK follow-up (QA, after R0-R7): what are the B-only decodes the daemon does NOT have (G minus daemon)?  Counts only (NFR-021).
Per such decode: its AP mark, type, SNR band, and whether the same text was decoded (by A, B or the daemon) in the 1, 2..4 or any earlier cycle of the run.
"""
from __future__ import annotations

import argparse
import collections
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), "endurance"))
import anova_common as ac  # noqa: E402
from ap_check import load_playlog  # noqa: E402
from ap_readout import AP_TOKEN  # noqa: E402
from ap_step0b import mtype, mycall  # noqa: E402


def lines(path, slot_to_orig):
    out = []
    for r in ac.parse_all_txt(path):
        o = slot_to_orig.get(r["ts"])
        if o is None:
            continue
        toks = r["message"].split()
        mark = ""
        if toks and (AP_TOKEN.match(toks[-1]) or toks[-1] == "?"):
            mark, toks = toks[-1], toks[:-1]
        out.append((o, ac.normalize_hash_tokens(" ".join(toks)), mark, r["snr"], r["dt"], r["freq_hz"]))
    return out


def band(snr):
    return "<=-20" if snr <= -20 else "-19..-15" if snr <= -15 else "-14..-10" if snr <= -10 else ">-10"


def main():
    ap = argparse.ArgumentParser()
    for k in ("run-dir", "a", "b", "d", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args()
    my = mycall()
    _w, plays = load_playlog(a.run_dir)
    s2o = {p["slot_stamp"]: p["wav"] for p in plays}
    order = {p["wav"]: i for i, p in enumerate(plays)}
    LA, LB, LD = lines(a.a, s2o), lines(a.b, s2o), lines(a.d, s2o)
    A = collections.Counter((o, t) for o, t, *_ in LA)
    D = collections.Counter((o, t) for o, t, *_ in LD)
    Bc = collections.Counter((o, t) for o, t, *_ in LB)
    G = Bc - A
    texts_by_cycle = collections.defaultdict(set)          # text -> set of cycle indexes where ANY listener decoded it
    for L in (LA, LB, LD):
        for o, t, *_ in L:
            texts_by_cycle[t].add(order[o])
    dtxt = collections.defaultdict(set)
    atxt = collections.defaultdict(set)
    for o, t, *_ in LD: dtxt[t].add(order[o])
    for o, t, *_ in LA: atxt[t].add(order[o])
    seen = set()
    miss = collections.Counter()
    tab = collections.defaultdict(collections.Counter)
    for o, t, mark, snr, dt, f in LB:
        k = (o, t)
        if G[k] <= 0 or k in seen:
            continue
        seen.add(k)
        in_d = D[k] > 0
        grp = "G&daemon" if in_d else "G-only(not daemon)"
        i = order[o]
        prev = texts_by_cycle[t]
        recency = "prev1" if (i - 1) in prev else "prev2-4" if any((i - j) in prev for j in (2, 3, 4)) else "earlier" if any(x < i for x in prev) else "none-earlier"
        tab[grp]["mark:" + (mark or "none")] += 1
        tab[grp]["type:" + mtype(t, my)] += 1
        tab[grp]["snr:" + band(snr)] += 1
        tab[grp]["recency:" + recency] += 1
        xcprior_d = any((i - j) in dtxt[t] for j in (2, 4, 6))
        xcprior_a = any((i - j) in atxt[t] for j in (2, 4, 6))
        tab[grp]["xc_prior_in_daemon(30/60/90s)"+str(xcprior_d)] += 1
        tab[grp]["xc_prior_in_A(30/60/90s)"+str(xcprior_a)] += 1
        tab[grp]["xc_prior_daemon:"+str(xcprior_d)+"/mark:"+(mark or 'none')] += 1
        tab[grp]["n"] += 1
    res = {g: dict(sorted(c.items())) for g, c in tab.items()}
    print(json.dumps(res, indent=1))
    json.dump(res, open(a.out, "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
