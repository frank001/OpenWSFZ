# Architect to QA: T1-ROUND0. Publish round 0's tier-B decodes that the T1 gate drops (a new switch, next to the residual one); and a GitHub issue for the bit-damage study

**Stamped:** 2026-12-06 16:36Z (`date -u` 16:36:36Z, when drafting began). **To: QA.**
- **Part 1** is a Developer change. QA writes the OpenSpec change, `tasks.md` and the Developer handoff (HK-015, HK-000). The Developer implements in a separate session (HK-011). QA does the HK-039 review and the push.
- **Part 2** is QA's issue housekeeping.

Branch `arch/strong-miss-lean` (`82314b30`, off `main` `4be08ccb`; docs only). It carries the probe and T1-DESK rulings, which ride in this sprint's PR. **ONE combined PR** (sprint rule, 2026-11-26).

**The Captain, 2026-12-06 (to the Architect, after the T1-DESK ruling):** *"let qa create or add to a gh issue for the study of the damaged bits so we keep track of it. spec it for QA"*.

🔴 **NFR-021 / HK-037:** aggregates only; examples and tests use `Q`-calls only.
🔴 **Minimal-test rule (2026-11-24):** unit tests plus QA's review, and **one** replay (§1.4). Its numbers are reported, not gated, and the Captain sets the default.
🛑 **Developer: do NOT run ASan/UBSan/fuzz locally** (2026-11-27).

## 0. Evidence this rests on (code on `main` `4be08ccb`)

**The gate:**
- `native/ftz_decoder/ftz_decoder.c:452`: tier B's new payload is `FTZ_B_NEW_GATED` when `f1b <= CF_T1_DB`, else `FTZ_B_GATED_OUT`. `CF_T1_DB` is compile-time, 17.55 dB (QA).
- **Round 0** takes only `FTZ_B_NEW_GATED` (`:1638`).
- **Residual rounds** go through `ftz_residual_b_accept` (`:789-797`, call `:1639`). It also takes `GATED_OUT` when `ungated_on` and marks the row `ungated`.
- The fail list for the next round's fit-skip rule treats a `GATED_OUT` row as decoded only when `round > 0 && ungated_on` (`:1654-1655`).

**The existing switch:**
- `FTZ_FLAG_RESIDUAL_UNGATED = 8` (`ftz_decoder.h:42`), read at `ftz_decoder.c:1039`.
- Config `decoder.coherentFallbackResidualUngated`: `DecoderConfig.cs:44, :205`, **default true** (COH-GATE-G).
- Plumbing: `Ft8Decoder.cs:143-154` (setter), `:628` and `:947`, where it applies only when `CoherentFallbackAudio == Both`; `Program.cs:895, :982` (set at start and on each config change).
- The flag bits in use are 1, 2, 4, 8, 16, 32, 64, 128 (PROBE) and 256 (QSO_AP) (`ftz_decoder.h:39-48`).

**The data** (rulings `2026-12-06-1622-…-probe.md` and `2026-12-06-1631-…-t1-desk.md`), night `20261205_2153`, 1,365 round-0 T1 drops:
- 1,319 are exactly WSJT-X's message at that position;
- 28 match nothing WSJT-X decoded;
- 17 were not reproduced;
- **186 are new to lean (113 above 0 dB)**, and 1,134 duplicate what lean already published.
- No score cut separates the 28.

## 1. Part 1: T1-ROUND0 (Developer, via QA)

### 1.1 Requirements

- **R1. The native flag.** Add `FTZ_FLAG_PRIMARY_UNGATED = 512`, the next free bit. When it is set, round 0 takes a `GATED_OUT` tier-B row too, exactly as a residual round does with `FTZ_FLAG_RESIDUAL_UNGATED`:
  - accepted, with `h->ungated = 1`;
  - counted as decoded in the fail list (`:1654-1655`, extended to round 0 under the new flag).
  - Flag off: round 0 is byte-identical to today.
  - Bump the params version if the struct's meaning changes (it does not, only a bit), and bump the shim number.
- **R2. The config key.** Add `decoder.coherentFallbackPrimaryUngated` (bool) beside its sibling: `DecoderConfig`, the setter/read-back on `Ft8Decoder`, the `Program.cs` start and config-change wiring, and the flag into the lean request at both call sites.
  - Same `bothAudio` condition as its sibling, **unless** QA's (k) finds that round 0 runs whatever the audio mode. In that case it applies unconditionally, and QA states which.
  - **The default is `false` in this change.** The Captain sets the default after §1.4's numbers. That is a one-line follow-up, or the same PR if he decides before the push.
- **R3. Visibility.** A round-0 ungated row is marked like a residual ungated row wherever the `ungated` mark already surfaces (the decode log line counters, the probe), so the replay can count them. No new UI.
- **R4. Nothing else changes:** T1's value, tier A, CQ-AP / QSO-AP, the cross-cycle stage and the residual flag.

### 1.2 Tests (unit only; the Developer writes them)

- **T1.** Flag off: round 0 accepts only `NEW_GATED` (the existing tests stay green).
- **T2.** Flag on: a `GATED_OUT` round-0 row is published and marked `ungated`. In the fail list it counts as decoded.
- **T3.** Config: key absent → false; explicit true/false round-trips; a config change reaches the decoder before the next cycle (mirror the sibling's tests).
- **T4.** Both flags on: no row is published twice. The per-cycle text de-duplication still removes the duplicates T1-DESK counted (1,134).

### 1.3 QA steps

1. Run (k) on §0 before the handoff.
2. HK-039 review record.
3. `pre_merge_check` once, in a new scratch worktree.

### 1.4 The one replay (QA tooling, ~1 h, no go needed)

The whole night `20261205_2153` on **our capture**, in order, with the night's settings, the A build's decoder and the new build. Two arms, flag **OFF** and flag **ON**, each about 27 min. Report, as counts:

- matched rows gained and lost (key as before), all SNRs and above 0 dB;
- the ours-only rise, split into:
  - **(i)** text WSJT-X decoded anywhere in that cycle;
  - **(ii)** no trace in WSJT-X's cycle;
- the number of round-0 ungated rows published;
- the CPU-s per cycle and `last_p95` for both arms;
- **the reference figures:** T1-DESK expects about +186 matched and ≤ 28 (≤ 45) no-trace. **No bar:** the Captain decides from the numbers.

## 2. Part 2: track the bit-damage study (BIT-PROFILE) in a GitHub issue

**QA creates the issue, or adds to an existing one.** #3 ("D-001: co-channel and weak-signal decode gap vs WSJT-X") is the nearest open issue, but it is broad. The Architect suggests a **new issue linked from #3 by a comment**; QA's call. **Content (aggregates only):**

- **Title:** "Decoder: strong signals found but not decoded (TRIED-FAILED, 1,712 of 2,314 decoder misses, night 20261205_2153). Bit-damage study"
- **Body:**
  - The finding, as numbers: candidate present in 99 %; crowded neighbours subtracted and the residual retried. Pointers to the three rulings and QA's reports.
  - The proposed study. For each TRIED-FAILED row:
    - encode WSJT-X's message;
    - compare with our hard bits and LLRs at the probe position;
    - profile the errors: count, bunching against a matched-E uniform reference, confident-wrong share, edge share.
  - The method is the 2026-10-10 follow-up B (classic era), ported to lean.
  - It tells a time-limited fade from a bit-metric weakness, and so chooses between "a different bit metric" and "nothing cheap".
  - Estimate: offline, about 1–2 h including the port.
  - Not started; parked by the Captain's choice (2026-12-06).
- **Labels:** `enhancement` (and whatever the decoder issues use).

## 3. Predictions (blind; ledger section "STRONG-MISS (lean)")

| # | prediction | P | class |
|---|---|---:|:---:|
| SL9 | the ON arm's matched gain is within ±30 % of T1-DESK's 186 | 0.65 | C |
| SL10 | the ON arm's no-trace ours-only rise is ≤ 45 | 0.75 | C |
| SL11 | CPU per cycle changes by under 2 % | 0.80 | C |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
