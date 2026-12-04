"""#327 replay summary (QA 2026-12-03). Reads the per-cycle number files only (no message text)."""
import csv
import statistics as st

arms = {a: list(csv.DictReader(open("arm_%s.csv" % a))) for a in ("off", "12", "13", "14")}
off = arms["off"]


def q(values, p):
    s = sorted(values)
    return s[min(len(s) - 1, int(p * len(s)))]


def total(rows, k):
    return sum(float(r[k]) for r in rows)


print("cycles per arm:", {a: len(v) for a, v in arms.items()})
print("full-window rows (off arm): %d, per cycle median %.0f, min %d, max %d; batch 1: %d (%.1f %%)" % (
    total(off, "fullRows"), st.median(int(r["fullRows"]) for r in off), min(int(r["fullRows"]) for r in off), max(int(r["fullRows"]) for r in off),
    total(off, "batch1Rows"), 100 * total(off, "batch1Rows") / total(off, "fullRows")))
for a in ("12", "13", "14"):
    v = arms[a]
    same = sum(x["fullSha"] == y["fullSha"] for x, y in zip(off, v))
    full, shown = total(v, "fullRows"), total(v, "alreadyShown")
    b1, b1s, later = total(v, "batch1Rows"), total(v, "batch1Shown"), total(v, "laterShown")
    w = [float(r["partialWallMs"]) for r in v]
    c = [float(r["partialCpuMs"]) for r in v]
    print("\ncut %s s: identical full output %d of %d cycles" % (a, same, len(v)))
    print("  share of full-window rows already shown: %.1f %% (%d of %d)" % (100 * shown / full, shown, full))
    print("  share of batch 1 (first round) rows already shown: %.1f %% (%d of %d); later-batch rows shown early: %d of %d" % (
        100 * b1s / b1, b1s, b1, later, full - b1))
    print("  partial-only rows: %d = %.2f per 100 full-window rows" % (total(v, "partialOnly"), 100 * total(v, "partialOnly") / full))
    print("  partial wall ms: median %.0f, P90 %.0f, max %.0f; cpu ms median %.0f; failed %d" % (st.median(w), q(w, .9), max(w), st.median(c), total(v, "partialFailed")))
    print("  full decode wall ms: median %.0f (off arm %.0f); abandoned %d (off %d)" % (
        st.median(float(r["fullWallMs"]) for r in v), st.median(float(r["fullWallMs"]) for r in off), total(v, "abandoned"), total(off, "abandoned")))

print("\nby density (full-window rows per cycle), cut 13 s:")
for lo, hi in ((0, 19), (20, 29), (30, 39), (40, 999)):
    v = [r for r in arms["13"] if lo <= int(r["fullRows"]) <= hi]
    if v:
        print("  %3d-%-3s cycles %3d  share %.1f %%  batch-1 share %.1f %%" % (
            lo, hi if hi < 999 else "+", len(v), 100 * total(v, "alreadyShown") / total(v, "fullRows"), 100 * total(v, "batch1Shown") / total(v, "batch1Rows")))
