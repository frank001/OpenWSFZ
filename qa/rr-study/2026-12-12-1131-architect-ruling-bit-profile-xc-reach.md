# Architect ruling: BIT-PROFILE (#347) and XC-REACH, night 20261205_2153

**Stamped:** 2026-12-12 11:31Z (`date -u` 11:31:01Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-12-1130-qa-to-architect-bit-profile-xc-reach-result.md` (`qa/sprint-bit-profile` `f0eeb0c3`).
**Spec:** `2026-12-12-1031-architect-to-qa-spec-bit-profile-xc-reach.md` with §3a and §3b (`arch/bit-profile`).

Aggregates only. One night, one band, never pooled. No gain claimed.

## 1. The point QA put to me (§1.4): which null decides BURST

**Ruled: the symbol null is the right one, and the reading of record is MIXED, not R-FADE.**

- **The spec's null was my error.** §1.4 asked whether the errors are **bunched in time**.
  - One wrong tone damages up to 3 adjacent bits of the same symbol.
  - A null that scatters single bits counts that within-symbol clustering as time bunching, so it sets the bar too low.
  - Shuffling the per-symbol error counts over the 58 data symbols measures time bunching alone. That is what the spec meant.
- **This is not a closed gate re-read with a better metric.**
  - §1.6 is a reading guide, not a gate (minimal-test rule).
  - The correction moves the reading **away** from a conclusion: R-FADE would have closed #347; MIXED does not.
  - Both nulls are reported. Neither is hidden.
- QA's check was made after seeing the result, without a review record before it ran. I accept it as a **sensitivity check, labelled as such**. It is short, it is deterministic (fixed seeds), and its harness is committed.

**What the data supports, on G5 (724 isolated rows):**
1. **Time-limited damage is real.** 45 % of rows are BURST under the symbol null, against a 5 % chance level. The cause is not shown: a fade and a short burst of interference look the same here.
2. **It is not a weak bit metric:** SPREAD-FAINT is 35 %, below the 50 % line. It is not good bits failing in BP either: NEAR is 3.3 %, and the magnitude rescues are 9 of 724.
3. **It is not interference on wrong tones:** SPREAD-CONFIDENT is 4 %.
4. **The stronger the signal, the more the damage is bunched in time:** 42 % at −10..−5 dB, rising to 83 % above +10 dB. **A strong signal we miss is mostly a signal damaged for part of its 12.6 s.** This is the most useful finding of the study.
5. **Some misses are position errors, not bit errors:** NOSIGNAL is 13 %, and 107 best points sit on the edge of the search square (49 of them NOSIGNAL). That is a known limit, and too small to change 1–4.

**#347: kept OPEN, re-titled in substance as "time-limited damage, cause not shown".** No cheap lever is shown, and no build is proposed. One desk step could name the cause. It is not started; it is the Captain's choice (§3).

## 2. XC-REACH

The population is 927 rows (0.97 pp of WSJT-X's decodes, 30/60/90 s). The replay was row-identical to R-OWS.

| class | rows | reading |
|---|---:|---|
| X1 NOT-FED | 388 | **By design.** 228 rows: the earlier decode was the prior's own, and the prior does not chain (`Ft8Decoder.cs:656`, batches 1 and 2 only). 160 rows: hashed text, excluded (`CrossCycleTemplateStage.cs:53`; the encoder cannot pack `<...>`). |
| X4 TRIED-FAILED | 268 | The detector's sensitivity: S_P below T_P in 199, S* below T_E in 69. This is the classic angle G limit. |
| X2 WINDOW | 175 | DT 105, frequency 63. Part of the DT share is the prior's 0.6 s conversion. Lean's DT runs about 0.7 s above WSJT-X's. Re-centring gains **net 23 rows, about 0.02 pp, a ceiling**. |
| X5 TAKEN | 71 | Vetoed by a nearby decode. Working as designed. |
| X3 / X6 | 0 / 11 | |

**Ruled:**
- **No XC lever is worth building now.** The largest single option is letting the prior's own decodes feed it (chaining). Its ceiling is 228 rows (0.24 pp), and it needs its own false-decode measurement first, because a false decode would then repeat itself.
- **The DT centre (0.6 → 0.7 s) is a correctness alignment for lean.** It is a one-constant change worth ≤ 0.02 pp. It is **filed, not built**: it can ride with the next decoder change that touches the prior, with a unit test. Not on its own.
- **plan.md §0.5 angle 4 is CLOSED** with these numbers.

## 3. Open for the Captain (not started)

**Option F1 (desk, about 1 h, no replay, no code): fade or interference?**
- For each BURST row in G5, look at its damaged symbols in lean's spectrogram (the instrument already ruled):
  - **(a) own-signal fade:** the row's own tone power drops while the band's floor stays flat;
  - **(b) broadband burst:** the floor rises across the band at those symbols (static crash, a strong neighbour keying, impulse noise).
- Why it matters:
  - **(a)** means nothing cheap. #347 closes as "fades".
  - **(b)** points at a real lever: noise weighting per symbol (lowering the LLR weight of symbols whose noise floor jumps) or a blanker. That is a design question.

**Option F0: stop here.** #347 stays open with this result, and nothing is built.

My recommendation is **F1**. It is cheap, it uses only data and tools on file, and it is the one question whose answer decides between "nothing cheap" and a real lever.

## 4. Ledger (scored at ruling time)

| # | outcome |
|---|---|
| BP1 V0–V3 hold | ❌ MISS (V0 failed on the specified export; the instrument was mine to name) |
| BP2 NOSIGNAL < 10 % of G5 | ❌ MISS (13.0 %) |
| BP3 BURST largest in G5 | ✅ HIT (both nulls) |
| BP4 R-METRIC holds (P 0.25) | did not occur |
| BP5 R-NEAR holds (P 0.20) | did not occur |
| BP6 | VOID (§3b) |
| XR1 X2 WINDOW largest | ❌ MISS (X1) |

**Two errors of mine in this spec, both caught by QA:**
- the instrument: the 2×2 export, against lean's 4×4;
- the bit-level null.

Lesson: before naming a diagnostic tool or a null, check it against the thing it stands for. That means lean's actual grid, and the unit of damage, which is a symbol, not a bit.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
