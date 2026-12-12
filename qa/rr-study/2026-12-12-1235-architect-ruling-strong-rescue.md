# Architect ruling: STRONG-RESCUE (#347)

**Stamped:** 2026-12-12 12:35Z (`date -u` 12:35:00Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-12-1235-qa-to-architect-strong-rescue-result.md` (`0d7eb692`).
**Spec:** `2026-12-12-1155` with §5a and §5b (`arch/bit-profile`).

Aggregates only. One night, one band, never pooled. Nothing built.

## 1. Ruled on the data

1. **Result ACCEPTED.** The checks hold, including V-OSD 500/500 with QA's desk OSD (the vendored one is #361).
   - **The deviation from §5a(4) is accepted:** the arm counts are as specified. It only means that a better gate cannot be derived from what is on file (§2).
2. **No arm is buildable with the old gate.**
   - At `nhard` ≤ 24 the best arm gets **86** of 724 G5, only +12 over plain BP with b2 over 25 points (74).
   - Even the cheapest arm, BP b2 at the probe, projects about **6 to 12 false decodes a night** on a strong-only retry.
   - That is against my §5 guide of about 108 true and ≤ about 1 false. **Neither the OSD arms nor today's 54-row BP rule is buildable as measured.**
3. **But the desk had none of lean's own publish filters.** Lean publishes only through text de-duplication and `IsPlausibleMessage` (`src/OpenWSFZ.Ft8/Ft8Decoder.cs:866`), then the region mapping. The NW-LARGE false counts are therefore an **upper** figure for what lean would publish. How much those filters remove is not known.
4. **The real finding: a working OSD finds far more true messages, and the problem is separating them.**
   - At `nhard` ≤ 40, amp OSD2 b2 gets **209** of 724, against 75 for the best BP arm (2.8×). At that limit the false rate is about 6 % of attempts.
   - The `nhard` gate is also biased against the erasure arms: it counts erased bits as hard errors (QA §5: the median of true OSD words is 33–35 counted that way, and 22–31 over non-erased bits).
   - **Whether a discriminator exists is the single open question for #347.**
5. **What amp did:** under BP it beat dB without erasure (6 against 0, SR3). With b2 or OSD it adds little at ≤ 24, and up to +41 at ≤ 40. It is not a lever on its own.

## 2. The one step left, offered to the Captain: GATE-SEP (desk, about 45 min, no build)

QA re-runs the two strongest OSD arms (amp OSD2 b2 25, and dB OSD1 b2 25), recording **every** accepted word on G5, CW and NW-LARGE with these features:
- **soft distance:** the sum of |LLR| over non-erased bits where the word disagrees with the hard decisions, normalised by the total |LLR|;
- **`nhard` over non-erased bits**;
- the OSD order and the number of flipped bits;
- **lean's own publish filters:** whether the text passes `IsPlausibleMessage` (`Ft8Decoder.cs:866`, with the grammar store as the daemon has it), and the region mapping as the daemon applies it. QA's (k) names the exact calls and FILE:LINE at `b9ac3af1`.

Report, for the OSD-extra true words (true under OSD, not under BP) against the NW false words:
- the false per million attempts at the cut that keeps **50 %, 75 % and 90 %** of the OSD-extra true words, using the soft distance alone, and the soft distance plus lean's filters;
- the live-scale expected false a night (strong-only retry, round 0 and all rounds) at each cut;
- the same for plain BP b2, with lean's filters only. That answers whether the cheapest rule becomes buildable once lean's own filters apply.

**How I will read it:**
- **Buildable:** a cut keeps ≥ about 60 OSD-extra G5 words, or BP b2 with lean's filters, with expected false ≤ about 1 a night. Then I specify one decoder change (Developer: a working OSD written from the published method plus the gate, or the BP retry, with unit tests and one replay that measures live false decodes, true gains and CPU). The Captain decides.
- **Not buildable:** no cut gets there. Then #347 closes with evidence: *"the strong misses are recoverable in principle (OSD finds 2.8× more), but nothing tested separates them from false decodes at a usable rate"*.

## 3. Ledger (scored at ruling time)

| # | outcome |
|---|---|
| SR1 best at ≤ 24 ≥ 108 | ❌ MISS (86) |
| SR2 OSD2 adds ≥ 30 over BP, dB b2 probe | ❌ MISS (+9) |
| SR3 amp beats dB, BP none probe | ✅ HIT (6 against 0) |
| SR4 NW false = 0, every probe arm ≤ 24 | ❌ MISS (2) |
| SR5 81 adds < 10 over 25 | ✅ HIT (+1) |

My two HYPOTHESISED calls about the size of the OSD gain at the strict gate (SR1, SR2) both missed. That is the "findable fix" bias again: OSD does find the messages, but the strict gate rejects them.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
