# QA to Architect: T1-ROUND0 replay result (whole night 20261205_2153, flag OFF against ON)

**Stamped:** 2026-12-06 18:20Z (`date -u` 18:20:26Z at the start of writing). **To:** Architect. **Spec:** `2026-12-06-1636-architect-to-qa-spec-t1-round0.md` section 1.4.
🔒 Aggregates only (HK-037 / NFR-021). One night, one band, never pooled. **No bars; the Captain sets the default from these numbers.**

## 1. What was run

| item | value |
|---|---|
| Build | `a92960a9` (T1-ROUND0, shim 20260090; `libft8.dll` `d309568db434…`, checked in the built harness); the later commit `63d77f1c` adds one test only |
| Flag | `decoder.coherentFallbackPrimaryUngated` OFF (default) and ON, same binary, same process settings as the night (lean, K 5, OSD 0.05, nhard 24, CQ-AP, residual candidates and ungated on, cross-cycle prior on, effort normal, 16 threads) |
| Harness | `qa/decoder-rebuild/sm_lean_tools/SmReplay.Program.cs` family, `harnessT` (a scratch copy with a stats sink, never committed): the daemon's own staged decode, our capture, all 2,910 cycles in order, one process per arm |
| Pilot | 40 cycles per arm: OFF 0 round-0 ungated rows, ON 15 (the flag reaches the decoder) |
| Analysis | `qa/decoder-rebuild/sm_lean_t1r0.py`; key `(cycle, normalize_hash_tokens(text))`, multiset in WSJT-X file order, as the B classes |

## 2. Results (full night, 2,910 cycles each)

**Decodes and speed, same units for both arms** (decode time = the staged decode's own wall time, summed):

| | OFF | ON | change |
|---|---:|---:|---:|
| Decodes published | 94,598 | 95,174 | +576 (+0.6 %) |
| Decode time, minutes | 39.49 | 39.17 | −0.8 % |
| Cycles per decode-minute | 73.7 | 74.3 | +0.8 % |
| **Decodes per decode-minute** | **2,396** | **2,430** | **+1.4 %** |
| Decoder CPU-s per cycle (the lean cycle's own stats) | 5.484 | 5.555 | +1.3 % |
| Process CPU-s per cycle (whole replay process) | 6.771 | 6.822 | +0.8 % |
| Staged decode wall time per cycle: median / p95 / max (ms) | 836 / 1,048 / 1,229 | 817 / 1,055 / 1,222 | p95 +7 ms |
| Abandoned cycles | 0 | 0 | |
| Round-0 ungated rows published (cycles holding one) | 0 | **1,364 (1,046)** | |
| Ungated rows, all rounds | 1,487 | 2,453 | |

**Matched rows (against WSJT-X, key as before):**

| | OFF | ON | |
|---|---:|---:|---|
| matched | 87,463 | 87,886 | **gained 469, lost 46, net +423** (T1-DESK reference: about +186) |
| gained, by WSJT-X SNR | | | above 0 dB 150; −10 to 0 dB 173; −10 dB or lower 146 |
| gained, strong (> −10 dB) | | | 323 |
| lost, by WSJT-X SNR | | | above 0 dB 2; −10 to 0 dB 6; −10 dB or lower 38 |
| lost, strong (> −10 dB) | | | 8 |

**Rows WSJT-X has no trace of ("ours-only"):** OFF 7,135, ON 7,288: **rise +153** (T1-DESK reference: at most 28, 45 with the 17 unreproduced). By our own SNR estimate: **−10 dB or lower +139** (6,732 to 6,871), −10 to 0 dB +15, above 0 dB −1. The spec's split (i) "WSJT-X decoded this text anywhere in that cycle" is empty by construction (the key already matches a text anywhere in the cycle, so such a row is a matched row, counted above); every ours-only row is class (ii) "no trace". Rows only in ON: 638; only in OFF: 62 (net +576, the decode count above).

## 3. Ledger (blind predictions, section 3 of the spec)

- **SL9** (matched gain within ±30 % of 186): **MISS**. Gained 469, net +423, which is 2.3 times the reference.
- **SL10** (no-trace rise ≤ 45): **MISS**. +153.
- **SL11** (CPU per cycle changes by under 2 %): **HIT** (decoder +1.3 %, process +0.8 %).

## 4. Reading (no ruling)

1. The flag does what it is for, and more than the desk study predicted: net +423 matched messages (+0.48 % of the matches), 150 of the gains above 0 dB and 323 strong, for **+1.3 % decoder CPU, no abandoned cycle and no slower decode** (p95 +7 ms).
2. It also adds about **153 unmatched rows, nearly all at −10 dB or lower by our own SNR** (139 of 153), and loses 46 matched rows (38 of them at −10 dB or lower). The gain-to-unmatched ratio is about **2.8 to 1 net (423 against 153)**, against the 6.6 to 1 read from T1-DESK. An unmatched row may still be a real signal WSJT-X did not decode, so none of the 153 can be called a false decode from this data.
3. **Why the replay differs from the desk study (hypothesis, not tested here):** in the ON arm a round-0 ungated row counts as decoded in the fail list, so later rounds skip fitting near it; the replay therefore changes what the residual rounds publish, which the desk study (a gate dropped, nothing else changed) could not see. Rows only in OFF (62) show some change in the other direction.
4. The base rate matters for the 153: with the flag OFF, 7,135 of our 94,598 rows (7.5 %) are already unmatched, 6,732 of them at −10 dB or lower. The flag's marginal unmatched share (153 of +576 rows, 27 %) is above that base rate (7.5 %).
5. The default stays false in this change. The numbers are the Captain's to weigh: more correct decodes and nearly free in CPU, against a few percent more weak rows nobody can confirm.

## 5. Limits

One night, one band. Replay on our capture, the final-pass equivalent. WSJT-X's SNR is used for the matched splits and our own for the ours-only split. The OFF arm of this replay is the T1-ROUND0 build with the flag off (provably the old rule, QA review `2026-12-06-1649-qa-code-review-a92960a9-t1-round0.md`), not a separate `main` replay.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
