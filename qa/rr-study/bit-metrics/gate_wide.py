#!/usr/bin/env python3
"""GATE-WIDE (Architect spec 2026-12-13-1434 with amendment 1, 7e0e79a1): a correct OSD on weak failed candidates, behind the shipped OSD-SEEN gate. Night 20261212_2351.

  python gate_wide.py run [--cycles N] [--workers W]   # W-AMP (P-WEAK, P-STRONG), W-COH (P-WEAK), V-SIGN; words to the scratch folder
  python gate_wide.py cpu [--n N]                      # single-process time per attempt
  python gate_wide.py flip [--workers W]               # amendment 2: V-SIGN's sign-flipped control
  python gate_wide.py report                           # C+, V-SIGN, C-GATE first (a failure stops), then the arms

Positions come from BIT-METRICS's probe.jsonl. W-AMP = ftz_test_osd_rescue (shipped library) on amp LLRs built from the shipped library's own waterfall;
W-COH = ftz_test_osd (shipped library) on the V3 LLRs that the REF library's ft8_coherent_fallback_sets_at returns.
The gate is replayed causally as OsdSeenGate does it, then IsPlausibleMessage. No build, no replay, no src/ or native/ change.
TEXTS: the REF library predates the DXpedition (0.1) and RTTY Roundup (3) message types the shipped decoder unpacks (shim 20260089/91), so words of those two
types get their text from the shipped decoder itself: each payload is synthesised as a clean signal and decoded by ftz_decode_cycle. No build.
HK-037 / NFR-021: texts are written only under _qa-scratch/gate-wide (outside git) and read by code only; stdout and the committed JSON carry counts.
"""
from __future__ import annotations

import argparse
import collections
import ctypes as C
import datetime
import json
import os
import random
import statistics
import sys
import time
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bm_report as R  # noqa: E402  (brings bm_study as S, call_check as CC, plausible(), judge_calls())
import call_check_grid as GR  # noqa: E402
import bit_profile as BP  # noqa: E402
import bit_profile_rescue as BPR  # noqa: E402

S, CC, B1 = R.S, R.CC, R.S.B1

OUT = r"D:\Projects\claude\_qa-scratch\gate-wide"
RESULTS = os.path.join(HERE, "..", "results", "2026-12-13-gate-wide")
BM_OUT = S.OUT
FLOOR = 14                                            # FTZ_START_RETRY_MIN_SCORE
SKIPPED_OUTCOMES = (8, 10, 16)                        # CQ_OK, DUP, QSO_OK: native OSD does not try these
N_WEAK, N_STRONG, N_B6, N_TIER4 = 190395, 22436, 3777, 10488
LIVE_PUBLISHED, LIVE_GATED_OUT = 468, 9742            # the live night's log totals
C_PLUS_MIN, V_SIGN_MIN, V_FLIP_MAX = 0.99, 0.90, 0.01            # V-SIGN as amendment 2 (set after seeing 94.3 %)
C_GATE_OVER_MAX, C_GATE_UNDER_MAX = 0.10, 47         # amendment 2: (a) share of admitted not in live ALL.TXT, (b) 10 % of the live 468
BAR_PP, BAR_RATIO = 0.26, 2.8
WINDOW = datetime.timedelta(minutes=60)               # OsdSeenGate.Window
HALF_HZ, HALF_S, MATCH_HZ = 10.0, 0.16, 10.0
TIER_OSD = 4
assert (BP.TIME_OSR, BP.FREQ_OSR, BP.WINDOW_LEN, BP.BP_ITERS) == (4, 4, 3840, 50)
assert (BAR_PP, BAR_RATIO, FLOOR, S.TIER_OSD) == (0.26, 2.8, 14, TIER_OSD)

_LIB = None


def shipped():
    global _LIB
    if _LIB is None:
        assert S.sha(S.SHIPPED) == S.SHIPPED_PIN, "shipped library differs from its pin"
        d = C.CDLL(S.SHIPPED)
        fp, u8 = C.POINTER(C.c_float), C.POINTER(C.c_uint8)
        d.ftz_test_osd.argtypes = [fp, u8]
        d.ftz_test_osd_rescue.argtypes = [fp, C.c_int, u8]
        d.ftz_test_waterfall.argtypes = [fp, C.c_int, C.c_int, C.c_int, C.c_int, u8, C.c_int, C.POINTER(C.c_int32)]
        _LIB = d
    return _LIB


def load_probe():
    probe = {}
    with open(os.path.join(BM_OUT, "probe.jsonl"), encoding="utf-8") as fh:
        for line in fh:
            r = json.loads(line)
            probe[r["stamp"]] = r
    return probe


def positions(p):
    """(weak, strong, b6) of one probe record; each (f, t, score)."""
    weak, strong, b6 = [], [], []
    for c in p["cands"]:
        if S.is_p_ows(c) and c["outcome"] not in SKIPPED_OUTCOMES:
            (strong if c["score"] >= FLOOR else weak).append((c["f"], c["t"], c["score"]))
        elif c["round"] == 0 and c["a"] != 1 and c["b"] == 6:
            b6.append((c["f"], c["t"], c["score"]))
    return weak, strong, b6


def waterfall(pcm):
    buf = (C.c_uint8 * BP.WF_CAP)()
    dims = (C.c_int32 * 4)()
    n = shipped().ftz_test_waterfall(S.pptr(pcm), len(pcm), BP.TIME_OSR, BP.FREQ_OSR, BP.WINDOW_LEN, buf, BP.WF_CAP, dims)
    assert n > 0, ("ftz_test_waterfall", n)
    return np.frombuffer(buf, dtype=np.uint8, count=n).reshape(tuple(dims)).copy()


def fptr(a):
    a = np.ascontiguousarray(a, dtype=np.float32)
    return a, a.ctypes.data_as(C.POINTER(C.c_float))


def amp_word(llr):
    """The whole rescue on one amp LLR vector -> the 12-byte a91 (payload only) or None."""
    llr, p = fptr(llr)
    pay = (C.c_uint8 * 10)()
    return bytes(pay) + b"\0\0" if shipped().ftz_test_osd_rescue(p, BP.BP_ITERS, pay) >= 0 else None


def osd_word(llr):
    """ftz_test_osd on one LLR vector -> the a91 or None. The OSD itself returns only CRC-14-valid, non-zero words; the library's BP+CRC check asserts it."""
    llr, p = fptr(llr)
    plain = (C.c_uint8 * 174)()
    if shipped().ftz_test_osd(p, plain) != 1:
        return None
    bits = np.frombuffer(plain, dtype=np.uint8).astype(np.float32)
    a91 = S.bp((bits * 2 - 1) * 5.0)
    assert a91 is not None and any(a91[:10]), "ftz_test_osd returned a word without a valid CRC"
    return a91


# ------------------------------------------------------------------------------------------------------------------ the shipped decoder's text for a payload
COSTAS = (3, 1, 4, 0, 6, 5, 2)
SYNTH_F0, SYNTH_DF, SYNTH_PER_CYCLE, SYNTH_AMP, SYNTH_NOISE, SYNTH_START = 300.0, 150.0, 16, 0.05, 0.001, 6000


def msg_type(a91):
    """(i3, n3) of a payload, as ftx_message_get_type reads them."""
    return (a91[9] >> 3) & 7, ((a91[8] << 2) & 4) | ((a91[9] >> 6) & 3)


def shipped_only_type(a91):
    i3, n3 = msg_type(a91)
    return i3 == 3 or (i3 == 0 and n3 == 1)


def tones_of(a91, gen):
    bits = [(a91[i // 8] >> (7 - i % 8)) & 1 for i in range(77)]
    cw = BP.codeword_from_payload(bits, gen)
    data = [BP.GRAY[cw[i] * 4 + cw[i + 1] * 2 + cw[i + 2]] for i in range(0, 174, 3)]
    return list(COSTAS) + data[:29] + list(COSTAS) + data[29:] + list(COSTAS)


def synth(signals, gen):
    """[(a91, freq)] -> one clean 15 s cycle, continuous-phase 8-FSK, with a faint seeded noise floor."""
    pcm = np.random.default_rng(1).normal(0.0, SYNTH_NOISE, 180000)
    for a91, f0 in signals:
        freqs = np.repeat([f0 + 6.25 * t for t in tones_of(a91, gen)], 1920)
        pcm[SYNTH_START:SYNTH_START + len(freqs)] += SYNTH_AMP * np.sin(2 * np.pi * np.cumsum(freqs) / 12000.0)
    pcm = pcm.astype(np.float32)
    return np.ascontiguousarray(pcm * np.float32(BP.PCM_TARGET_RMS / np.sqrt(np.mean(pcm.astype(np.float64) ** 2))), dtype=np.float32)


def shipped_texts(payloads):
    """{a91: the shipped decoder's text, or None when it returns none even for the payload alone}."""
    gen, dec = BP.load_generator(), S.Shipped(8)
    out = {}

    def decode(group):
        results, _c, _s = dec.decode(synth([(a, SYNTH_F0 + SYNTH_DF * i) for i, a in enumerate(group)], gen))
        for i, a in enumerate(group):
            near = [r["m"] for r in results if abs(r["f"] - (SYNTH_F0 + SYNTH_DF * i)) <= 3]
            if near:
                out[a] = near[0]

    todo = sorted(set(payloads))
    for k in range(0, len(todo), SYNTH_PER_CYCLE):
        decode(todo[k:k + SYNTH_PER_CYCLE])
    for a in [a for a in todo if a not in out]:
        decode([a])
        out.setdefault(a, None)
    return out


def sets_at(pcm, f, t):
    res = B1.SetsResult()
    raw = (C.c_double * (5 * 174))()
    rc = S.ref().ft8_coherent_fallback_sets_at(S.pptr(pcm), len(pcm), float(f), float(t), 0, C.byref(res), raw)
    assert rc == 0, ("reference tier B fault", rc)
    return res, np.ctypeslib.as_array(raw)[:174].astype(np.float32)


# ------------------------------------------------------------------------------------------------------------------ run
def work(task):
    stamp, weak, strong, b6 = task
    pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
    wf = waterfall(pcm)
    recs, n = [], collections.Counter()

    def amp(pos, f, t, score):
        n[f"AMP {pos}"] += 1
        llr = BPR.extract(wf, True, f, t)
        a91 = None if llr is None else amp_word(llr)
        if a91 is not None:
            recs.append({"arm": "AMP", "pos": pos, "stamp": stamp, "cf": f, "ct": t, "f": f, "t": t, "m": S.unpack(a91), "p": a91.hex()})

    for f, t, score in strong:
        amp("S", f, t, score)
    for f, t, score in weak:
        amp("W", f, t, score)
        n["COH W"] += 1
        res, v3 = sets_at(pcm, f, t)
        a91 = osd_word(v3)
        if a91 is not None:
            recs.append({"arm": "COH", "pos": "W", "stamp": stamp, "cf": f, "ct": t, "f": float(f + res.est_df_hz), "t": float(t + res.est_dt_s), "m": S.unpack(a91), "p": a91.hex()})
    for f, t, _score in b6:
        res, v3 = sets_at(pcm, f, t)
        if res.walk_set == 0:
            n["VSIGN positions"] += 1
            a91 = osd_word(v3)
            walk = bytes(res.walk_a91)
            n["VSIGN no word"] += a91 is None
            n["VSIGN same"] += a91 is not None and a91[:9] == walk[:9] and (a91[9] & 0xF8) == (walk[9] & 0xF8)    # the 77 payload bits
    n.update({"P-WEAK": len(weak), "P-STRONG": len(strong), "B6": len(b6)})
    return recs, n


def run(a):
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    info = json.load(open(os.path.join(BM_OUT, "run_info.json")))
    assert info["shipped_sha256"] == S.SHIPPED_PIN and info["flags"] == S.FLAGS, "probe.jsonl is not the pinned shipped probe"
    probe = load_probe()
    cycles = sorted(probe)
    assert cycles == S.cycle_list()
    if a.cycles and a.cycles < len(cycles):
        cycles = sorted(random.Random(S.SEED_CYCLES).sample(cycles, a.cycles))
    tasks = [(st, *positions(probe[st])) for st in cycles]
    total, words = collections.Counter(), []
    with ProcessPoolExecutor(a.workers) as ex:
        for i, (recs, n) in enumerate(ex.map(work, tasks, chunksize=1)):
            words += recs
            total.update(n)
            if i % 200 == 199:
                print(f"  {i + 1}/{len(tasks)} cycles  {time.time() - t0:.0f} s", flush=True)
    # texts for the two types the reference library cannot render, from the shipped decoder; a sample of the other types checks the route
    new_types = [bytes.fromhex(r["p"]) for r in words if shipped_only_type(bytes.fromhex(r["p"]))]
    control = {bytes.fromhex(r["p"]): r["m"] for r in words if r["m"] is not None and msg_type(bytes.fromhex(r["p"]))[0] in (1, 2, 4) and "<" not in r["m"]}
    sample = random.Random(S.SEED_CYCLES).sample(sorted(control), min(200, len(control)))
    texts = shipped_texts(new_types + sample)
    same = sum(texts[p] is not None and S.norm(texts[p]) == S.norm(control[p]) for p in sample)
    for r in words:
        p = bytes.fromhex(r["p"])
        if shipped_only_type(p):
            r["m"] = texts[p]
    total.update({"shipped-only type words": len(new_types), "shipped-only type payloads without text": sum(texts[p] is None for p in set(new_types)),
                  "route control": len(sample), "route control same text": same})
    with open(os.path.join(OUT, "words.jsonl"), "w", encoding="utf-8") as fh:
        fh.writelines(json.dumps(r) + "\n" for r in words)
    if len(cycles) == info["cycles"]:
        assert (total["P-WEAK"], total["P-STRONG"], total["B6"]) == (N_WEAK, N_STRONG, N_B6), dict(total)
    out = {"cycles": len(cycles), "cycles_in_night": info["cycles"], "counts": dict(total), "delta_s": info["delta_s"], "wall_s": round(time.time() - t0, 1), "workers": a.workers,
           "shipped_sha256": S.sha(S.SHIPPED), "ref_sha256": S.sha(S.REF), "probe_sha256": S.sha(os.path.join(BM_OUT, "probe.jsonl")),
           "words_sha256": S.sha(os.path.join(OUT, "words.jsonl")), "script_sha256": {f: S.sha(os.path.join(HERE, f)) for f in ("gate_wide.py", "bm_study.py", "bm_report.py")}}
    json.dump(out, open(os.path.join(OUT, "run_info.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


# ------------------------------------------------------------------------------------------------------------------ V-SIGN's flipped control (amendment 2)
def flip_work(task):
    stamp, b6 = task
    pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
    n = collections.Counter()
    for f, t, _score in b6:
        res, v3 = sets_at(pcm, f, t)
        if res.walk_set == 0:
            a91 = osd_word(-v3)
            walk = bytes(res.walk_a91)
            n["positions"] += 1
            n["word"] += a91 is not None
            n["same"] += a91 is not None and a91[:9] == walk[:9] and (a91[9] & 0xF8) == (walk[9] & 0xF8)
    return n


def flip(a):
    probe = load_probe()
    tasks = [(st, positions(probe[st])[2]) for st in sorted(probe)]
    total = collections.Counter({"positions": 0, "word": 0, "same": 0})
    with ProcessPoolExecutor(a.workers) as ex:
        for n in ex.map(flip_work, [t for t in tasks if t[1]], chunksize=4):
            total.update(n)
    out = {**{k: total[k] for k in ("positions", "word", "same")}, "script_sha256": S.sha(os.path.abspath(__file__))}
    json.dump(out, open(os.path.join(OUT, "flip.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


# ------------------------------------------------------------------------------------------------------------------ CPU
def cpu(a):
    probe = load_probe()
    pool = [(st, f, t) for st in sorted(probe) for f, t, _s in positions(probe[st])[0]]
    pick = sorted(random.Random(S.SEED_CYCLES).sample(pool, min(a.n, len(pool))))
    amp, coh = [], []
    last = pcm = wf = None
    for st, f, t in pick:
        if st != last:
            last, pcm = st, S.load_pcm(os.path.join(S.WAV, st + ".wav"))
            wf = waterfall(pcm)
        llr = BPR.extract(wf, True, f, t)
        if llr is not None:
            llr, p = fptr(llr)
            pay = (C.c_uint8 * 10)()
            t0 = time.perf_counter()
            shipped().ftz_test_osd_rescue(p, BP.BP_ITERS, pay)
            amp.append(time.perf_counter() - t0)
        _res, v3 = sets_at(pcm, f, t)
        v3, p = fptr(v3)
        plain = (C.c_uint8 * 174)()
        t0 = time.perf_counter()
        shipped().ftz_test_osd(p, plain)
        coh.append(time.perf_counter() - t0)
    q = lambda v: {"n": len(v), "mean_ms": round(float(np.mean(v)) * 1e3, 3), "median_ms": round(float(np.median(v)) * 1e3, 3), "p95_ms": round(float(np.percentile(v, 95)) * 1e3, 3)}
    out = {"positions": len(pick), "AMP": q(amp), "COH": q(coh), "note": "native call only, single process; amp LLR build (a 58 x 8 table) not included"}
    json.dump(out, open(os.path.join(OUT, "cpu.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


# ------------------------------------------------------------------------------------------------------------------ report
def when(stamp):
    return datetime.datetime.strptime(stamp, "%y%m%d_%H%M%S")


def has_hash(msg):
    calls, nf = CC.fields(msg)
    return nf > len(calls)


def report(a):
    info = json.load(open(os.path.join(OUT, "run_info.json")))
    words_path = os.path.join(OUT, "words.jsonl")
    assert S.sha(words_path) == info["words_sha256"]
    recs = [json.loads(line) for line in open(words_path, encoding="utf-8")]
    full = info["cycles"] == info["cycles_in_night"]
    probe = load_probe()
    stamps = sorted(probe) if full else sorted(random.Random(S.SEED_CYCLES).sample(sorted(probe), info["cycles"]))
    night = S.read_night()
    n = info["counts"]
    res = {"info": info}

    R.OUT = OUT                                                         # plausible() works under this study's scratch folder
    texts = {r["m"] for r in recs if r["m"] is not None} | {r["m"] for st in stamps for r in probe[st]["results"]}
    ok, filter_used = R.plausible(sorted(texts))
    res["filter_assemblies_sha256"] = filter_used

    non_osd = {st: [r for r in probe[st]["results"] if r["tier"] != TIER_OSD] for st in stamps}
    tier4 = {(st, S.norm(r["m"])) for st in stamps for r in probe[st]["results"] if r["tier"] == TIER_OSD}

    # ---- the gate, replayed causally: a cycle is judged against earlier cycles only, then records its own plausible non-OSD results
    seen_ok = {}                                                        # (stamp, message text) -> passes OSD-SEEN
    by_stamp = collections.defaultdict(set)
    for r in recs:
        if r["m"] is not None:
            by_stamp[r["stamp"]].add(r["m"])
    last_heard = {}
    for st in stamps:
        now = when(st)
        for msg in by_stamp.get(st, ()):
            calls, _nf = CC.fields(msg)
            seen_ok[(st, msg)] = bool(calls) and not has_hash(msg) and all(c in last_heard and last_heard[c] < now and now - last_heard[c] <= WINDOW for c in calls)
        for r in non_osd[st]:
            if ok[r["m"]]:
                for c in CC.fields(r["m"])[0]:
                    last_heard[c] = now

    # ---- one entry per (cycle, message) for each arm and position set
    def entries(arm, pos):
        e = collections.defaultdict(list)
        for r in recs:
            if r["arm"] == arm and r["pos"] == pos and r["m"] is not None:
                e[(r["stamp"], S.norm(r["m"]))].append(r)
        return e

    sets = {"W-AMP": entries("AMP", "W"), "W-COH": entries("COH", "W"), "P-STRONG": entries("AMP", "S")}

    strong_words = set(sets["P-STRONG"])
    live_like = {k for k, v in sets["P-STRONG"].items() if ok[v[0]["m"]] and seen_ok[(k[0], v[0]["m"])] and k[1] not in {S.norm(r["m"]) for r in non_osd[k[0]]}}
    in_live = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} for st in stamps}
    over = sum(k[1] not in in_live[k[0]] for k in live_like)
    refused_in_live = [k for k, v in sets["P-STRONG"].items() if not (ok[v[0]["m"]] and seen_ok[(k[0], v[0]["m"])]) and k[1] in in_live[k[0]]]
    under_other_tier = sum(k[1] in {S.norm(r["m"]) for r in non_osd[k[0]]} for k in refused_in_live)
    flipped = json.load(open(os.path.join(OUT, "flip.json"))) if full else {"positions": 0, "same": 0}
    n_vs = n.get("VSIGN positions", 0)
    v_same, v_flip = n.get("VSIGN same", 0) / max(1, n_vs), flipped["same"] / max(1, flipped["positions"])
    if full:
        assert flipped["positions"] == n_vs, ("the flipped control ran on other positions", flipped["positions"], n_vs)
    checks = {"Cplus_tier4_words": len(tier4), "Cplus_reproduced": len(tier4 & strong_words), "Cplus_share": round(len(tier4 & strong_words) / len(tier4), 4),
              "Cplus_pass": len(tier4 & strong_words) / len(tier4) >= C_PLUS_MIN,
              "Vsign_positions": n_vs, "Vsign_same_word": n.get("VSIGN same", 0), "Vsign_share": round(v_same, 4),
              "Vsign_no_word": n.get("VSIGN no word", 0), "Vsign_other_word": n_vs - n.get("VSIGN same", 0) - n.get("VSIGN no word", 0),
              "Vsign_flipped_positions": flipped["positions"], "Vsign_flipped_words": flipped.get("word", 0), "Vsign_flipped_same": flipped["same"],
              "Vsign_pass": v_same >= V_SIGN_MIN and v_flip <= V_FLIP_MAX,
              "route_control": n.get("route control", 0), "route_control_same_text": n.get("route control same text", 0),
              "Cgate_replayed_published": len(live_like), "Cgate_live_published": LIVE_PUBLISHED, "Cgate_live_gated_out": LIVE_GATED_OUT,
              "Cgate_a_admitted_not_in_live": over, "Cgate_a_share": round(over / max(1, len(live_like)), 4), "Cgate_a_pass": over <= C_GATE_OVER_MAX * len(live_like),
              "Cgate_b_refused_in_live": len(refused_in_live), "Cgate_b_of_which_another_tier_published": under_other_tier,
              "Cgate_b_pass": len(refused_in_live) <= C_GATE_UNDER_MAX}
    if full:
        assert len(tier4) <= N_TIER4                                    # rows; fewer unique (cycle, message) pairs if a cycle repeats one
    res["checks"] = checks
    print(json.dumps(checks, indent=1), flush=True)
    os.makedirs(RESULTS, exist_ok=True)
    out_json = os.path.join(RESULTS, "gate_wide.json") if full else os.path.join(OUT, "gate_wide_smoke.json")
    if not (checks["Cplus_pass"] and checks["Vsign_pass"] and checks["Cgate_a_pass"]) and full:          # (b) does not stop: a failure makes the arms a lower bound
        json.dump(res, open(out_json, "w"), indent=1)
        print("CHECK FAILED: no arm is read")
        sys.exit(2)

    # ---- the judges
    pool = [(st, r["message"]) for st in stamps for r in night["ws"].get(st, [])] + [(st, r["m"]) for st in stamps for r in non_osd[st]]
    where = collections.defaultdict(set)
    sent = collections.defaultdict(list)
    for ts, msg in pool:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, S.norm(msg)))
        g = GR.sender_grid(msg)
        if g:
            sent[g[0]].append((ts, S.norm(msg), g[1]))

    def two_call(msg):
        calls, nf = CC.fields(msg)
        return nf == 2 and len(calls) == 2

    def pair_ok(ts, msg):
        calls, _ = CC.fields(msg)
        return bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {(ts, S.norm(msg))})

    def grid_result(ts, msg):
        g = GR.sender_grid(msg)
        if not g:
            return None
        others = {grid for t2, n2, grid in sent.get(g[0], []) if (t2, n2) != (ts, S.norm(msg))}
        return None if not others else g[1] in others

    def seen_all(ts, msg):
        calls, _ = CC.fields(msg)
        return None if not calls else all(where.get(c, set()) - {(ts, S.norm(msg))} for c in calls)

    def judge_gated(ts, msg):
        """T-PAIR / T-GRID: the tests the gate does not use."""
        calls, nf = CC.fields(msg)
        if nf == 3:
            return "nj"
        tests = []
        if two_call(msg):
            tests.append(pair_ok(ts, msg))
        g = grid_result(ts, msg)
        if g is not None:
            tests.append(g)
        return "nj" if not tests else ("pass" if all(tests) else "fail")

    def judge_callcheck(ts, msg):
        """T-SEEN + T-PAIR, for ungated rows only."""
        _calls, nf = CC.fields(msg)
        s = seen_all(ts, msg)
        if s is None or nf == 3:
            return "nj"
        return "pass" if s and (not two_call(msg) or pair_ok(ts, msg)) else "fail"

    ours = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} | {S.norm(r["m"]) for r in non_osd[st]} for st in stamps}
    ws_total = sum(len(night["ws"].get(st, [])) for st in stamps)
    delta = info["delta_s"]

    def classify(ts, nmsg):
        """'OLD', 'NEW_W' (with the WSJT-X SNR), 'NEW_far', or 'NEW_NW'."""
        if nmsg in ours[ts]:
            return "OLD", None
        return None, [w for w in night["ws"].get(ts, []) if S.norm(w["message"]) == nmsg]

    def half_real(ts, rows):
        return any(abs(w["freq_hz"] - r["f"]) <= HALF_HZ and abs(w["dt"] + delta - r["t"]) <= HALF_S for w in night["ws"].get(ts, []) for r in rows)

    def arm_counts(e, gated, judge):
        c, g_set, snr = collections.Counter(), set(), collections.Counter()
        for (ts, nmsg), rows in e.items():
            msg = rows[0]["m"]
            if not ok[msg]:
                continue
            if gated and not seen_ok[(ts, msg)]:
                continue
            c["messages"] += 1
            kind, same = classify(ts, nmsg)
            if kind == "OLD":
                c["OLD"] += 1
                continue
            near = [w for w in same for r in rows if abs(w["freq_hz"] - r["f"]) <= MATCH_HZ]
            if near:
                c["NEW_W"] += 1
                c["NEW_W_also_a_probe_OSD_word"] += (ts, nmsg) in tier4
                snr[R.snr_bin(near[0]["snr"])] += 1
                g_set.add((ts, nmsg))
                continue
            if same:
                c["NEW_in_WSJTX_beyond_10Hz"] += 1
                continue
            v = judge(ts, msg)
            half = half_real(ts, rows)
            c[f"NEW_NW_{v}"] += 1
            if v == "pass":
                if half:
                    c["NEW_NW_pass_half_real"] += 1
                else:
                    g_set.add((ts, nmsg))
        keys = ("messages", "OLD", "NEW_W", "NEW_W_also_a_probe_OSD_word", "NEW_NW_pass", "NEW_NW_fail", "NEW_NW_nj", "NEW_NW_pass_half_real", "NEW_in_WSJTX_beyond_10Hz")
        G, F = len(g_set), c["NEW_NW_fail"]
        out = {**{k: c[k] for k in keys}, "G": G, "F": F, "NJ": c["NEW_NW_nj"], "G_pp": round(100 * G / ws_total, 4), "G_to_F": round(G / F, 2) if F else None,
               "NEW_W_by_wsjtx_snr": {b: snr[b] for _l, _h, b in R.SNR_BINS}}
        return out, g_set

    g_sets = {}
    for name in ("W-AMP", "W-COH"):
        arm = "AMP" if name == "W-AMP" else "COH"
        words = [r for r in recs if r["arm"] == arm and r["pos"] == "W"]
        gated, g_sets[name] = arm_counts(sets[name], True, judge_gated)
        gated["size_pass"] = gated["G_pp"] >= BAR_PP
        gated["ratio_pass"] = gated["G"] >= BAR_RATIO * gated["F"]
        gated["line_met"] = gated["size_pass"] and gated["ratio_pass"]
        ungated, _ = arm_counts(sets[name], False, judge_gated)
        ungated_cc, _ = arm_counts(sets[name], False, judge_callcheck)
        res[name] = {"attempts": n[f"{arm} W"], "words": len(words), "unpack_refused": sum(r["m"] is None for r in words),
                     "plausible_words": sum(r["m"] is not None and ok[r["m"]] for r in words), "gated": gated,
                     "ungated_under_gated_judge": ungated, "ungated_under_call_check": ungated_cc}
    res["overlap_G"] = {"both": len(g_sets["W-AMP"] & g_sets["W-COH"]), "AMP_only": len(g_sets["W-AMP"] - g_sets["W-COH"]), "COH_only": len(g_sets["W-COH"] - g_sets["W-AMP"])}

    # ---- the gate's reach: what the gate refused
    reach = {}
    for name, e in sets.items():
        c = collections.Counter()
        for (ts, nmsg), rows in e.items():
            msg = rows[0]["m"]
            if not ok[msg]:
                c["implausible"] += 1
                continue
            if seen_ok[(ts, msg)]:
                c["passed"] += 1
                continue
            c["refused"] += 1
            kind, same = classify(ts, nmsg)
            if kind == "OLD":
                c["refused_OLD"] += 1
                continue
            calls, _nf = CC.fields(msg)
            if any(abs(w["freq_hz"] - r["f"]) <= MATCH_HZ for w in same for r in rows):
                c["refused_NEW_W"] += 1
                c["refused_NEW_W_hashed_or_no_call"] += has_hash(msg) or not calls
            elif same:
                c["refused_NEW_far"] += 1
            elif has_hash(msg) or not calls:
                c["refused_NEW_NW_hashed_or_no_call"] += 1
            elif seen_all(ts, msg):
                c["refused_NEW_NW_calls_heard_at_some_time"] += 1
                c["refused_NEW_NW_calls_heard_later"] += all(any(t2 > ts for t2, _n in where.get(x, ())) for x in calls)
            else:
                c["refused_NEW_NW_calls_never_heard"] += 1
        reach[name] = {**c, "NEW_W_share_of_refused": round(c["refused_NEW_W"] / c["refused"], 4) if c["refused"] else None}
    res["gate_reach"] = reach

    # ---- K-REAL for T-PAIR, and T-GRID beside it
    matched = []
    for st in stamps:
        wk = {S.norm(w["message"]) for w in night["ws"].get(st, [])}
        matched += [(st, r["message"]) for r in night["ow"].get(st, []) if S.norm(r["message"]) in wk and two_call(r["message"])]
    kreal = random.Random(S.SEED_CYCLES).sample(matched, min(2000, len(matched)))
    grids = [g for g in (grid_result(ts, m) for ts, m in kreal) if g is not None]
    res["K_REAL"] = {"rows": len(kreal), "pair_pass": sum(pair_ok(ts, m) for ts, m in kreal), "grid_testable": len(grids), "grid_match": sum(grids)}

    # ---- CPU
    cpu_path = os.path.join(OUT, "cpu.json")
    if os.path.exists(cpu_path):
        t = json.load(open(cpu_path))
        med = statistics.median(probe[st]["st"]["total_cpu_us"] for st in stamps) / 1e6
        res["cpu"] = {"per_attempt": t, "shipped_cpu_s_per_cycle_median": round(med, 3), "denominator": "shipped v1.19 library, probe run on this night, total_cpu_us per cycle (median)"}
        for name, arm in (("W-AMP", "AMP"), ("W-COH", "COH")):
            per_cycle = n[f"{arm} W"] / info["cycles"]
            cpu_s = per_cycle * t[arm]["mean_ms"] / 1e3
            res["cpu"][name] = {"attempts_per_cycle": round(per_cycle, 2), "cpu_s_per_cycle": round(cpu_s, 3), "share_of_median": round(cpu_s / med, 4)}
    res["wsjtx_rows"] = ws_total
    json.dump(res, open(out_json, "w"), indent=1)
    print(json.dumps({k: v for k, v in res.items() if k not in ("info", "checks")}, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["run", "flip", "cpu", "report"])
    ap.add_argument("--cycles", type=int, default=0, help="0 = every cycle of the night")
    ap.add_argument("--workers", type=int, default=14)
    ap.add_argument("--n", type=int, default=500)
    a = ap.parse_args()
    {"run": run, "flip": flip, "cpu": cpu, "report": report}[a.mode](a)


if __name__ == "__main__":
    main()
