#!/usr/bin/env python3
"""FG-LOSS part 2 (Architect request 2026-11-29): is the START POSITION the cause of the 46 round-0 L-TRIED losses?
For each round-0 L-TRIED decode (fg_loss_rows.json, original audio) run native tier B (ft8_coherent_fallback_sets_at: V3 then the 4-set walk, as lean runs it) from three kinds of start:
  (i)   xn's candidate position (where xn decoded it);
  (ii)  fgF's nearest failed candidate (kept, round 0, failed, within 3.2 Hz / 0.16 s of (i), nearest in frequency, as fg_loss.py chose it);
  (iii) fgF's other kept round-0 candidates within that tolerance.
Per start: RESCUED (CRC-valid and the payload equals WSJT-X's; boolean computed inside, HK-037), the estimate's landing (start + est) relative to (i), and whether the estimate hit the +-2 Hz / +-0.12 s edge.
Run with fgF's binary (pin 0ef023d5, as lean runs it today) and, as a reference, with xn's binary (pin fa0b96c1).   python -I fg_loss_tierb.py [--workers 14]"""
from __future__ import annotations

import os
os.environ.setdefault("OMP_NUM_THREADS", "1")
import argparse
import ctypes as C
import json
import statistics
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import k2_llr_lab2 as M  # noqa: E402
import fg_loss as FG  # noqa: E402
L, sp = M.L, M.L.sp

DLLS = {"fgF": (os.path.join(sp.SC, "lc-base", "bin_fg", "libft8.dll"), "0ef023d55a381db9d" ), "xn": (os.path.join(sp.SC, "lc-base", "bin_xn", "libft8.dll"), "fa0b96c1c8a220b3")}
EDGE_HZ, EDGE_S = 2.0, 0.12
_S = {}


def _sha(p):
    return L.CG.file_sha256(p)


def init(tag):
    if _S.get("tag") == tag:
        return
    path, pre = DLLS[tag]
    sha = _sha(path)
    assert sha.startswith(pre.strip()[:16]), (tag, sha)
    shim = C.CDLL(path)
    shim.ft8_lib_version_check.restype = C.c_int
    dec = L.LdpcDecodeLLRs(path, verify=True, expected_sha256=sha, expected_shim_version=shim.ft8_lib_version_check(), check_version=True)
    dec.dll.ft8_set_decode_params(10, 0.10, 24)
    dec.dll.ft8_set_osd_sign_fix(1)
    d = dec.dll
    fp, dp = C.POINTER(C.c_float), C.POINTER(C.c_double)
    d.ft8_coherent_fallback_sets_at.restype = C.c_int
    d.ft8_coherent_fallback_sets_at.argtypes = [fp, C.c_int, C.c_double, C.c_double, C.c_int, C.POINTER(L.B1.SetsResult), dp]
    L._G.clear()
    L._G.update({"dec": dec, "dll": d, "pcm": {}})
    _S["tag"] = tag


def work(task):
    tag, rec, starts, truth = task
    init(tag)
    wav_dir = os.path.join(sp.ART, sp.SL[rec["slice"]][1], "owsfz", "wav")
    pcm = L.load_pcm(wav_dir, rec["stamp"])
    xf, xt = rec["pos"]
    out = []
    for kind, f, t in starts:
        r = L.l1(pcm, f, t, truth)
        if r.get("fault"):
            out.append({"kind": kind, "fault": 1})
            continue
        ef, et = f + r["est_df"] - xf, t + r["est_dt"] - xt
        out.append({"kind": kind, "fault": 0, "rescued": bool(r.get("any_text")), "crc_any": bool(r["any_crc"]), "v3_text": bool(r.get("v3_text")), "edge": bool(r["edge"]),
                    "start_off": [f - xf, t - xt], "est_rel_xn": [ef, et], "est": [r["est_df"], r["est_dt"]]})
    return {"slice": rec["slice"], "stamp": rec["stamp"], "j": rec["j"], "tag": tag, "starts": out}


def q(v, p):
    v = sorted(v)
    return round(v[int(p * (len(v) - 1))], 3) if v else None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--workers", type=int, default=14)
    ap.add_argument("--tags", default="fgF,xn")
    a = ap.parse_args()
    rows = json.load(open(os.path.join(FG.OUT, "fg_loss_rows.json")))
    sel = [r for r in rows if r["cls"] == "L-TRIED" and r["xn_round"] == 0]
    assert len(sel) == 46, len(sel)
    # fgF's candidate rows, as fg_loss.py chose them
    cyc, runs = {}, {}
    for name, n in FG.SLICES:
        runs[name] = FG.load_run("fgF", name, n)
    dec0 = L.LdpcDecodeLLRs(DLLS["fgF"][0], verify=True, expected_sha256=_sha(DLLS["fgF"][0]), expected_shim_version=C.CDLL(DLLS["fgF"][0]).ft8_lib_version_check(), check_version=True)
    tasks = []
    for name, _n in FG.SLICES:
        part = [r for r in sel if r["slice"] == name]
        if not part:
            continue
        allp = os.path.join(sp.ART, sp.SL[name][1], "wsjt-x", "ALL.TXT")
        ci = M.cycle_info(allp, {r["stamp"] for r in part}, dec0)
        for r in part:
            pf, pt = r["pos"]
            frows = [x for x in runs[name]["prb"].get(r["stamp"], []) if x[sp.R_KIND] == sp.KIND_CAND and x[sp.R_KEPT] == 1 and x[sp.R_ROUND] == 0 and FG.near(x[sp.R_F], x[sp.R_T], pf, pt)]
            failed = [x for x in frows if x[sp.R_OUT] in sp.FAILED]
            assert failed, "round-0 L-TRIED without a kept failed candidate"
            nearest = min(failed, key=lambda x: (abs(x[sp.R_F] - pf), 0))
            others = [x for x in frows if x is not nearest]
            starts = [("i_xn", pf, pt), ("ii_fgF_nearest_failed", nearest[sp.R_F], nearest[sp.R_T])] + [("iii_fgF_other", x[sp.R_F], x[sp.R_T]) for x in others]
            me = next(d for d in ci[r["stamp"]] if d["idx"] == r["j"])
            truth = (me["payload"], me["rr73"]) if me["payload"] is not None else None
            for tag in a.tags.split(","):
                tasks.append((tag, r, starts, truth))
    tasks.sort(key=lambda t: t[0])
    with ProcessPoolExecutor(a.workers) as ex:
        res = list(ex.map(work, tasks, chunksize=1))
    json.dump(res, open(os.path.join(FG.OUT, "fg_loss_tierb_rows_%s.json" % a.tags.replace(",", "_")), "w"))
    rep = {"n_targets": len(sel)}
    for tag in a.tags.split(","):
        rr = [x for x in res if x["tag"] == tag]
        per = {}
        for kind in ("i_xn", "ii_fgF_nearest_failed", "iii_fgF_other"):
            v = [s for x in rr for s in x["starts"] if s["kind"] == kind and not s["fault"]]
            if not v:
                per[kind] = {"n_starts": 0}
                continue
            tg = {}
            for x in rr:
                for s in x["starts"]:
                    if s["kind"] == kind and not s["fault"]:
                        tg.setdefault((x["slice"], x["stamp"], x["j"]), []).append(s["rescued"])
            per[kind] = {"n_starts": len(v), "n_targets": len(tg), "rescued_starts": sum(1 for s in v if s["rescued"]), "rescued_targets_any": sum(1 for t in tg.values() if any(t)),
                         "crc_other_text": sum(1 for s in v if s["crc_any"] and not s["rescued"]),
                         "edge": sum(1 for s in v if s["edge"]),
                         "start_off_dF_abs_med_p90": [q([abs(s["start_off"][0]) for s in v], .5), q([abs(s["start_off"][0]) for s in v], .9)],
                         "start_off_dt_abs_med_p90": [q([abs(s["start_off"][1]) for s in v], .5), q([abs(s["start_off"][1]) for s in v], .9)],
                         "est_rel_xn_dF": {"median": q([s["est_rel_xn"][0] for s in v], .5), "p10": q([s["est_rel_xn"][0] for s in v], .1), "p90": q([s["est_rel_xn"][0] for s in v], .9),
                                           "abs_median": q([abs(s["est_rel_xn"][0]) for s in v], .5)},
                         "est_rel_xn_dt": {"median": q([s["est_rel_xn"][1] for s in v], .5), "p10": q([s["est_rel_xn"][1] for s in v], .1), "p90": q([s["est_rel_xn"][1] for s in v], .9),
                                           "abs_median": q([abs(s["est_rel_xn"][1]) for s in v], .5)},
                         "est_within_0.5Hz_0.02s_of_xn": sum(1 for s in v if abs(s["est_rel_xn"][0]) <= 0.5 and abs(s["est_rel_xn"][1]) <= 0.02),
                         "est_own_df_abs_median": q([abs(s["est"][0]) for s in v], .5), "est_own_dt_abs_median": q([abs(s["est"][1]) for s in v], .5)}
        rep[tag] = per
    json.dump(rep, open(os.path.join(FG.OUT, "fg_loss_tierb_%s.json" % a.tags.replace(",", "_")), "w"), indent=1)
    print(json.dumps(rep, indent=1))


if __name__ == "__main__":
    main()
