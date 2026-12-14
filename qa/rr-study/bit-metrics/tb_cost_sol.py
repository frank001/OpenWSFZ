#!/usr/bin/env python3
"""TB-COST sol check (Architect message 2026-12-14, the Captain's "check sol with the latest decoder"): S40 only, BASE, on sol (AMD FX-8350, Linux).

  python tb_cost_sol.py pack      # WAV names + cycle list -> _qa-scratch/tb-cost/sol (171 WAVs, warm-up first)
  python tb_cost_sol.py score     # after S40-{rows,cycles,summary} are copied back into _qa-scratch/tb-cost/sol/out

Same harness and slice as Stage 2, published self-contained for linux-x64 over main 1704c58c, with the repository's linux-x64 libft8.so.
HK-037 / NFR-021: S40-rows.csv holds message text, lives under scratch folders and is read by code only. Output = counts and times.
"""
from __future__ import annotations

import csv
import json
import os
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import tb_cost_stage2 as T  # noqa: E402

S = T.S
SOL = os.path.join(T.SC, "tb-cost", "sol")
RUN, FOLDER, SELFILE, START, N, W_RECORDED = T.SLICES["S40"]
SO_PIN = "e30377df7c977c95898ce74100f987c887437be236a4f71d794d34fd7db15c33"


def cycles():
    sel = json.load(open(SELFILE))
    full = sel["runs"][RUN if RUN in sel["runs"] else list(sel["runs"])[0]]["FULL"]
    i = full.index(START)
    return full[i - 1], full[i:i + N]


def pack():
    warm, cyc = cycles()
    wav = os.path.join(SOL, "wav")
    os.makedirs(wav, exist_ok=True)
    for s in [warm] + cyc:
        shutil.copy2(os.path.join(T.ART, FOLDER, "owsfz", "wav", s + ".wav"), wav)
    with open(os.path.join(SOL, "names.txt"), "w", encoding="utf-8", newline="\n") as fh:
        fh.write("".join(s + ".wav\n" for s in [warm] + cyc))
    print(len(os.listdir(wav)), "WAVs")


def score():
    _warm, cyc_names = cycles()
    stamps = set(cyc_names)
    prefix = os.path.join(SOL, "out", "S40")
    assert T.sha(os.path.join(T.SC, "tb-cost", "pub-linux", "libft8.so")) == SO_PIN
    wsjtx = os.path.join(T.ART, FOLDER, "wsjt-x", "ALL.TXT")
    ws = {}
    for r in S.AC.parse_all_txt(wsjtx):
        if r["ts"] in stamps:
            ws.setdefault(r["ts"], set()).add(S.norm(r["message"]))
    with open(wsjtx, encoding="utf-8", errors="replace") as fh:
        w_rows = sum(line[:13] in stamps for line in fh)
    assert w_rows == W_RECORDED

    def load(p):
        seen = set()
        with open(p + "-rows.csv", encoding="utf-8") as fh:
            for line in fh:
                c = line.rstrip("\n").split("\t")
                if len(c) == 7 and c[0] in stamps:
                    seen.add((c[0], c[5]))
        with open(p + "-cycles.csv", newline="") as fh:
            rows = [c for c in csv.DictReader(fh) if c["stamp"] in stamps]
        assert len(rows) == N
        return seen, rows

    out = {}
    for name, p in (("station_pc", os.path.join(T.OUT, "S40")), ("sol", prefix)):
        seen, cyc = load(p)
        kv = dict(x.split("=") for x in open(p + "-summary.txt").read().split())
        col = lambda k: sorted(float(c[k]) for c in cyc)
        pct = lambda v, q: v[min(len(v) - 1, int(q * len(v)))]
        wall = col("wallMs")
        matched = sum(S.norm(m) in ws.get(st, set()) for st, m in seen)
        out[name] = {"cycles": N, "process_cpu_s_per_cycle": round(float(kv["processCpuS"]) / N, 3),
                     "decoder_cycle_stats_cpu_s_mean": round(sum(col("leanCpuMs")) / N / 1000, 3),
                     "wall_median_ms": round(pct(wall, 0.5)), "wall_p95_ms": round(pct(wall, 0.95)), "wall_max_ms": round(wall[-1]),
                     "abandoned_cycles": sum(int(c["abandoned"]) > 0 for c in cyc), "ours": len(seen), "matched": matched, "wsjtx": w_rows,
                     "rate_pct": round(100 * matched / w_rows, 3), "ours_only_pct": round(100 * (len(seen) - matched) / w_rows, 3)}
    a, b = load(os.path.join(T.OUT, "S40"))[0], load(prefix)[0]
    out["decodes_sol_against_station_pc"] = {"both": len(a & b), "only_station_pc": len(a - b), "only_sol": len(b - a)}
    out["libft8_so_sha256"], out["script_sha256"] = SO_PIN, T.sha(os.path.abspath(__file__))
    with open(os.path.join(HERE, "tb_cost_sol.json"), "w", encoding="utf-8") as fh:
        json.dump(out, fh, indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    {"pack": pack, "score": score}[sys.argv[1]]()
