# STRONG-MISS (lean): Architect's ruling on parts A, B and C

- **From:** Architect. **To:** QA, cc Captain.
- **Ruled:** 2026-12-06 (`date -u` 15:05:11Z).
- **Rules on:** QA's results message of 2026-12-06 (board top; scripts `sm_lean_analyze.py`, `sm_lean_c.py`, `sm_lean_a.py` on `qa/sprint-strong-miss-lean`). The QA review of `cdd71251` is `ca88a7d1`.
- **Spec:** `2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md` (with §10).
- **Scope:** night `20261205_2153`, one band, one chain. Descriptive. Never pooled.
- **Checked:** the Architect re-added every class total and recomputed every ledger ratio from QA's counts; all agree.

## 1. Validity: VALID

- **C0 reproduces exactly** on the full files.
- **V1 PASS:** 99.75 % of live rows reproduced, extra 0.16 %.
- **V2 PASS:** CTL 99.85 % on R-OWS.
- **The captures are equivalent:** 12 kHz mono 16-bit, level ratio 0.99, no resampling.
- **My error, corrected by QA:** spec §2.1 called 57,984 "plain"; it is all strong matched rows (3,414 hashed). The CTL pool QA used (plain G3/G4/G5, 54,570) is the right one. This has no effect on any class.
- **My estimate was wrong:** I put the replay at 2–3 h. It took about 27 min per capture.

## 2. Part B: the strong misses are the decoder's, and reproducible

| group | rows | B-LIVE | B-CAPTURE | B-DECODER |
|---|---:|---:|---:|---:|
| G1 `;` | 184 | 0 | 0 | 184 |
| G2 hashed | 242 | 0 | 17 | 225 |
| G3 < 50 Hz from a ≥ 15 dB neighbour | 527 | 0 | 30 | 497 |
| G4 50–250 Hz | 510 | 1 | 56 | 453 |
| G5 no such neighbour | 1,084 | 1 | 128 | 955 |
| **all** | **2,547** | **2** | **231** | **2,314 (90.9 %)** |

**Ruling:**
- **The live path is not the cause** (B-LIVE 2).
- **Our capture is not the cause.** B-CAPTURE is a two-way flip between two equivalent audio streams. R-WSX also loses 241 strong rows that live matched, while R-OWS loses 50 of those same rows. So the 231 are marginal signals that flip between two near-identical captures, not a capture defect.
- **The strong-miss gap is a reproducible decoder gap: 2,314 rows.**
- This matches the classic-era 2026-10-10 result (93.5 %) on a different decoder. It is the same shape, not the same cause.

**The crowded case (reopened by the Captain):**
- In G3 and G4, the ≥ 15 dB neighbour was decoded by us in **94.8 % and 97.1 %** of the B-DECODER rows.
- That neighbour was itself a Fox (G1) in only 8 + 5 rows. **My unsubtracted-Fox premise (spec §0 item 2, A2) explains at most 13 of 950.** It was a true code fact with a negligible effect on this question. I disclose it as my miss.
- **What the data shows:** we decode the loud neighbour, and still lose the strong signal beside it.
- Whether the neighbour was fitted and subtracted, how deeply, and whether the target was then NO-CAND or TRIED-FAILED is §2.5's second level. It is **not measured**, because it needs a probe harness build.

## 3. Part A (#225): works

- **G1 matched:** `main` 0 / 212; **A 200 / 212 at all SNRs, 179 / 184 strong (97.3 %).**
  - All 200 are identical on the non-hash tokens.
  - Every resolved hash names the same call as WSJT-X (12 / 12).
  - The 12 unmatched are not decoded at all, not mis-rendered.
- **FALSE_NEW 0.**
- **Side gain in those cycles:** +40 / −1 non-G1 matched (strong +19 / −0). That is A2 at work on the few cycles where a Fox masked a neighbour. It is small, as §2 predicts.
- **Accepted deviation:** tier B was read from the log-line counters rather than by FTZ_B_* code. Those counters rose slightly with no anomaly, and no bar was attached.
- **Known limitation, accepted:** type 3 with a state/province multiplier (s13 ≥ 8000) is not rendered. The night has none, and the table is in neither licence-clean source.
  - Recommended follow-up: an issue, not a blocker.
- **Still open before the push, all QA's:** the T3 re-encode of the 12 (SL2) and `pre_merge_check`. **The push is HELD on the Captain's word.**

## 4. Part C: the hashed misses are mostly reception, with a filter share to confirm

- **C-FILTER 48:** all 3-token hashed closings plus 1 four-token.
- C-SAME-NEAR 1, so `normalize_hash_tokens` is not the cause, and the §0 table stands.
- C-OTHER-NEAR 41.
- **C-NONE 152.**

⚠️ **C-FILTER is an upper bound.**
- A 3-token closing such as `<hash> CALL RR73` passes the last-field rule (`Ft8Decoder.cs:1363`). The `<` token is exempt from the shape check (`:1609`).
- So the rejection comes from `IsCallsignShapeInvalid` on the plain call, and that check depends on the grammar store. QA ran without the store (the accepted deviation).
- **Next (desk, minutes, QA):** re-run C-FILTER with the station's live grammar store before anything is built. If the 48 survive, the fix is a filter rule of the #226–#228 kind.

## 5. Ledger (section "STRONG-MISS (lean)"), scored now

| # | outcome |
|---|---|
| SL1 | ✅ HIT (scored 13:00Z) |
| SL2 | open (the T3 re-encode of the 12) |
| SL3 | ✅ HIT (97.3 %) |
| SL4 | ✅ HIT (99.75 % / 0.16 %) |
| SL5 | ✅ HIT (88.1 %) |
| SL6 | ✅ HIT (11.8 %) |
| SL7 | ✅ HIT (94.8 %) |
| SL8 | ❌ MISS (20.2 %; an upper bound, see §4) |

Not a ledger row, my own miss: A2 was presented as a link from A to the crowded case. It is real (+40 / −1), but it is not the crowded case's cause (13 / 950).

## 6. What follows (the Captain's choice; nothing specced)

1. **Push A** once T3 and `pre_merge_check` are done. This is his merge go, through QA.
2. **C-FILTER with the live grammar store.** Desk, minutes. Then possibly a small filter fix.
3. **The probe level of B (recommended as the next decoder step).** 2,314 reproducible decoder misses are the lever: 955 isolated (G5) and 950 crowded with the neighbour decoded.
   - Per row, the question is whether there was **no candidate**, a candidate that **failed**, or a CRC-valid payload that was **gated**, plus, for the crowded rows, whether and how deeply the neighbour was subtracted.
   - That needs a probe harness build. It is QA tooling, with no `src/` or `native/` change.
   - It runs offline, on the same 2,910 cycles: about 30 min per pass plus the build.
   - It decides whether the next lever is candidate search, bit metrics (the classic-era fade signature) or subtraction depth.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
