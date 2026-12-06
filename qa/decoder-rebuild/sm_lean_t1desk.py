#!/usr/bin/env python3
"""STRONG-MISS (lean) T1-DESK (Architect proposal 2026-12-06, route accepted after QA's pilot): what are the round-0 tier-B F1b-gated drops?

  python -I sm_lean_t1desk.py

Input: the whole-night probe rows (runs\\P-OWS-probe.tsv, numbers only): every round-0 CAND row with outcome FTZ_PO_GATE and gate FTZ_PG_F1B (1,365 on the night).
For each: native tier B as lean runs it (V3, then the four-set walk) at the probe row's (freq, time) on OUR original audio, through ft8_coherent_fallback_sets_at; the payload tier B would publish is V3's CRC-valid
output, else the walk's. The payload is unpacked to text (ft8_coherent_fallback_unpack, empty hash table: a hashed call renders <...>, hash tokens are normalised on both sides) and compared with the WSJT-X rows of that cycle.

HK-022 DEVIATION (stated in the report): the payload extraction uses the OLDER pinned build `lc-base\\bin_fg\\libft8.dll` (sha256 0ef023d5..., shim 20260083), because the night's DLL (9c7df0ba..., shim 20260088) no longer
exports ft8_coherent_fallback_sets_at (removed with the classic decoder). native/ft8_lib_vendor/refine/coherent_fallback.c is unchanged since 2026-10-24 (ea2c1d14), before that build; QA's pilot on the night's own probe rows
reproduced a CRC-valid payload for 198/200 tier-B-published controls and 1,350/1,365 of these drops. F1b itself is not available (it needs the cycle's reference frequencies): the split is by the probe's sync score and by
WSJT-X's SNR where a WSJT-X row matches.

HK-037 / NFR-021: text is read and compared inside this script and never printed or written; output = counts. Classes per drop (exclusive, in order):
  NOT-REPRODUCED          sets_at gave no CRC-valid payload (QA's own line)
  MATCH-AT-POSITION       the payload text equals a WSJT-X row of the cycle within 6.25 Hz and 0.16 s of the candidate (WSJT-X DT + 0.70 s = probe time)
  MATCH-ELSEWHERE         it equals a WSJT-X row of the cycle outside that window
  NONE                    it equals no WSJT-X row of the cycle (real signal WSJT-X missed, or a CRC false decode: not separable here)
MATCH rows are split by whether lean already published that message in the cycle (a duplicate of a decode we have: no loss) or not (a message lean missed).
(a) = the 147 GATED B-DECODER targets of the probe level: does the reproduced payload equal exactly that target's WSJT-X text?
"""
import collections
import csv
import ctypes as C
import json
import statistics
import sys

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import k2_llr_lab as L  # noqa: E402
import sm_lean_analyze as S  # noqa: E402
import sm_lean_probe as P  # noqa: E402

AC = S.AC
SC = S.SC
WAV = S.G + r"\owsfz\wav"
OFFSET_S, TOL_HZ, TOL_S = 0.70, 6.25, 0.16        # probe time = WSJT-X DT + OFFSET (calibrated in the probe-level report: median 0.70 s, p5 0.64, p95 0.74)
KIND_CAND, OUT_GATE, GATE_F1B = 2, 11, 2
GATED_TARGET_CLASS = "GATED"
EXPECT_GATED, EXPECT_CONTROL_MIN = 1365, 0.98      # inherited: the pilot's count of round-0 F1B drops and the control reproduction floor, asserted so a changed input fails loudly


def snr_band(x):
    return "> 0 dB" if x > 0 else ("-10..0 dB" if x > S.STRONG_DB else "<= -10 dB")


def main():
    L._init()                                       # the OLDER pin (fgF, 0ef023d5), by L's own assertion of its sha256
    dll = L._G["dll"]
    dll.ft8_coherent_fallback_unpack.restype = C.c_int
    dll.ft8_coherent_fallback_unpack.argtypes = [C.c_char_p, C.c_char_p, C.c_int]

    def sets_payload(stamp, f, t):
        pcm = L.load_pcm(WAV, stamp)
        res = L.B1.SetsResult()
        raw = (C.c_double * (5 * 174))()
        if dll.ft8_coherent_fallback_sets_at(pcm.ctypes.data_as(C.POINTER(C.c_float)), L.PCM_LEN, float(f), float(t), 0, C.byref(res), raw) != 0:
            return None
        if res.v3.bp_rc == 0 and res.v3.bp_crc_ok == 1:
            a91 = bytes(res.v3.a91)
        elif res.walk_set > 0:
            a91 = bytes(res.walk_a91)
        else:
            return None
        p = bytearray(a91[:10]); p[9] &= 0xF8      # the 77 payload bits, the last 3 bits zero
        buf = C.create_string_buffer(64)
        return buf.value.decode("ascii", "replace") if dll.ft8_coherent_fallback_unpack(bytes(p), buf, 64) == 0 else None

    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    live = AC.parse_all_txt(S.G + r"\owsfz\ALL.TXT")
    ann = S.classify(wsx, live)
    byts = collections.defaultdict(list)
    for i, r in enumerate(wsx):
        byts[r["ts"]].append(i)
    drops = []
    with open(SC + r"\runs\P-OWS-probe.tsv", newline="") as fh:
        for r in csv.DictReader(fh, delimiter="\t"):
            if int(r["kind"]) == KIND_CAND and int(r["round"]) == 0 and int(r["outcome"]) == OUT_GATE and int(r["gate"]) == GATE_F1B:
                drops.append((r["stamp"], float(r["freq"]), float(r["time"]), int(r["score"])))
    assert len(drops) == EXPECT_GATED, len(drops)
    scores = sorted(d[3] for d in drops)
    q = [scores[len(scores) // 4], scores[len(scores) // 2], scores[3 * len(scores) // 4]]
    def sband(s):
        return "score Q1 (lowest)" if s <= q[0] else "score Q2" if s <= q[1] else "score Q3" if s <= q[2] else "score Q4 (highest)"
    lean_by_ts = collections.defaultdict(collections.Counter)
    for r in S.read_tsv(S.OWS_ROWS):
        lean_by_ts[r["ts"]][AC.normalize_hash_tokens(r["message"])] += 1

    cls, cls_band, matched_info, per_drop = collections.Counter(), collections.defaultdict(collections.Counter), collections.Counter(), {}
    for stamp, f, t, sc in drops:
        txt = sets_payload(stamp, f, t)
        if txt is None:
            c = "NOT-REPRODUCED"; mi = None
        else:
            nt = AC.normalize_hash_tokens(txt.strip())
            at = elsewhere = None
            for j in byts[stamp]:
                if AC.normalize_hash_tokens(wsx[j]["message"]) != nt:
                    continue
                inpos = abs(wsx[j]["freq_hz"] - f) <= TOL_HZ and abs(wsx[j]["dt"] + OFFSET_S - t) <= TOL_S
                if inpos:
                    at = j
                    break
                elsewhere = elsewhere if elsewhere is not None else j
            if at is not None:
                c, mi = "MATCH-AT-POSITION", at
            elif elsewhere is not None:
                c, mi = "MATCH-ELSEWHERE", elsewhere
            else:
                c, mi = "NONE", None
        cls[c] += 1
        cls_band[sband(sc)][c] += 1
        per_drop[(stamp, round(f, 2), round(t, 3))] = (c, mi, txt)
        if mi is not None:
            already = lean_by_ts[stamp][AC.normalize_hash_tokens(wsx[mi]["message"])] > 0
            matched_info[(c, "lean already published this message" if already else "lean did NOT publish it", snr_band(wsx[mi]["snr"]))] += 1
    out = {"drops": len(drops), "classes": dict(cls), "classes_by_score_band": {b: dict(c) for b, c in sorted(cls_band.items())},
           "score_quartile_cuts": q,
           "match_rows_by_(class, lean published?, WSJT-X SNR band)": {str(k): v for k, v in sorted(matched_info.items())}}

    # (a) the 147 GATED B-DECODER targets of the probe level: exact text at that position
    off = OFFSET_S
    tg = [l.rstrip("\n").split("\t") for l in list(open(SC + r"\targets.tsv"))[1:]]
    a = collections.Counter(); a_band = collections.defaultdict(collections.Counter)
    probe = collections.defaultdict(list)
    allprobe = P.load_probe()
    for stamp, f, t, sc in drops:
        probe[stamp].append((f, t, sc))
    for i, st, fr, sn, gp in tg:
        i = int(i); fr = float(fr); dt = wsx[i]["dt"]
        crow = [x for x in allprobe.get(st, []) if x[0] == P.K_CAND and abs(x[2] - fr) <= TOL_HZ and abs(x[3] - (dt + off)) <= TOL_S]
        if any(x[6] in P.PUBLISHED for x in crow) or any(x[6] == P.GATE and x[7] == 1 for x in crow) or not any(x[6] == P.GATE for x in crow):
            continue                                   # not a probe-level GATED target (same precedence as sm_lean_probe.py)
        near = [(f, t) for f, t, sc in probe.get(st, []) if abs(f - fr) <= TOL_HZ and abs(t - (dt + off)) <= TOL_S]
        if not near:
            continue
        f, t = near[0]
        c, mi, txt = per_drop[(st, round(f, 2), round(t, 3))]
        same = txt is not None and AC.normalize_hash_tokens(txt.strip()) == AC.normalize_hash_tokens(wsx[i]["message"])
        key = "payload renders EXACTLY this target's WSJT-X text" if same else ("not reproduced" if txt is None else "payload is a different text")
        a[key] += 1
        a_band[snr_band(float(sn))][key] += 1
    out["a_gated_targets"] = {"rows": sum(a.values()), "by_result": dict(a), "by_WSJT-X_SNR_band": {b: dict(c) for b, c in a_band.items()}}
    json.dump(out, open(SC + r"\out\t1desk.json", "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
