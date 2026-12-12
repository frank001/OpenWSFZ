#!/usr/bin/env python3
"""BIT-PROFILE (#347), Part 1 of qa/rr-study/2026-12-12-1031-architect-to-qa-spec-bit-profile-xc-reach.md (with section 3a: k1, k2).

  python -I bit_profile.py run [--workers N]

Where do the bits of a found-but-failed strong signal go wrong? For the TRIED-FAILED rows of night 20261205_2153 (as classed by sm_lean_probe.py), count the hard-bit errors of the
diagnostic magnitude (ft8_extract_llrs_at) and coherent (ft8_coherent_llr_at) LLRs against the encoded WSJT-X codeword, with a decodable control (CW), a noise null (NW) and a
matched-E uniform null for each row's burst measure.

Instrument (section 3b, after the V0 stop): E, V0 and the magnitude rescue use lean's OWN spectrogram (ftz_test_waterfall at time_osr 4, freq_osr 4, 2-symbol window, on Ft8Decoder.NormalisePcm
audio) with decode.c's ft8_extract_symbol ported here, because ft8_extract_llrs_at is fixed at the 2x2 grid and lean decodes on 4x4. The 25 points are on LEAN's lattice. E_coh stays on the
2x2 lattice ft8_coherent_llr_at snaps to (its own best of 25; descriptive only, in no class).

HK-037 / NFR-021: message text is read inside load_population() only; codewords (which ARE message content) and LLR vectors are never written. Everything written is numbers.
No exception text is printed from code that holds a message (see encode_text).
"""
import argparse
import collections
import ctypes as ct
import hashlib
import json
import os
import random
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sm_lean_analyze as S  # noqa: E402
import sm_lean_probe as P    # noqa: E402

AC = S.AC
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
DLL = os.path.join(S.SC, r"treeP\src\OpenWSFZ.Ft8\Native\win-x64\libft8.dll")
DLL_PIN = "9c7df0bacb051cbccf5fe3dcb33f4c352e8ef3d105be7b69f15abc0bf14ac71f"   # the night's decoder (b9ac3af1 and 370129c8 carry the same bytes)
WAVS = os.path.join(S.G, "owsfz", "wav")
OUT = r"D:\Projects\claude\_qa-scratch\bit-profile"

EXPECT_TARGETS = 2314                                                             # probe result 2026-12-06-1625
EXPECT_TW = {"G1": 4, "G2": 144, "G3": 435, "G4": 392, "G5": 737}                 # same, TRIED-FAILED row
SEED_CW, SEED_NW, SEED_BNULL = 20261212, 20261213, 20261214                       # spec 1.2, 1.4
N_CW = N_NW = 500
BNULL_DRAWS = 2000
BURST_WINDOW, DATA_SYMS, N_BITS = 15, 58, 174
EDGE_SYMS = 10
MIN_E_PROFILE = 10
TIME_OSR, FREQ_OSR, WINDOW_LEN = 4, 4, 3840                                       # Ft8Decoder.LeanTimeOsr / LeanFreqOsr; K_FREQ_OSR x 1920 samples
SYMBOL_S, F_MIN_HZ, PCM_TARGET_RMS = 0.16, 140.0, 0.20                            # monitor config; Ft8Decoder.PcmNormalisationTargetRms
STEP_HZ, STEP_S = 6.25 / FREQ_OSR, SYMBOL_S / TIME_OSR                            # lean's lattice: 1.5625 Hz, 0.04 s
COH_STEP_HZ, COH_STEP_S = 3.125, 0.08                                             # the 2x2 lattice of ft8_coherent_llr_at
WF_CAP = 40_000_000
BP_ITERS, OSD_OFF = 50, -1                                                        # lean tier A: K_LDPC_ITERATIONS, no OSD (decode.c ftx_decode_candidate_tier_a)
NW_F_LO, NW_F_HI = 200.0, 2950.0                                                  # inside the 140-3075 Hz waterfall with room for 8 tones
GRAY = [0, 1, 3, 2, 5, 6, 4, 7]                                                   # kFT8_Gray_map: tone = GRAY[bits]
INV_GRAY = [GRAY.index(t) for t in range(8)]
DATA_POS = list(range(7, 36)) + list(range(43, 72))
CRC_POLY, CRC_WIDTH = 0x2757, 14
RR73_GRID_G15 = 32373                                                             # classic follow-up B: the grid form of RR73


def sha256(path):
    with open(path, "rb") as fh:
        return hashlib.sha256(fh.read()).hexdigest()


# ---------------------------------------------------------------- codewords

def load_generator():
    src = open(os.path.join(REPO, "native", "ft8_lib_vendor", "ft8", "constants.c"), encoding="utf-8").read()
    body = src.split("kFTX_LDPC_generator", 1)[1].split("{", 1)[1].split("};", 1)[0]
    rows = []
    for chunk in body.split("{")[1:]:
        rows.append(int.from_bytes(bytes(int(x, 16) for x in chunk.split("}")[0].split(",") if x.strip()), "big"))
    assert len(rows) == 83
    return rows


def crc14(value, nbits):
    rem = 0
    for i in range(nbits):
        if i % 8 == 0:
            rem ^= ((value >> (96 - 8 - i)) & 0xFF) << (CRC_WIDTH - 8)
        rem = (rem << 1) ^ CRC_POLY if rem & (1 << (CRC_WIDTH - 1)) else rem << 1
    return rem & ((1 << CRC_WIDTH) - 1)


def codeword_from_payload(payload_bits, gen):
    """77 payload bits -> 174 codeword bits (payload, CRC-14, 83 parity)."""
    a96 = 0
    for b in payload_bits:
        a96 = (a96 << 1) | b
    a96 <<= 96 - 77
    crc = crc14(a96, 82)
    msg91 = list(payload_bits) + [(crc >> (13 - i)) & 1 for i in range(14)]
    v = 0
    for b in msg91:
        v = (v << 1) | b
    v <<= 96 - 91
    return msg91 + [bin(v & g).count("1") & 1 for g in gen]


def bits_from_tones(tones):
    out = []
    for p in DATA_POS:
        b = INV_GRAY[tones[p]]
        out += [(b >> 2) & 1, (b >> 1) & 1, b & 1]
    return out


def encode_text(lib, text):
    """(codeword or None, reason). The text never leaves this function."""
    try:
        buf = (ct.c_uint8 * 79)()
        rc = lib.ft8_encode_message(text.encode("ascii"), buf, 79)
    except Exception:
        return None, "encoder-error"
    if rc != 79:
        return None, "hashed" if "<" in text else "unpackable"
    return bits_from_tones(list(buf)), None


def codewords(lib, gen, text):
    """The accepted codewords for a WSJT-X text: the encoder's, plus the grid form for a trailing RR73. ([], reason) if it cannot be packed."""
    cw, why = encode_text(lib, text)
    if cw is None:
        return [], why
    assert codeword_from_payload(cw[:77], gen) == cw, "Python CRC/LDPC differs from the DLL encoder"
    out = [cw]
    if text.endswith(" RR73") and cw[74:77] == [0, 0, 1]:                        # standard message: g15 at bits 59..73, i3 = 1
        alt = cw[:59] + [(RR73_GRID_G15 >> (14 - i)) & 1 for i in range(15)] + cw[74:77]
        if alt != cw[:77]:
            out.append(codeword_from_payload(alt, gen))
    return out, None


def form_of(text):
    t = text.split()
    if t and t[0] == "CQ":
        return "CQ"
    if "/" in text:
        return "compound"
    return "two-call" if len(t) == 3 else "other"


# ---------------------------------------------------------------- the DLL, per worker

_LIB = None


def lib():
    global _LIB
    if _LIB is None:
        assert sha256(DLL) == DLL_PIN, "DLL pin mismatch"
        d = ct.CDLL(DLL)
        f32 = ct.POINTER(ct.c_float)
        d.ft8_encode_message.argtypes = [ct.c_char_p, ct.POINTER(ct.c_uint8), ct.c_int]
        d.ft8_coherent_llr_at.argtypes = [f32, ct.c_int, ct.c_float, ct.c_float, f32]
        d.ftz_test_waterfall.argtypes = [f32, ct.c_int, ct.c_int, ct.c_int, ct.c_int, ct.POINTER(ct.c_uint8), ct.c_int, ct.POINTER(ct.c_int32)]
        d.ft8_ldpc_decode_llrs.argtypes = [f32, ct.c_int, ct.c_int, ct.POINTER(ct.c_uint8), ct.POINTER(ct.c_int), ct.POINTER(ct.c_int), ct.POINTER(ct.c_int)]
        _LIB = d
    return _LIB


def read_wav(stamp):
    with open(os.path.join(WAVS, stamp + ".wav"), "rb") as fh:
        b = fh.read()
    pos, off, n = 12, None, 0
    while pos + 8 <= len(b):
        cid, sz = b[pos:pos + 4], int.from_bytes(b[pos + 4:pos + 8], "little")
        if cid == b"data":
            off, n = pos + 8, sz
            break
        pos += 8 + sz + (sz & 1)
    assert off is not None and n == 360000, "WAV assertion failed"
    return (np.frombuffer(b, dtype="<i2", count=180000, offset=off).astype(np.float32) / np.float32(32768.0)).copy()


def waterfall(pcm):
    """Lean's spectrogram [block, time_sub, freq_sub, bin] of the normalised cycle (decode.c reads it as value * 0.5 - 120 dB)."""
    rms = float(np.sqrt(np.mean(pcm.astype(np.float64) ** 2)))
    x = (pcm * np.float32(PCM_TARGET_RMS / rms)).astype(np.float32) if rms > 0 else pcm
    buf = (ct.c_uint8 * WF_CAP)()
    dims = (ct.c_int32 * 4)()
    n = lib().ftz_test_waterfall(x.ctypes.data_as(ct.POINTER(ct.c_float)), 180000, TIME_OSR, FREQ_OSR, WINDOW_LEN, buf, WF_CAP, dims)
    assert n > 0, "ftz_test_waterfall returned %d" % n
    blocks, tosr, fosr, bins = dims
    return np.frombuffer(buf, dtype=np.uint8, count=n).reshape(blocks, tosr, fosr, bins).copy()


def extract(wf, f, t):
    """decode.c ft8_extract_likelihood + ft8_extract_symbol at the lattice point nearest (f, t); None when the 8 tones leave the band."""
    blocks, tosr, fosr, bins = wf.shape
    fo, fs = divmod(int(round((f * SYMBOL_S - int(F_MIN_HZ * SYMBOL_S)) * fosr)), fosr)
    to, ts = divmod(int(round(t / SYMBOL_S * tosr)), tosr)
    if fo < 0 or fo + 7 >= bins:
        return None
    out = np.zeros(N_BITS, dtype=np.float32)
    for k, sym in enumerate(DATA_POS):
        blk = to + sym
        if 0 <= blk < blocks:
            v = wf[blk, ts, fs, [fo + g for g in GRAY]].astype(np.float32) * 0.5 - 120.0
            out[3 * k + 0] = v[[4, 5, 6, 7]].max() - v[[0, 1, 2, 3]].max()
            out[3 * k + 1] = v[[2, 3, 6, 7]].max() - v[[0, 1, 4, 5]].max()
            out[3 * k + 2] = v[[1, 3, 5, 7]].max() - v[[0, 2, 4, 6]].max()
    return out


def llrs(fn, pcm, f, t):
    out = np.zeros(N_BITS, dtype=np.float32)
    f32 = ct.POINTER(ct.c_float)
    rc = fn(pcm.ctypes.data_as(f32), 180000, f, t, out.ctypes.data_as(f32))
    if rc == -3:
        return None
    assert rc == 0, "extract returned %d" % rc
    return out


def ldpc(d, vec):
    """(crc_ok, the 91 decoded bits)."""
    a91 = (ct.c_uint8 * 12)()
    err, path, ok = ct.c_int(), ct.c_int(), ct.c_int()
    rc = d.ft8_ldpc_decode_llrs(vec.ctypes.data_as(ct.POINTER(ct.c_float)), BP_ITERS, OSD_OFF, a91, ct.byref(err), ct.byref(path), ct.byref(ok))
    if rc != 0:
        return False, None
    bits = [(a91[i // 8] >> (7 - i % 8)) & 1 for i in range(91)]
    return ok.value == 1, bits


def errors(vec, cws):
    """(E, index of the best codeword, boolean wrong-bit mask). Hard bit: LLR > 0 is 1."""
    hard = vec > 0
    best = None
    for k, cw in enumerate(cws):
        wrong = hard != cw
        e = int(wrong.sum())
        if best is None or e < best[0]:
            best = (e, k, wrong)
    return best


def burst(wrong_idx):
    per = np.bincount(np.asarray(wrong_idx) // 3, minlength=DATA_SYMS)
    c = np.concatenate(([0], np.cumsum(per)))
    return int((c[BURST_WINDOW:] - c[:-BURST_WINDOW]).max()) / len(wrong_idx)


def burst_null_p95(e, seed):
    rng = np.random.default_rng(seed)
    pos = np.argsort(rng.random((BNULL_DRAWS, N_BITS)), axis=1)[:, :e]            # e of 174 without replacement
    per = np.zeros((BNULL_DRAWS, DATA_SYMS), dtype=np.int32)
    np.add.at(per, (np.arange(BNULL_DRAWS)[:, None], pos // 3), 1)
    c = np.concatenate((np.zeros((BNULL_DRAWS, 1), dtype=np.int32), np.cumsum(per, axis=1)), axis=1)
    v = np.sort((c[:, BURST_WINDOW:] - c[:, :-BURST_WINDOW]).max(axis=1) / e)
    return float(v[int(0.95 * (BNULL_DRAWS - 1))])


def measure(pcm, wf, row):
    """All numbers for one row; row = dict(i, group, stamp, f, t, cws). Grid order: the probe point first, so ties keep the centre."""
    d = lib()
    steps = sorted(((df, dt) for df in range(-2, 3) for dt in range(-2, 3)), key=lambda x: (abs(x[0]) + abs(x[1]), x))
    cws = [np.array(c, dtype=bool) for c in row["cws"]]
    best = coh_best = None
    out = {"i": row["i"], "group": row["group"]}
    for df, dt in steps:
        f, t = row["f"] + df * STEP_HZ, row["t"] + dt * STEP_S
        m = extract(wf, f, t)
        if m is not None:
            e = errors(m, cws)
            if (df, dt) == (0, 0):
                out["E0"] = e[0]
            if best is None or e[0] < best[0]:
                best = (e[0], e[1], e[2], m, df, dt, f, t)
        c = llrs(d.ft8_coherent_llr_at, pcm, row["f"] + df * COH_STEP_HZ, row["t"] + dt * COH_STEP_S)
        if c is not None:
            ec = errors(c, cws)[0]
            if (df, dt) == (0, 0):
                out["Ec0"] = ec
            coh_best = ec if coh_best is None else min(coh_best, ec)
    e, k, wrong, m, df, dt, f, t = best
    out.update(E=e, Ecoh=coh_best, df=df, dt=dt)
    idx = np.flatnonzero(wrong)
    if e >= MIN_E_PROFILE:
        out["B"] = burst(idx)
        out["Bnull95"] = burst_null_p95(e, SEED_BNULL + row["i"])
        mag = np.abs(m)
        ok = mag[~wrong]
        out["C"] = float((mag[idx] > np.median(ok)).mean()) if ok.size else None
        sym = idx // 3
        out["edge"] = float(((sym < EDGE_SYMS) | (sym >= DATA_SYMS - EDGE_SYMS)).mean())
    ok_m, bits = ldpc(d, m)
    out["rescue_mag"] = int(ok_m and bits[:77] == list(row["cws"][k][:77]))
    out["rescue_mag_crc"] = int(ok_m)
    cv = llrs(d.ft8_coherent_llr_at, pcm, f, t)
    ok_c, bits_c = ldpc(d, cv) if cv is not None else (False, None)
    out["rescue_coh"] = int(ok_c and any(bits_c[:77] == list(c[:77]) for c in row["cws"]))
    out["rescue_coh_crc"] = int(ok_c)
    # V0: the magnitude vector AT the published position (not the best point) returns the message
    m0 = extract(wf, row["f"], row["t"])
    ok0, b0 = ldpc(d, m0) if m0 is not None else (False, None)
    out["v0"] = int(ok0 and any(b0[:77] == list(c[:77]) for c in row["cws"]))
    return out


def work(item):
    stamp, rows = item
    pcm = read_wav(stamp)
    wf = waterfall(pcm)
    return [measure(pcm, wf, r) for r in rows]


# ---------------------------------------------------------------- population (the only code that sees text)

def load_population():
    d, gen = lib(), load_generator()
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    live = AC.parse_all_txt(S.G + r"\owsfz\ALL.TXT")
    ann = S.classify(wsx, live)
    probe = P.load_probe()

    off = []                                                                     # time offset, as sm_lean_probe.main()
    for a in ann:
        if not a["matched"]:
            continue
        r = wsx[a["i"]]
        for k, rd, f, t, sd, kept, oc, g in probe.get(r["ts"], []):
            if k == P.K_CAND and oc in P.PUBLISHED and abs(f - r["freq_hz"]) <= P.CAL_HZ:
                off.append(t - r["dt"])
                break
    offset = float(np.median(off))

    def near(i, kinds):
        r = wsx[i]
        c = [x for x in probe.get(r["ts"], []) if x[0] in kinds and abs(x[2] - r["freq_hz"]) <= P.TOL_HZ and abs(x[3] - (r["dt"] + offset)) <= P.TOL_S]
        return sorted(c, key=lambda x: ((x[2] - r["freq_hz"]) / P.TOL_HZ) ** 2 + ((x[3] - r["dt"] - offset) / P.TOL_S) ** 2)

    targets = [(int(c[0]), c[4]) for c in (l.rstrip("\n").split("\t") for l in list(open(S.SC + r"\targets.tsv"))[1:])]
    assert len(targets) == EXPECT_TARGETS
    tw = []
    for i, gp in targets:                                                        # the class cascade of sm_lean_probe.main(), down to TRIED-FAILED
        c = near(i, {P.K_CAND})
        if any(x[6] in P.PUBLISHED for x in c) or any(x[6] == P.GATE for x in c) or any(x[6] == P.DUP for x in c):
            continue
        failed = [x for x in c if x[6] in P.FAILED]
        if failed:
            first = min(x[1] for x in failed)
            tw.append((i, gp, next(x for x in failed if x[1] == first)))
    got = dict(collections.Counter(g for _, g, _ in tw))
    assert got == EXPECT_TW, "TRIED-FAILED by group differs from the probe result: %s" % got

    path = collections.Counter()                                                 # k1: the decode path of every strong matched row
    pool = []
    for a in ann:
        if not (a["strong"] and a["matched"]):
            continue
        pub = [x for x in near(a["i"], {P.K_CAND}) if x[6] in P.PUBLISHED]
        if not pub:
            path["no published candidate near (cross-cycle stage or position)"] += 1
            continue
        x = pub[0]
        name = {1: "tierA", 5: "tierB", 8: "CQ-AP", 16: "QSO-AP"}[x[6]]
        path["%s %s" % (name, "round0" if x[1] == 0 else "residual")] += 1
        if x[1] == 0 and x[6] == 1:
            pool.append((a["i"], a["grp"], x))

    excluded = collections.Counter()

    def rows(sel, label):
        out = []
        for i, gp, x in sel:
            r = wsx[i]
            cws, why = codewords(d, gen, r["message"])
            if not cws:
                excluded["%s %s %s" % (label, why, form_of(r["message"]))] += 1
                continue
            out.append({"i": i, "group": gp, "set": label, "stamp": r["ts"], "f": x[2], "t": x[3], "cws": cws,
                        "snr": r["snr"], "wdt": r["dt"], "form": form_of(r["message"]), "round": x[1]})
        return out

    cw = rows(random.Random(SEED_CW).sample(pool, N_CW), "CW")
    twr = rows(tw, "TW")

    cycles = [s[:13] for s in open(S.SC + r"\cycles_both.txt").read().split()]
    ts = np.sort(np.array([x[3] for _, _, x in tw]))
    t_lo, t_hi = ts[int(0.01 * (len(ts) - 1))], ts[int(0.99 * (len(ts) - 1))]
    rng = random.Random(SEED_NW)
    nw = []
    for j in range(N_NW):
        st = rng.choice(cycles)
        f = round(rng.uniform(NW_F_LO, NW_F_HI) / STEP_HZ) * STEP_HZ
        t = round(rng.uniform(t_lo, t_hi) / STEP_S) * STEP_S
        cw_bits = codeword_from_payload([rng.getrandbits(1) for _ in range(77)], gen)
        nw.append({"i": 10_000_000 + j, "group": "NW", "set": "NW", "stamp": st, "f": f, "t": t, "cws": [cw_bits], "snr": None, "wdt": None, "form": None, "round": 0})

    info = {"offset_s": round(offset, 3), "offset_n": len(off), "tw_total": len(tw), "tw_by_group": got, "tw_first_round": dict(collections.Counter(x[1] for _, _, x in tw)),
            "strong_matched_path_split": dict(path), "cw_pool": len(pool), "excluded": dict(excluded),
            "nw_box_hz": [NW_F_LO, NW_F_HI], "nw_box_s": [float(t_lo), float(t_hi)]}
    return cw + twr + nw, info


# ---------------------------------------------------------------- run and report

def pct(values, p):
    v = sorted(values)
    return v[int(p * (len(v) - 1))] if v else None


def classify_row(r, th):
    if r["E"] >= th["nw_p5"]:
        return "NOSIGNAL"
    if r["E"] <= th["cw_p95"]:
        return "NEAR"
    if r["E"] >= MIN_E_PROFILE and r["B"] > r["Bnull95"]:
        return "BURST"
    if r["E"] >= MIN_E_PROFILE and r["C"] is not None and r["C"] >= th["nw_c_p25"]:
        return "SPREAD-CONFIDENT"
    return "SPREAD-FAINT"


def snr_bin(s):
    return "-10..-5" if s <= -5 else "-5..0" if s <= 0 else "0..5" if s <= 5 else "5..10" if s <= 10 else ">10"


def dt_bin(d):
    return "<0" if d < 0 else "0..0.2" if d < 0.2 else "0.2..0.4" if d < 0.4 else ">=0.4"


def dist(rows, key):
    v = [r[key] for r in rows if r.get(key) is not None]
    return {"n": len(v), "min": min(v), "p5": pct(v, .05), "p25": pct(v, .25), "median": pct(v, .5), "p75": pct(v, .75), "p95": pct(v, .95), "max": max(v)} if v else {"n": 0}


def report(res, info):
    by = collections.defaultdict(list)
    for r in res:
        by[r["set"]].append(r)
    cw, nw, tw = by["CW"], by["NW"], by["TW"]
    th = {"nw_p5": pct([r["E"] for r in nw], .05), "cw_p95": pct([r["E"] for r in cw], .95), "nw_c_p25": pct([r["C"] for r in nw if r.get("C") is not None], .25)}
    v0 = sum(r["v0"] for r in cw)
    out = {"info": info,
           "validity": {"V0": {"k": v0, "n": len(cw), "frac": round(v0 / len(cw), 4), "PASS": v0 / len(cw) >= 0.95},
                        "V1": {"cw_p95": th["cw_p95"], "nw_p5": th["nw_p5"], "PASS": th["cw_p95"] < th["nw_p5"]},
                        "V2": {"cw_median_E": pct([r["E"] for r in cw], .5), "PASS": pct([r["E"] for r in cw], .5) <= 2},
                        "V3": {"nw_median_E": pct([r["E"] for r in nw], .5), "PASS": pct([r["E"] for r in nw], .5) >= 60}},
           "thresholds": th}
    out["E"] = {s: {k: dist(by[s], k) for k in ("E0", "E", "Ec0", "Ecoh")} for s in ("CW", "TW", "NW")}
    if not out["validity"]["V0"]["PASS"]:
        out["STOP"] = "V0 failed: no class is read (spec 1.3)"
        return out
    for r in tw:
        r["class"] = classify_row(r, th)
    groups = {"G5": [r for r in tw if r["group"] == "G5"], "G3+G4": [r for r in tw if r["group"] in ("G3", "G4")], "other": [r for r in tw if r["group"] in ("G1", "G2")], "all": tw}

    def table(rows):
        c = collections.Counter(r["class"] for r in rows)
        return {"n": len(rows), "classes": dict(c), "share": {k: round(v / len(rows), 4) for k, v in c.items()},
                "E_below_%d_above_cw_p95" % MIN_E_PROFILE: sum(1 for r in rows if th["cw_p95"] < r["E"] < MIN_E_PROFILE)}

    out["classes"] = {g: table(v) for g, v in groups.items() if v}
    g5 = out["classes"]["G5"]["share"]
    out["readings_G5"] = {"R-FADE": g5.get("BURST", 0) >= .5, "R-METRIC": g5.get("SPREAD-FAINT", 0) >= .5,
                          "R-INTERF": g5.get("SPREAD-CONFIDENT", 0) >= .3, "R-NEAR": g5.get("NEAR", 0) >= .1}
    out["readings_G5"]["MIXED"] = not any(out["readings_G5"].values())
    splits = {}
    for name, fn in (("snr", lambda r: snr_bin(r["snr"])), ("form", lambda r: r["form"]), ("dt", lambda r: dt_bin(r["wdt"]))):
        splits[name] = {}
        for g, v in (("G5", groups["G5"]), ("all", tw)):
            t = collections.defaultdict(collections.Counter)
            for r in v:
                t[fn(r)][r["class"]] += 1
            splits[name][g] = {k: dict(c) for k, c in t.items()}
    out["splits"] = splits
    out["profile"] = {g: {k: dist(v, k) for k in ("B", "Bnull95", "C", "edge")} for g, v in list(groups.items()) + [("CW", cw), ("NW", nw)] if v}
    out["rescue"] = {g: {"n": len(v), **{k: sum(r[k] for r in v) for k in ("rescue_mag", "rescue_mag_crc", "rescue_coh", "rescue_coh_crc")}} for g, v in groups.items() if v}
    off = lambda v: {"centre": sum(1 for r in v if r["df"] == 0 and r["dt"] == 0), "n": len(v), "df": dict(collections.Counter(r["df"] for r in v)), "dt": dict(collections.Counter(r["dt"] for r in v))}
    out["best_point"] = {s: off(by[s]) for s in ("CW", "TW", "NW")}
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["run"])
    ap.add_argument("--workers", type=int, default=8)
    a = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    start_pin = sha256(DLL)
    assert start_pin == DLL_PIN
    rows, info = load_population()
    info["dll_sha256"] = start_pin
    print(json.dumps(info, indent=1), flush=True)
    by_stamp = collections.defaultdict(list)
    for r in rows:
        by_stamp[r["stamp"]].append(r)
    meta = {r["i"]: {k: r[k] for k in ("set", "snr", "wdt", "form", "round", "f", "t")} for r in rows}
    res = []
    with ProcessPoolExecutor(max_workers=a.workers) as ex:
        for n, part in enumerate(ex.map(work, list(by_stamp.items()), chunksize=4)):
            res += part
            if n % 200 == 0:
                print("cycles %d/%d rows %d" % (n, len(by_stamp), len(res)), flush=True)
    for r in res:
        r.update(meta[r["i"]])
    res.sort(key=lambda r: r["i"])
    assert len(res) == len(rows)
    out = report(res, info)
    out["info"]["dll_sha256_at_end"] = sha256(DLL)
    json.dump(res, open(os.path.join(OUT, "rows.json"), "w"))                     # numbers only
    json.dump(out, open(os.path.join(OUT, "summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
