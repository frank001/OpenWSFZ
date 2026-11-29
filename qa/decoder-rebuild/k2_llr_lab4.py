#!/usr/bin/env python3
"""K2-LLR-LAB instrument check (HK-026): is ORES a clean oracle? For each K2 target, N's true-tone presence at N's OWN WSJT-X position (best of the 99-position search) on ORIG and ORES.
A clean removal drives N's hit share to chance (0.125). Numbers only (tones held in memory from cycle_info).  python -I k2_llr_lab4.py"""
from __future__ import annotations
import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import json, statistics, sys, time
from concurrent.futures import ProcessPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import k2_llr_lab2 as M
import k2_llr_lab3 as K3
L = M.L


def work4(task):
    rec, wav_dir, cyc = task
    if "dec" not in L._G:
        M._init2()
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    off = rec["off"]
    me = next((d for d in cyc if d["idx"] == rec["j"]), None)
    nn = [d for d in cyc if d["idx"] != rec["j"] and d["tones"] is not None and abs(d["f"] - rec["n_f"]) < 1.0 and abs(d["dt"] + off - rec["n_t"]) < 0.05]
    out = {"snr": rec["snr"], "n_snr": rec["n_snr"], "ddf": rec["ddf"], "has_n": bool(nn)}
    if not nn or me is None:
        return out
    fits = [(d["tones"], d["dt"] + off, float(d["f"])) for d in cyc if d["tones"] is not None and d["idx"] != rec["j"] and abs(d["f"] - rec["ws_f"]) <= M.ORES_HZ]
    res = M.residual(pcm, fits)
    n = nn[0]
    for cond, pc in (("ORIG", pcm), ("ORES", res)):
        out[cond + "_N"] = K3.tone_presence(M.Pos(pc), n["tones"], float(n["f"]), n["dt"] + off)
    return out


def main():
    drawn, info = M.population()
    dec = L.LdpcDecodeLLRs(L.DLL, verify=True, expected_sha256=L.DLL_PIN, expected_shim_version=L._shim(), check_version=True)
    tasks = []
    for name in L.EXPECT_K2:
        part = [r for r in drawn["K2"] if r["slice"] == name]
        ci = M.cycle_info(os.path.join(M.sp.ART, M.sp.SL[name][1], "wsjt-x", "ALL.TXT"), {r["stamp"] for r in part}, dec)
        tasks += [(r, info[name]["wav_dir"], ci[r["stamp"]]) for r in part]
    with ProcessPoolExecutor(14) as ex:
        res = list(ex.map(work4, tasks, chunksize=2))
    json.dump(res, open(os.path.join(M.OUT, "stage4_rows.json"), "w"))
    v = [r for r in res if "ORES_N" in r]
    q = lambda xs, p: sorted(xs)[int(p * (len(xs) - 1))]
    print("K2 targets", len(res), "with N packable and found", len(v))
    for cond in ("ORIG", "ORES"):
        h = [r[cond + "_N"][1] for r in v]; e = [r[cond + "_N"][0] for r in v]
        print(cond, "N hit share p10/p50/p90", round(q(h, .1), 2), round(q(h, .5), 2), round(q(h, .9), 2), "| N energy fraction median", round(statistics.median(e), 2))
    print("N removed to near chance (ORES hit share < 0.25):", round(100 * sum(1 for r in v if r["ORES_N"][1] < 0.25) / len(v), 1), "%")
    for lo, hi, nm in ((0, 3.2, "<3.2"), (3.2, 12.5, "3.2-12.5"), (12.5, 50.1, "12.5-50")):
        w = [r for r in v if lo <= r["ddf"] < hi]
        if w:
            print("ddf", nm, "n", len(w), "N ORES hit share median", round(statistics.median(r["ORES_N"][1] for r in w), 2), "share<0.25", round(100 * sum(1 for r in w if r["ORES_N"][1] < 0.25) / len(w), 1), "%")


if __name__ == "__main__":
    main()
