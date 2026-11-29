#!/usr/bin/env python3
"""K2-LLR-LAB follow-up (Architect request 2026-11-28, HK-026 instrument check): (c) classic-proxy tier A on ORIG and ORES; (d) decode-free tone presence with the TRUE tones.
(d) for each target: over the 99 positions around WSJT-X's position, X[79,8] from the Python reference; per position the mean over the 79 symbols of the true tone's energy fraction
|X[s,tone_s]|^2 / sum_t |X[s,t]|^2, and the share of symbols whose argmax tone is the true tone. The best position by the mean fraction is reported (oracle sync). Chance level = 0.125.
HK-037: the tones come from cycle_info() (text encoded and dropped); numbers only are written.   python -I k2_llr_lab3.py --run [--workers 14]"""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import json
import sys
import time
from concurrent.futures import ProcessPoolExecutor

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import k2_llr_lab2 as M  # noqa: E402

L = M.L
SYNC = [(0, 7), (36, 43), (72, 79)]


def tone_presence(P, tones, cf, ct):
    tones = np.frombuffer(tones, dtype=np.uint8).astype(int)
    best = None
    for df in M.SEARCH_DF:
        for dt in M.SEARCH_DT:
            X = P.X(cf + df, ct + dt)
            E = np.abs(X) ** 2
            frac = E[np.arange(79), tones] / np.maximum(E.sum(axis=1), 1e-30)
            m = float(frac.mean())
            if best is None or m > best[0]:
                best = (m, float((np.argmax(E, axis=1) == tones).mean()), float(df), float(dt), float(np.median(frac)))
    return best


def work3(task):
    kind, rec, wav_dir, cyc = task
    if "dec" not in L._G:
        M._init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    off = rec.get("off", 0.68)
    me = next((d for d in cyc if d["idx"] == rec.get("j")), None) if kind != "NOISE" else None
    truth = (me["payload"], me["rr73"]) if (me is not None and me["payload"] is not None) else None
    others = [(d["payload"], d["rr73"], abs(d["f"] - me["f"])) for d in cyc if me is not None and d["idx"] != rec["j"] and d["payload"] is not None]
    ctx = M.Ctx(truth, others, kind == "NOISE")
    out = {"kind": kind, "slice": rec["slice"], "has_truth": truth is not None}
    for k in ("snr", "ddf", "n_snr"):
        if k in rec:
            out[k] = rec[k]
    conds = {"ORIG": pcm}
    if kind == "NOISE":
        fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and abs(d["f"] - rec["f"]) <= M.ORES_HZ]
    else:
        fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= M.ORES_HZ]
    conds["ORES"] = M.residual(pcm, fits)
    for cond, pc in conds.items():
        cl = M._classic(pc, rec["f"], rec["t"])
        fam = M.Fam()
        if cl is not None:
            M.attempt(fam, ctx, cl, None)
        out[cond + "|classicA"] = {"bp": fam.bp, "osd": fam.osd}
        if me is not None and me["tones"] is not None:
            out[cond + "|presence"] = tone_presence(M.Pos(pc), me["tones"], rec["ws_f"], rec["ws_t"])
    return out


def main():
    os.makedirs(M.OUT, exist_ok=True)
    drawn, info = M.population()
    dec = L.LdpcDecodeLLRs(L.DLL, verify=True, expected_sha256=L.DLL_PIN, expected_shim_version=L._shim(), check_version=True)
    tasks = []
    for kind in ("K2", "ISO", "DEC", "NOISE"):
        for name in L.EXPECT_K2:
            part = [r for r in drawn[kind] if r["slice"] == name]
            if not part:
                continue
            allp = os.path.join(M.sp.ART, M.sp.SL[name][1], "wsjt-x", "ALL.TXT")
            ci = M.cycle_info(allp, {r["stamp"] for r in part}, dec)
            tasks += [(kind, r, info[name]["wav_dir"], ci[r["stamp"]]) for r in part]
    t0 = time.time()
    with ProcessPoolExecutor(int(sys.argv[sys.argv.index("--workers") + 1]) if "--workers" in sys.argv else 14) as ex:
        res = list(ex.map(work3, tasks, chunksize=2))
    json.dump(res, open(os.path.join(M.OUT, "stage3_rows.json"), "w"))
    print("targets", len(res), "wall_s", round(time.time() - t0, 1))


if __name__ == "__main__":
    main()
