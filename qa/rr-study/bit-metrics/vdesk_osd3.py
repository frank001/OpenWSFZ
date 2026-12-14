#!/usr/bin/env python3
"""V-DESK (OSD-RESCUE3 spec section 3): the built native order 3 against the desk order 3 of deep_osd.py, on 500 P-STRONG positions of night 20261212_2351.

  python vdesk_osd3.py <libft8.dll of the reviewed commit> <its sha256>

Also (QA's addition) the whole rescue at order 3: ftz_test_osd_rescue3 against deep_osd.rescue(), with the origin byte. Counts only (HK-037).
"""
from __future__ import annotations

import ctypes as C
import json
import random
import sys

import numpy as np

import deep_osd as D

G, S, BP = D.G, D.S, D.BP
N, SEED = 500, 20261215


def main():
    path, pin = sys.argv[1], sys.argv[2]
    assert S.sha(path) == pin, "the library is not the reviewed one"
    d = C.CDLL(path)
    d.ft8_lib_version_check.restype = C.c_int
    assert d.ft8_lib_version_check() == 20260096
    fp, u8 = C.POINTER(C.c_float), C.POINTER(C.c_uint8)
    d.ftz_test_osd3.argtypes = [fp, u8, C.POINTER(C.c_int)]
    d.ftz_test_osd_rescue3.argtypes = [fp, C.c_int, u8, u8]

    probe = G.load_probe()
    strong = [(st, f, t) for st in sorted(probe) for f, t, _s in G.positions(probe[st])[1]]
    pick = sorted(random.Random(SEED).sample(strong, N + 100))
    done = same_word = same_flips = same_rescue = same_origin = 0
    flips_seen = {0: 0, 1: 0, 2: 0, 3: 0}
    last = None
    for st, f, t in pick:
        if done == N:
            break
        if st != last:
            last, wf = st, G.waterfall(S.load_pcm(__import__("os").path.join(S.WAV, st + ".wav")))
        llr = D.amp_llr(wf, f, t)
        if llr is None:
            continue
        done += 1
        llr, p = G.fptr(llr)

        plain = (C.c_uint8 * 174)()
        flips = C.c_int(-1)
        nat = np.frombuffer(plain, dtype=np.uint8).copy() if d.ftz_test_osd3(p, plain, C.byref(flips)) == 1 else None
        nat = None if nat is None else np.frombuffer(plain, dtype=np.uint8).copy()
        words, piv = D.deep().search(llr, 3)
        desk = words[3]
        same_word += (nat is None and desk is None) or (nat is not None and desk is not None and np.array_equal(nat, desk))
        if desk is not None:
            desk_flips = sum(int(desk[c]) != int(llr[c] > 0) for c in piv)
            flips_seen[desk_flips] += 1
            same_flips += nat is not None and flips.value == desk_flips
        else:
            same_flips += nat is None

        pay, origin = (C.c_uint8 * 10)(), C.c_uint8(255)
        n = d.ftz_test_osd_rescue3(p, BP.BP_ITERS, pay, C.byref(origin))
        got = D.rescue(llr, 3)[3]
        want = None if n < 0 else (bytes(pay[:9]) + bytes([pay[9] & 0xF8]) + b"\0\0", n)
        same_rescue += want == got
        if got is None:
            same_origin += n < 0
        else:
            cut = np.array(llr, dtype=np.float32)
            cut[:3 * got[1]] = 0.0
            expect = 2
            if D.bp_word(cut) is None:
                w, pv = D.deep().search(cut, 3)
                expect = 4 if sum(int(w[3][c]) != int(cut[c] > 0) for c in pv) == 3 else 2
            same_origin += origin.value == expect

    out = {"positions": done, "same_word": int(same_word), "same_flips": int(same_flips), "desk_words_by_flips": flips_seen,
           "rescue_same_payload_and_start": int(same_rescue), "rescue_same_origin": int(same_origin), "libft8_sha256": pin}
    out["pass"] = done == N and same_word == N and same_flips == N and same_rescue == N and same_origin == N
    print(json.dumps(out, indent=1))
    json.dump(out, open(__import__("os").path.join(D.HERE, "vdesk_osd3.json"), "w"), indent=1)


if __name__ == "__main__":
    main()
