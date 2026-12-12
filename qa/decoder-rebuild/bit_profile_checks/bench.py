"""(k) measurements for STRONG-RESCUE: decoder time per attempt on noise-only vectors, and how often spectrogram cells sit at the top of the 8-bit scale. Numbers only."""
import ctypes as ct, sys, time
import numpy as np
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile as B
d = B.lib()
d.ft8_set_decode_params.argtypes = [ct.c_int, ct.c_float, ct.c_int]
d.ft8_get_osd_sign_fix.restype = ct.c_int
d.ft8_set_decode_params(5, 0.10, 60)
rng = np.random.default_rng(1)
v = rng.standard_normal((2000, 174)).astype(np.float32)
for name, depth in (("BP", -1), ("OSD1", 1), ("OSD2", 2)):
    a91 = (ct.c_uint8 * 12)(); e, p, ok = ct.c_int(), ct.c_int(), ct.c_int()
    n, hits, t0 = (2000, 0, time.perf_counter())
    for x in v:
        d.ft8_ldpc_decode_llrs(x.ctypes.data_as(ct.POINTER(ct.c_float)), 50, depth, a91, ct.byref(e), ct.byref(p), ct.byref(ok))
        hits += ok.value
    print(name, "us per attempt %.0f" % ((time.perf_counter() - t0) / n * 1e6), "CRC-valid on noise at nhard<=60:", hits, "of", n)
print("sign fix reads", d.ft8_get_osd_sign_fix())
stamps = open(r"D:\Projects\claude\_qa-scratch\strong-miss-lean\cycles_both.txt").read().split()[::150]
top = tot = 0; mx = []
for s in stamps:
    wf = B.waterfall(B.read_wav(s[:13]))
    top += int((wf == 255).sum()); tot += wf.size; mx.append(int(wf.max()))
print("cycles", len(stamps), "cells at 255: %d of %d (%.6f%%), median of per-cycle max %d" % (top, tot, 100 * top / tot, sorted(mx)[len(mx)//2]))
