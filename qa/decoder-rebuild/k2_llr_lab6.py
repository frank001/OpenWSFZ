#!/usr/bin/env python3
"""K2-LLR-LAB §8.9 (Architect request 2026-11-29, HK-018 / HK-026): on ORES+, is T's I/S what is LEFT of N's own fit (lean's fit quality, buildable) or signals nobody decoded?
Per K2 (and DEC against its nearest neighbour):
  1. N's residual presence on ORES (tone_presence at N's own WSJT-X position, hit share; K3) and on ORIG;
  2. N-attribution on T's symbols with O_k > S_k: share whose strongest OFF-tone bin (T's frame, 8 bins at 6.25 Hz from T's best oracle position) is the bin of N's true tone at that symbol index,
     with the chance level for that share given |dF| (1/7 where N's bin falls among T's 7 off-tone bins, else 0). On ORIG and on ORES+.
Same populations, same ORES / ORES+ audio as stage 5.  Numbers only (HK-037).
  python -I k2_llr_lab6.py --run [--workers 14]  ->  OUT\\stage6_rows.json;  python -I k2_llr_lab6.py --report"""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import argparse
import json
import statistics
import sys
import time
from collections import defaultdict
from concurrent.futures import ProcessPoolExecutor

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import k2_llr_lab5 as K  # noqa: E402
import k2_llr_lab3 as K3  # noqa: E402

M, L = K.M, K.L
OUT = K.OUT
PRES_CUT = 0.25                                  # N "at chance": ORES hit share below this (stage 1 / §7 convention; chance 0.125)
DF_BANDS = (("<3.2", 0, 3.2), ("3.2-6.4", 3.2, 6.4), ("6.4-12.5", 6.4, 12.5), ("12.5-25", 12.5, 25), ("25-50", 25, 50.01))
assert PRES_CUT == 0.25 and len(DF_BANDS) == 5


def attribution(P, tn_b, n_tones_b, ws_f, ws_t, n_f, n_t):
    """-> dict: n_gt (symbols with O > S), hits, chance_sum, plus T's position offsets."""
    tn = np.frombuffer(tn_b, dtype=np.uint8).astype(int)
    nt = np.frombuffer(n_tones_b, dtype=np.uint8).astype(int)
    E, df, dt, _m = K.best_E(P, tn, ws_f, ws_t)
    S, O = K.split_SO(E, tn)
    fT, tT = ws_f + df, ws_t + dt
    hits = chance = ngt = 0
    for k in np.nonzero(O > S)[0]:
        row = E[k].copy()
        row[tn[k]] = -1.0
        am = int(np.argmax(row))
        kn = int(np.floor((tT + 0.16 * k + 0.08 - n_t) / 0.16))      # N's symbol index under T's k-th symbol window (mid-symbol rule); T and N need not be time-aligned
        ngt += 1
        if not (0 <= kn < 79):
            continue                                                  # N is not transmitting under that window: no hit possible, chance 0
        b = int(round((n_f + 6.25 * nt[kn] - fT) / 6.25))
        if 0 <= b <= 7 and b != tn[k]:
            chance += 1.0 / 7.0
            hits += int(am == b)
    return {"n_gt": ngt, "hits": hits, "chance": chance}


def work6(task):
    kind, rec, wav_dir, cyc, lean, delta, _x = task
    if "dec" not in L._G:
        M._init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    off = rec.get("off", 0.68)
    me = next((d for d in cyc if d["idx"] == rec["j"]), None)
    out = {"kind": kind, "slice": rec["slice"], "stamp": rec["stamp"], "j": rec["j"], "snr": rec["snr"], "has_tones": bool(me is not None and me["tones"] is not None), "has_n": False}
    if not out["has_tones"]:
        return out
    if kind == "K2":
        nn = [d for d in cyc if d["idx"] != rec["j"] and d["tones"] is not None and abs(d["f"] - rec["n_f"]) < 1.0 and abs(d["dt"] + off - rec["n_t"]) < 0.05]
    else:
        cand = [d for d in cyc if d["idx"] != rec["j"] and d["tones"] is not None and abs(d["f"] - me["f"]) <= 50]
        nn = [min(cand, key=lambda d: abs(d["f"] - me["f"]))] if cand else []
    if not nn:
        return out
    n = nn[0]
    out["has_n"] = True
    out["dF"] = abs(float(n["f"]) - float(me["f"]))
    fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= M.ORES_HZ]
    extras, _u = K.extras_for(rec, kind, me, cyc, lean, delta, off)
    res = M.residual(pcm, fits)
    resp = M.residual(pcm, fits + extras)
    out["pres_ORIG"] = K3.tone_presence(M.Pos(pcm), n["tones"], float(n["f"]), n["dt"] + off)[1]
    out["pres_ORES"] = K3.tone_presence(M.Pos(res), n["tones"], float(n["f"]), n["dt"] + off)[1]
    out["attr_ORIG"] = attribution(M.Pos(pcm), me["tones"], n["tones"], rec["ws_f"], rec["ws_t"], float(n["f"]), n["dt"] + off)
    out["attr_ORES+"] = attribution(M.Pos(resp), me["tones"], n["tones"], rec["ws_f"], rec["ws_t"], float(n["f"]), n["dt"] + off)
    return out


def run(a):
    drawn, info = M.population()
    dec = L.LdpcDecodeLLRs(L.DLL, verify=True, expected_sha256=L.DLL_PIN, expected_shim_version=L._shim(), check_version=True)
    drawn = {k: (v if k in ("K2", "DEC") else []) for k, v in drawn.items()}
    tasks, _meta = K.build_tasks(drawn, info, dec, False)
    t0 = time.time()
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work6, tasks, chunksize=2))
    json.dump({"rows": res, "wall_s": time.time() - t0}, open(os.path.join(OUT, "stage6_rows.json"), "w"))
    print("targets", len(res), "wall_s", round(time.time() - t0, 1))


# --------------------------------------------------------------------------------------------- report
def dband(d):
    for nm, lo, hi in DF_BANDS:
        if lo <= d < hi:
            return nm
    return None


def report():
    R6 = json.load(open(os.path.join(OUT, "stage6_rows.json")))
    R5 = json.load(open(os.path.join(OUT, "stage5_rows.json")))["rows"]
    rep5 = json.load(open(os.path.join(OUT, "stage5_report.json")))
    const = {k: v["const_dB"] for k, v in rep5["checks"]["C8"]["const_by_slice"].items()}
    I90, s50 = rep5["I90_DEC_ORES+"], rep5["S50"]["value_dB"]
    r5 = {(r["kind"], r["slice"], r["stamp"], r["j"]): r for r in R5 if r["kind"] in ("K2", "DEC")}
    rows = []
    for r in R6["rows"]:
        s5 = r5[(r["kind"], r["slice"], r["stamp"], r["j"])]
        r["complete"] = s5["ores_fits"] == s5["ores_neigh_total"]
        m = s5.get("m|ORES+")
        if m is None:
            r["cls"] = None
            continue
        sm = None if m["snr_raw"] is None else m["snr_raw"] - const[r["slice"]]
        b = K.band_of(r["snr"])
        r["IS"] = m["IS"]
        r["cls"] = "WEAK" if (sm is None or sm < s50) else ("INTERFERED" if (m["IS"] is not None and m["IS"] > I90[b]) else "NEITHER")
        rows.append(r)
    out = {"n_rows": len(R6["rows"]), "wall_s": R6["wall_s"]}

    def split_table(sel):
        res = {}
        groups = (("all_with_N", lambda r: r["has_n"]), ("N<0.25", lambda r: r["has_n"] and r["pres_ORES"] < PRES_CUT), ("N>=0.25", lambda r: r["has_n"] and r["pres_ORES"] >= PRES_CUT))
        for gname, gp in groups:
            for bname in ("ALL",) + tuple(x[0] for x in DF_BANDS):
                v = [r for r in sel if gp(r) and (bname == "ALL" or dband(r["dF"]) == bname)]
                cl = [r for r in v if r["cls"] in ("WEAK", "INTERFERED", "NEITHER")]
                isv = sorted(r["IS"] for r in cl if r["IS"] is not None)
                res["%s|%s" % (gname, bname)] = {"n": len(v), "n_classified": len(cl), "INTERFERED": sum(1 for r in cl if r["cls"] == "INTERFERED"),
                                                 "INTERFERED_share": round(sum(1 for r in cl if r["cls"] == "INTERFERED") / len(cl), 3) if cl else None,
                                                 "IS_median": round(isv[len(isv) // 2], 2) if isv else None}
        return res

    def attr_table(sel, cond):
        res = {}
        groups = (("all_with_N", lambda r: True), ("N<0.25", lambda r: r["pres_ORES"] < PRES_CUT), ("N>=0.25", lambda r: r["pres_ORES"] >= PRES_CUT), ("INTERFERED", lambda r: r["cls"] == "INTERFERED"),
                  ("INTERFERED&N<0.25", lambda r: r["cls"] == "INTERFERED" and r["pres_ORES"] < PRES_CUT))
        for gname, gp in groups:
            for bname in ("ALL",) + tuple(x[0] for x in DF_BANDS):
                v = [r for r in sel if r["has_n"] and gp(r) and (bname == "ALL" or dband(r["dF"]) == bname)]
                ngt = sum(r["attr_" + cond]["n_gt"] for r in v)
                h = sum(r["attr_" + cond]["hits"] for r in v)
                c = sum(r["attr_" + cond]["chance"] for r in v)
                res["%s|%s" % (gname, bname)] = {"targets": len(v), "symbols_O>S": ngt, "observed_share": round(h / ngt, 4) if ngt else None, "chance_share": round(c / ngt, 4) if ngt else None,
                                                 "ratio": round(h / c, 2) if c > 1e-9 else None}
        return res

    for scope, pred in (("ge-10_complete", lambda r: r["snr"] >= -10 and r["complete"]), ("all_bands_complete", lambda r: r["complete"])):
        k2 = [r for r in rows if r["kind"] == "K2" and pred(r)]
        dc = [r for r in rows if r["kind"] == "DEC" and pred(r)]
        out[scope] = {"K2_n": len(k2), "K2_no_N_or_tones": sum(1 for r in R6["rows"] if r["kind"] == "K2" and (r["snr"] >= -10 or scope.startswith("all")) and not r["has_n"]),
                      "I/S_INTERFERED_by_N_presence_and_dF": split_table(k2),
                      "attribution_ORES+_K2": attr_table(k2, "ORES+"), "attribution_ORIG_K2": attr_table(k2, "ORIG"),
                      "DEC_n": len(dc), "DEC_split": split_table(dc), "attribution_ORES+_DEC": attr_table(dc, "ORES+"), "attribution_ORIG_DEC": attr_table(dc, "ORIG")}
    json.dump(out, open(os.path.join(OUT, "stage6_report.json"), "w"), indent=1)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--report", action="store_true")
    ap.add_argument("--workers", type=int, default=14)
    a = ap.parse_args()
    if a.run:
        run(a)
    if a.report:
        report()


if __name__ == "__main__":
    main()
