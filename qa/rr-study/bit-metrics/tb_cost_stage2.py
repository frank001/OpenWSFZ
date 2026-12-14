#!/usr/bin/env python3
"""TB-COST Stage 2 (Architect spec 2026-12-14-1457 section 2): BASE only, S40 / H40 / H20, current main with its defaults.

  python tb_cost_stage2.py

Harness: _qa-scratch/tb-cost/harness (the OSD-WEAK replay harness, unchanged except it is built over main 1704c58c; 2-line StatsSink scratch patch, never
committed). It drives Ft8Decoder.DecodeStagedAsync with the station's decoder settings, osdWeak "on" (today's default), 16 threads, effort normal.
Same slices, warm-up cycle and WAVs as the FINE-GRID replay (lc_base_run.py); CPU-s per cycle = process CPU time / slice cycles, as then.
HK-037 / NFR-021: <slice>-rows.csv holds message text, lives under _qa-scratch and is read by code only. Output = counts and times.
"""
from __future__ import annotations

import csv
import hashlib
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_study as S  # noqa: E402

SC = r"D:\Projects\claude\_qa-scratch"
ART = r"D:\Projects\claude\OpenWSFZ\artefacts"
OUT = SC + r"\tb-cost\runs"
BIN = SC + r"\tb-cost\harness\bin\Release\net10.0"
PIN = "5edbead34fa884dbeb83cee0f53b4d74822a00529ed74c920605aa7ae05d52e7"      # the v1.22 win-x64 libft8.dll
SLICES = {  # name: (run key, artefacts folder, selection file, start stamp or None, cycles, WSJT-X rows recorded in November)
    "S40": ("20261114_2312", "20261114_2312_endurance_run-gathered", SC + r"\xc-live-free\sel_full.json", "261115_072930", 170, 6773),
    "H40": ("20261028_2233", "20261028_2233_endurance_run-gathered", SC + r"\lc-base\sel_H40.json", None, 240, 8983),
    "H20": ("20260808_live_run_0016-8080", "20260808_live_run_0016-8080", SC + r"\lc-base\sel_H20.json", None, 240, 9154),
}
NOVEMBER = {"S40": (18.058, 90.285, 5.227, 2569), "H40": (16.874, 89.291, 8.316, 2414), "H20": (16.881, 86.88, 8.237, 2540)}  # cpu, rate, ours_only, last_p95
TARGET_CPU_S = 6.31
BUSY = ("openwsfz.daemon", "testhost", "msbuild", "vbcscompiler", "ft8.fitprobe", "jt9", "wsjtx")


def busy():
    out = subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower()
    return [n for n in BUSY if n in out]


def sha(p):
    with open(p, "rb") as fh:
        return hashlib.sha256(fh.read()).hexdigest()


def check_match_rule():
    """My matched rule (same cycle, same hash-normalised text) applied to November's S40 dump must reproduce its recorded ours and matched counts."""
    ws = {}
    for r in S.AC.parse_all_txt(os.path.join(ART, SLICES["S40"][1], "wsjt-x", "ALL.TXT")):
        ws.setdefault(r["ts"], set()).add(S.norm(r["message"]))
    seen, matched = set(), 0
    with open(SC + r"\lc-base\runs\fgF_S40_L_n170\nc.tsv", encoding="utf-8", errors="replace") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) >= 11 and (c[0], c[10]) not in seen:
                seen.add((c[0], c[10]))
                matched += S.norm(c[10]) in ws.get(c[0], set())
    return {"ours": len(seen), "matched_by_my_rule": matched, "recorded_ours": 6469, "recorded_matched": 6115}


def main():
    os.makedirs(OUT, exist_ok=True)
    out = {"match_rule_check": check_match_rule(), "libft8_sha256": sha(BIN + r"\libft8.dll"), "slices": {}}
    print("match rule", json.dumps(out["match_rule_check"]), flush=True)
    assert out["libft8_sha256"] == PIN
    for name, (run, folder, selfile, start, n, w_recorded) in SLICES.items():
        assert not busy(), "competing process running: %s" % busy()
        sel = json.load(open(selfile))
        key = run if run in sel["runs"] else list(sel["runs"])[0]
        full = sel["runs"][key]["FULL"]
        if start is None:
            warm, cycles = sel["runs"][key]["warmup"], full[:n]
        else:
            i = full.index(start)
            warm, cycles = full[i - 1], full[i:i + n]
        assert len(cycles) == n
        wavdir = os.path.join(ART, folder, "owsfz", "wav")
        lst = os.path.join(OUT, name + "-list.txt")
        with open(lst, "w", encoding="utf-8") as fh:
            fh.write("".join(os.path.join(wavdir, s + ".wav") + "\n" for s in [warm] + cycles))
        prefix = os.path.join(OUT, name)
        p = subprocess.run([BIN + r"\Ft8.FitProbe.exe", lst, prefix, "on"], capture_output=True, text=True)
        assert p.returncode == 0, p.returncode
        assert not busy(), "competing process appeared: %s" % busy()

        stamps = set(cycles)
        ws, w_rows = {}, 0
        for r in S.AC.parse_all_txt(os.path.join(ART, folder, "wsjt-x", "ALL.TXT")):
            if r["ts"] in stamps:
                ws.setdefault(r["ts"], set()).add(S.norm(r["message"]))
        with open(os.path.join(ART, folder, "wsjt-x", "ALL.TXT"), encoding="utf-8", errors="replace") as fh:
            w_rows = sum(line[:13] in stamps for line in fh)
        assert w_rows == w_recorded, (name, w_rows)
        seen = set()
        with open(prefix + "-rows.csv", encoding="utf-8") as fh:
            for line in fh:
                c = line.rstrip("\n").split("\t")
                if len(c) == 7 and c[0] in stamps:
                    seen.add((c[0], c[5]))
        matched = sum(S.norm(m) in ws.get(st, set()) for st, m in seen)
        with open(prefix + "-cycles.csv", newline="") as fh:
            cyc = [c for c in csv.DictReader(fh) if c["stamp"] in stamps]
        assert len(cyc) == n
        kv = dict(x.split("=") for x in open(prefix + "-summary.txt").read().split())
        col = lambda k: sorted(float(c[k]) for c in cyc)
        pct = lambda v, q: v[min(len(v) - 1, int(q * len(v)))]
        wall, lean = col("wallMs"), col("leanCpuMs")
        cpu = float(kv["processCpuS"]) / n
        out["slices"][name] = {"cycles": n, "process_cpu_s_per_cycle": round(cpu, 3), "decoder_cycle_stats_cpu_s_mean": round(sum(lean) / n / 1000, 3),
                               "last_p95_ms": round(pct(wall, 0.95)), "wall_median_ms": round(pct(wall, 0.5)), "wall_max_ms": round(wall[-1]),
                               "abandoned_cycles": sum(int(c["abandoned"]) > 0 for c in cyc), "ours": len(seen), "matched": matched, "wsjtx": w_rows,
                               "rate_pct": round(100 * matched / w_rows, 3), "ours_only_pct": round(100 * (len(seen) - matched) / w_rows, 3),
                               "within_target_6_31": cpu <= TARGET_CPU_S, "november_cpu_rate_oursonly_p95": NOVEMBER[name],
                               "harness_stdout": p.stdout.strip()}
        print(name, json.dumps(out["slices"][name]), flush=True)
    out["script_sha256"] = sha(os.path.abspath(__file__))
    with open(os.path.join(HERE, "tb_cost_stage2.json"), "w", encoding="utf-8") as fh:
        json.dump(out, fh, indent=1)


if __name__ == "__main__":
    main()
