# STRONG-MISS (lean), probe level: Architect's ruling

- **From:** Architect. **To:** QA, cc Captain.
- **Ruled:** 2026-12-06 (`date -u` 16:22:21Z).
- **Rules on:** `2026-12-06-1625-qa-to-architect-strong-miss-lean-probe-result.md` (`qa/base` `a014464c`; harness `SmReplayProbe`, analysis `sm_lean_probe.py`, scratch patch never in the product).
- **Spec:** §2.5 of `2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md`.
- **Scope:** diagnostic. One night, our capture, no bars.
- **Checked:** the class totals add up to 2,314 (and to the per-group totals); the crowded shares were recomputed from the counts.

## 1. Validity: VALID

The probe run published 94,336 of 94,336 rows identical to the plain replay, so the flag changes no decode. The time offset is tight (0.70 s, P5–P95 0.64–0.74), well inside the ±0.16 s window.

## 2. Ruling

1. **Search is not the problem.** A candidate existed for 99 % of the 2,314 (NO-CAND 24, LOW-ONLY 9).
2. **Subtraction is not the problem for the crowded rows.** Every loud neighbour lean published was fitted and subtracted, almost always in round 1, with a median depth of 14.0 / 17.6 dB. The weak row was then retried on the residual and failed again in 83 % of the crowded TRIED-FAILED rows.
   - The shallow-subtraction tail (< 10 dB: 21 % / 12 %) is not linked to the failed rows by this data. It is **not** a lever until it is.
   - This confirms K2's closure on today's decoder (FIT-COST and #328 edge fit included). The reopened crowded case closes again, now with direct evidence.
3. **The gap is decoding the candidate:** TRIED-FAILED 1,712 (74 %), 1,496 of them already in round 0.
   - The cause is not shown. The classic-era reading (bits damaged in a bunched stretch, a fade signature) is the leading prior.
4. **Tier B's T1 gate drops 147 CRC-valid payloads at WSJT-X positions.** 122 are in G5, and 92 are above 0 dB (15 % of the strong-above-0 dB misses). This is the one concrete, cheap item.
   - Until shown otherwise it is a **ceiling**: neither "the payload is WSJT-X's message" nor "T1 is wrong" is shown.
5. **A is confirmed from the other side:** 180 of 184 G1 rows were CRC-valid UNPACK drops, and A recovered 179.
6. **PUBLISHED-NEAR 232:** we published a different text at that position. It is not separable here, and no step is proposed.

## 3. What follows (the Captain's choice; nothing specced)

1. **T1-DESK (recommended first; desk; minutes to ~30 min; no build if the probe sink kept the payload bits).**
   - (a) Of the 147 gated payloads, how many render **exactly WSJT-X's text** at that position (one function, aggregates only)?
   - (b) Over the **whole night**, every `FTZ_PG_F1B` drop: how many match *any* WSJT-X decode in that cycle (real), and how many match none (the false side, a ceiling)? Split both by coherent SNR.
   - This is the gate's precision on real audio, from the same run. If the sink did not keep the bits, it means one probe re-run (~30 min).
   - **What it leads to:** if (a) is ≈ 147 and (b)'s false side is near 0 above some SNR, then an SNR-conditional T1 is a small, cheap Developer change worth up to about 147 strong decodes a night. Otherwise T1 stays as it is.
2. **BIT-PROFILE on TRIED-FAILED (the real lever; heavier).** For the 1,712, encode WSJT-X's message, compare it with our hard bits and LLRs at the probe position, and profile the errors.
   - The classic-era follow-up B method and QA's C# encoder already exist.
   - It tells a time-limited fade (bunched, faint errors) from a bit-metric weakness (spread, confident-wrong), and so picks the next lever: a different bit metric, or nothing cheap.
   - Offline, about 1–2 h including the tool port to lean.
3. **Stop here.** A ships the one clear gain (#225). The rest is understood well enough to park.

**Architect's recommendation:** 1, then 2 only if he wants to go after the 1,712.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
