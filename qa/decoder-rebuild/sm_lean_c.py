#!/usr/bin/env python3
"""STRONG-MISS (lean) part C (Architect spec 2026-12-06-1256, section 3): the strong hashed misses (G2) of night 20261205_2153, desk only.

  python -I sm_lean_c.py

HK-037 / NFR-021: message text is read inside this script and the FilterCheck helper only; the per-row working file (index TAB text) lives under
D:\\Projects\\claude\\_qa-scratch\\strong-miss-lean\\out (KEEP, never committed). Output = counts and shape categories, never text.

Classes (exclusive, in this order), per strong missed G2 row (wsx.snr > -10; text has '<', no ';'; no live row with the same key):
  C-FILTER      the product's Ft8Decoder.IsPlausibleMessage (reflection, no grammar store: an accepted deviation) rejects WSJT-X's text
  C-SAME-NEAR   a live row, same cycle, |df| <= 6 Hz, same token count and identical tokens at every position where NEITHER side is a hash token
  C-OTHER-NEAR  a different live row within +-6 Hz, same cycle
  C-NONE        nothing of ours within +-6 Hz
Shape of a C-SAME-NEAR difference = per hash position, (ours kind, theirs kind) with kind in {unresolved "<...>", bracketed call "<CALL>", bare}; never text.
"""
import collections
import json
import os
import subprocess
import sys

sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\endurance")
import anova_common as AC  # noqa: E402

G = r"D:\Projects\claude\OpenWSFZ\artefacts\20261205_2153_endurance_run-gathered"
SC = r"D:\Projects\claude\_qa-scratch\strong-miss-lean"
TOOL = SC + r"\filtercheck\bin\Release\net10.0\FilterCheck.exe"
NEAR_HZ = 6
STRONG_DB = -10
DESK_G2 = 242            # C0-C: the spec's count, asserted


def kind(tok):
    if tok == "<...>":
        return "unresolved"
    if tok.startswith("<") and tok.endswith(">"):
        return "bracketed"
    return "bare"


def is_hash(tok):
    return tok.startswith("<") and tok.endswith(">")


def main():
    wsx = AC.parse_all_txt(G + r"\wsjt-x\ALL.TXT")
    live = AC.parse_all_txt(G + r"\owsfz\ALL.TXT")
    import collections as C
    avail = C.Counter((r["ts"], AC.normalize_hash_tokens(r["message"])) for r in live)
    live_by_ts = C.defaultdict(list)
    for r in live:
        live_by_ts[r["ts"]].append(r)
    targets = []
    for r in wsx:
        k = (r["ts"], AC.normalize_hash_tokens(r["message"]))
        m = avail[k] > 0
        if m:
            avail[k] -= 1
        if (not m) and r["snr"] > STRONG_DB and ";" not in r["message"] and "<" in r["message"]:
            targets.append(r)
    assert len(targets) == DESK_G2, "C0-C: %d G2 rows, desk says %d: report before reading classes" % (len(targets), DESK_G2)
    os.makedirs(SC + r"\out", exist_ok=True)
    wf, rf = SC + r"\out\c_g2.tsv", SC + r"\out\c_g2_filter.tsv"
    with open(wf, "w", encoding="utf-8") as fh:               # working file, text-bearing, KEEP (HK-037)
        for i, r in enumerate(targets):
            fh.write("%d\t%s\n" % (i, r["message"]))
    subprocess.run([TOOL, wf, rf], check=True, capture_output=True)
    plaus = {int(a): b == "1" for a, b in (ln.rstrip("\n").split("\t") for ln in open(rf, encoding="utf-8"))}
    cls, shapes, snr_pos = [], collections.Counter(), collections.Counter()
    for i, r in enumerate(targets):
        if not plaus[i]:
            c = "C-FILTER"
        else:
            near = [o for o in live_by_ts[r["ts"]] if abs(o["freq_hz"] - r["freq_hz"]) <= NEAR_HZ]
            wt = r["message"].split()
            same = None
            for o in near:
                ot = o["message"].split()
                if len(ot) != len(wt):
                    continue
                if all(a == b for a, b in zip(ot, wt) if not (is_hash(a) or is_hash(b))):
                    same = (ot, wt)
                    break
            if same:
                c = "C-SAME-NEAR"
                ot, wt = same
                shapes[tuple((kind(a), kind(b)) for a, b in zip(ot, wt) if is_hash(a) or is_hash(b))] += 1
            elif near:
                c = "C-OTHER-NEAR"
            else:
                c = "C-NONE"
        cls.append(c)
        snr_pos[(c, r["snr"] > 0)] += 1
    cnt = collections.Counter(cls)
    out = {"G2_strong_missed": len(targets), "classes": dict(cnt),
           "share_above_0dB": {c: "%d/%d" % (snr_pos[(c, True)], cnt[c]) for c in cnt},
           "same_near_shapes(ours,theirs per hash position)": {str(k): v for k, v in shapes.items()}}
    json.dump(out, open(SC + r"\out\c_classes.json", "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
