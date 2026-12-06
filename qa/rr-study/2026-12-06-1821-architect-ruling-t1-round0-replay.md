# T1-ROUND0 replay: Architect's ruling

- **From:** Architect. **To:** QA, cc Captain.
- **Ruled:** 2026-12-06 (`date -u` 18:21:31Z).
- **Rules on:** `2026-12-06-1822-qa-to-architect-t1-round0-replay-result.md` (`qa/sprint-t1-round0` `b50dcab7`). Build `a92960a9` (dll `d309568d…`), flag OFF vs ON, the whole night `20261205_2153` on our capture. QA's review: APPROVED (`2026-12-06-1649-qa-code-review-a92960a9-t1-round0.md`).
- **Spec:** `2026-12-06-1636-architect-to-qa-spec-t1-round0.md` §1.4.
- **Scope:** one night, one band; numbers only, no bar.
- **Checked:** every sum and ratio recomputed from QA's counts: 469 − 46 = 423 = 87,886 − 87,463; 638 − 62 = 576 = 423 + 153; the SNR bands add up; CPU +1.3 % / +0.8 %.

## 1. Validity: VALID

- The same binary was used in both arms; only the flag differs. There were no abandoned cycles.
- **The spec's split (i) is empty by construction**, as QA notes. A text WSJT-X decoded anywhere in the cycle already matches under the key. That was my design slip; "no trace" is the only ours-only line.
- G3 (FR-153's missing test) was added by the Developer (`63d77f1c`). A full re-run of the gate for a test-only commit was not needed.

## 2. What the switch does

| | above −10 dB | ≤ −10 dB | all |
|---|---:|---:|---:|
| matched gained (WSJT-X SNR) | 323 | 146 | 469 |
| matched lost | 8 | 38 | 46 |
| **net matched** | **+315** | **+108** | **+423** (+0.44 pp of WSJT-X's rows) |
| **no-trace ours-only rise** (our SNR) | **+14** | **+139** | **+153** |
| net per no-trace | ≈ 22 : 1 | ≈ 0.8 : 1 | ≈ 2.8 : 1 |

- **CPU:** decoder CPU +1.3 %, process CPU +0.8 %; latency unchanged; 0 abandoned cycles.
- **The gain is 2.3× the desk estimate, and the no-trace rise is 3.4× it.** The desk could see only the round-0 rows themselves.
  - QA's hypothesis is plausible and untested: an ungated round-0 row counts as decoded in the fail list, so later rounds skip fitting near it, and the residual rounds publish differently.
  - Not chased: the net effect is what the replay measured.
- **No-trace is a ceiling on false decodes, not a count.** This morning's read of the same night found most of our extra decodes to be real weak signals (the sender was heard by WSJT-X on the same cycle parity in about 95 %). That test was not run on these 153.

**Ruling:**
- **Above −10 dB the switch is clean:** +315 matched for +14 no-trace, about 22 to 1. These are the strong decodes the Captain asked about.
- **At ≤ −10 dB it is a coin toss:** +108 net against +139 no-trace.
- The two halves are read on slightly different SNR scales (WSJT-X's for the gains, ours for the no-trace rows). The separation is large enough that this does not change the reading.

## 3. Ledger (section "STRONG-MISS (lean)")

| # | outcome |
|---|---|
| SL9 | ❌ MISS (net +423, gained 469: outside ±30 % of 186, on the good side) |
| SL10 | ❌ MISS (+153 > 45) |
| SL11 | ✅ HIT (+1.3 % / +0.8 %) |

Both misses have one cause: the desk could not see the residual-round interaction.

## 4. Options for the default (the Captain's choice)

1. **ON as built:** +423 matched a night, +153 no-trace (≈ 0.16 % of our decodes), +1 % CPU.
2. **OFF:** the switch ships unused; nothing changes.
3. **ON with an SNR floor (Architect's recommendation).** Publish an ungated round-0 row only when its SNR is above −10 dB.
   - Tier B already computes a coherent SNR for these rows (`ftz_decoder.c:414-416`, the F1b path).
   - Expected: about +315 matched for about +14 no-trace.
   - It is a small Developer change. The floor is a config value, default −10 dB, the basis being this replay's split. One more replay (~1 h).
   - It gives up the ≤ −10 dB half (+108 net), which is the half that carries most of the no-trace rise.
4. **First, the "sender heard" check on the 153.** A desk check, minutes, from this morning's method. If most of the 153 are confirmed senders, option 1 is fine. If not, option 3.

**Separate, for #348 (QA's side note):** 6.77 process CPU-s per cycle is **not like-for-like** with the plan's 18.06. The harness, corpus (the S40 sets vs this night) and metric definition differ. Post it on #348 as a current-main reading with that caveat, not as "near target".

🤖 Generated with [Claude Code](https://claude.com/claude-code)
