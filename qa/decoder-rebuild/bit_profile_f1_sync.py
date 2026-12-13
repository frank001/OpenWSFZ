#!/usr/bin/env python3
"""F1 follow-up (post-hoc, after seeing that the damaged windows sit at the start): the three Costas sync blocks (frame symbols 0-6, 36-42, 72-78) are known in every message
and are not chosen by any error. A block is "down" when its own-tone median dB is below the best of the other two by more than the P95 of that same shortfall on the decodable
controls (CW, E <= 4). Numbers only (HK-037)."""
import collections
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bit_profile as B  # noqa: E402
import bit_profile_f1 as F  # noqa: E402

COSTAS = [3, 1, 4, 0, 6, 5, 2]                       # kFT8_Costas_pattern
STARTS = (0, 36, 72)


def blocks_db(wf, f, t):
    blocks, tosr, fosr, bins = wf.shape
    fo, fs = divmod(int(round((f * B.SYMBOL_S - int(B.F_MIN_HZ * B.SYMBOL_S)) * fosr)), fosr)
    to, ts = divmod(int(round(t / B.SYMBOL_S * tosr)), tosr)
    out, floor = [], []
    for s0 in STARTS:
        own = [float(wf[to + s0 + i, ts, fs, fo + c]) * 0.5 - 120.0 for i, c in enumerate(COSTAS) if 0 <= to + s0 + i < blocks]
        fl = [float(np.median(wf[to + s0 + i, ts, fs])) * 0.5 - 120.0 for i in range(7) if 0 <= to + s0 + i < blocks]
        out.append(float(np.median(own)) if len(own) >= 4 else None)
        floor.append(float(np.median(fl)) if fl else None)
    return out, floor


def main():
    saved = {r["i"]: r for r in json.load(open(os.path.join(B.OUT, "rows-v2.json")))}
    rows, _ = B.load_population()
    rows.sort(key=lambda r: r["stamp"])
    th = json.load(open(os.path.join(B.OUT, "summary-v2.json")))["thresholds"]
    res = collections.defaultdict(list)
    last = wf = None
    for r in rows:
        s = saved[r["i"]]
        clean = r["set"] == "CW" and s["E"] <= F.CLEAN_E
        if not clean and not (r["set"] == "TW" and s["group"] == "G5"):
            continue
        if r["stamp"] != last:
            last, wf = r["stamp"], B.waterfall(B.read_wav(r["stamp"]))
        f, t = r["f"] + s["df"] * B.STEP_HZ, r["t"] + s["dt"] * B.STEP_S
        group = "CW clean"
        if not clean:
            cws = [np.array(c, dtype=bool) for c in r["cws"]]
            e, k, wrong = B.errors(B.extract(wf, f, t), cws)
            per = wrong.reshape(B.DATA_SYMS, 3).sum(axis=1)
            cls = B.classify_row(dict(s, Bnull95=F.symbol_null_p95(per, e, B.SEED_BNULL + r["i"]) if e >= B.MIN_E_PROFILE else None), th)
            c = np.concatenate(([0], np.cumsum(per)))
            start = int(np.argmax(c[F.WIN:] - c[:-F.WIN]))
            group = "G5 " + ("BURST " + ("window first" if start <= 7 else "window last" if start >= 36 else "window middle") if cls == "BURST" else cls)
        own, floor = blocks_db(wf, f, t)
        have = [v for v in own if v is not None]
        short = [None if v is None else max(have) - v for v in own]
        res[group].append({"short": short, "floor": floor, "wdt": r["wdt"]})

    cut = [B.pct([x["short"][j] for x in res["CW clean"] if x["short"][j] is not None], .95) for j in range(3)]
    out = {"cut_dB": cut, "groups": {}}
    for g, v in sorted(res.items()):
        pat = collections.Counter()
        for x in v:
            down = tuple(name for j, name in enumerate(("first", "middle", "last")) if x["short"][j] is None or x["short"][j] > cut[j])
            pat["+".join(down) or "none"] += 1
        out["groups"][g] = {"n": len(v), "sync_blocks_down": dict(pat),
                            "shortfall_median_dB": [B.pct([x["short"][j] for x in v if x["short"][j] is not None], .5) for j in range(3)],
                            "wsjtx_dt_median": B.pct([x["wdt"] for x in v if x["wdt"] is not None], .5)}
    json.dump(out, open(os.path.join(B.OUT, "f1-sync-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
