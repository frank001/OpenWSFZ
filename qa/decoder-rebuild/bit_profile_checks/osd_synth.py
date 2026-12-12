"""Synthetic check of the OSD search (no real data): a known codeword, every bit confident and right except K bits that are WEAK and wrong. A working order-0 OSD solves this for any
K up to about 40, because all the errors sit among the least reliable bits. Counts only."""
import ctypes as ct, random, sys
import numpy as np
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile as B
import bit_profile_rescue as R
d = R.lib(); gen = B.load_generator(); rng = random.Random(7)
for k in (0, 1, 2, 5, 10, 20, 30):
    c = dict(bp=0, osd=0, none=0)
    for trial in range(300):
        cw = B.codeword_from_payload([rng.getrandbits(1) for _ in range(77)], gen)
        x = np.array([(1.0 if b else -1.0) * rng.uniform(0.8, 1.2) for b in cw], dtype=np.float32)
        for i in rng.sample(range(174), k):
            x[i] = -np.sign(x[i]) * rng.uniform(0.01, 0.1)
        o = R.decode(d, x, 2, iters=0)
        if o is None or o[1] != cw[:77]:
            c["none"] += 1
        else:
            c["osd" if o[0] == 1 else "bp"] += 1
    print("K=%2d weak wrong bits, BP iterations 0, OSD depth 2: true via OSD %d, via BP %d, not decoded %d of 300" % (k, c["osd"], c["bp"], c["none"]))
