"""Diagnosis of the V0 stop: the CW control only (no TW row is read). Counts only. One process."""
import collections
import sys

import numpy as np

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\decoder-rebuild")
import bit_profile as B  # noqa: E402

rows, _ = B.load_population()
cw = [r for r in rows if r["set"] == "CW"]
d = B.lib()
raw = B.read_wav


def normalised(stamp):
    """Ft8Decoder.NormalisePcm(pcm, 0.20f)."""
    pcm = raw(stamp)
    rms = float(np.sqrt(np.mean(pcm.astype(np.float64) ** 2)))
    return (pcm * np.float32(0.20 / rms)).astype(np.float32)


v0 = 0
e0 = []
by_step = collections.defaultdict(list)
for r in cw:
    pcm = normalised(r["stamp"])
    cws = [np.array(c, dtype=bool) for c in r["cws"]]
    m = B.llrs(d.ft8_extract_llrs_at, pcm, r["f"], r["t"])
    ok, bits = B.ldpc(d, m)
    v0 += int(ok and any(bits[:77] == list(c[:77]) for c in r["cws"]))
    e0.append(B.errors(m, cws)[0])
    for ds in (-1, 1):
        x = B.llrs(d.ft8_extract_llrs_at, pcm, r["f"], r["t"] + ds * B.STEP_S)
        by_step[ds].append(B.errors(x, cws)[0])
print("V0 with normalised audio: %d of %d = %.4f" % (v0, len(cw), v0 / len(cw)))
print("E at probe point: median %d p95 %d" % (B.pct(e0, .5), B.pct(e0, .95)))
for ds, v in sorted(by_step.items()):
    print("E at time step %+d: median %d p95 %d" % (ds, B.pct(v, .5), B.pct(v, .95)))
