"""Diagnosis of the V0 stop, step 2: can lean's tier-A metric be rebuilt without a native change? CW control only (no TW row is read). Counts only. One process.
Waterfall: the DLL's ftz_test_waterfall at lean's grid (time_osr 4, freq_osr 4, 2-symbol window) on Ft8Decoder.NormalisePcm audio. LLR step: decode.c ft8_extract_symbol, ported."""
import ctypes as ct
import sys

import numpy as np

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile as B  # noqa: E402

rows, _ = B.load_population()
cw = sorted((r for r in rows if r["set"] == "CW"), key=lambda r: r["stamp"])
d = B.lib()
d.ftz_test_waterfall.argtypes = [ct.POINTER(ct.c_float), ct.c_int, ct.c_int, ct.c_int, ct.c_int, ct.POINTER(ct.c_uint8), ct.c_int, ct.POINTER(ct.c_int32)]
CAP = 40_000_000
buf = (ct.c_uint8 * CAP)()
SYM_S = 0.16
F_MIN = 140.0


def waterfall(stamp):
    pcm = B.read_wav(stamp)
    rms = float(np.sqrt(np.mean(pcm.astype(np.float64) ** 2)))
    pcm = (pcm * np.float32(0.20 / rms)).astype(np.float32)
    dims = (ct.c_int32 * 4)()
    n = d.ftz_test_waterfall(pcm.ctypes.data_as(ct.POINTER(ct.c_float)), 180000, 4, 4, 3840, buf, CAP, dims)
    assert n > 0, n
    blocks, tosr, fosr, bins = dims
    return np.frombuffer(buf, dtype=np.uint8, count=n).reshape(blocks, tosr, fosr, bins).copy()


def extract(wf, f, t):
    blocks, tosr, fosr, bins = wf.shape
    min_bin = int(F_MIN * SYM_S)
    fu = int(round((f * SYM_S - min_bin) * fosr))
    tu = int(round(t / SYM_S * tosr))
    fo, fs = divmod(fu, fosr)
    to, ts = divmod(tu, tosr)
    out = np.zeros(174, dtype=np.float32)
    for k, sym in enumerate(B.DATA_POS):
        blk = to + sym
        if 0 <= blk < blocks:
            s = wf[blk, ts, fs, [fo + g for g in B.GRAY]].astype(np.float32) * 0.5 - 120.0
            out[3 * k + 0] = s[[4, 5, 6, 7]].max() - s[[0, 1, 2, 3]].max()
            out[3 * k + 1] = s[[2, 3, 6, 7]].max() - s[[0, 1, 4, 5]].max()
            out[3 * k + 2] = s[[1, 3, 5, 7]].max() - s[[0, 2, 4, 6]].max()
    return out


v0 = 0
e0 = []
last = wf = None
for r in cw:
    if r["stamp"] != last:
        last, wf = r["stamp"], waterfall(r["stamp"])
    cws = [np.array(c, dtype=bool) for c in r["cws"]]
    m = extract(wf, r["f"], r["t"])
    ok, bits = B.ldpc(d, m)
    v0 += int(ok and any(bits[:77] == list(c[:77]) for c in r["cws"]))
    e0.append(B.errors(m, cws)[0])
print("lean grid rebuilt: V0 %d of %d = %.4f" % (v0, len(cw), v0 / len(cw)))
print("E at probe point: median %d p95 %d max %d" % (B.pct(e0, .5), B.pct(e0, .95), max(e0)))
