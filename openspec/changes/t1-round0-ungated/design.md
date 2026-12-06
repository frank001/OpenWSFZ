## Context

Architect spec `qa/rr-study/2026-12-06-1636-architect-to-qa-spec-t1-round0.md`; evidence in the T1-DESK ruling and report (see `proposal.md`). The Captain, 2026-12-06: "let qa create or add to a gh issue for the study of the damaged bits ... spec it for QA" (the issue is #347, parked).

## QA's (k) on the spec's section 0 (code on `main` `4be08ccb`; all confirmed)

- `ftz_decoder.c:452`: `b_state = (f1b <= CF_T1_DB) ? FTZ_B_NEW_GATED : FTZ_B_GATED_OUT`.
- `:1638`: round 0 takes only `FTZ_B_NEW_GATED`; `:1639`: a residual round goes through `ftz_residual_b_accept` (`:789-797`), which takes `GATED_OUT` when `ungated_on` and marks the row.
- `:1654-1655`: the fail list counts a `GATED_OUT` row as decoded only when `round > 0 && ungated_on`.
- `:1039`: `ungated_on` is read from `FTZ_FLAG_RESIDUAL_UNGATED = 8`. Flag bits 1 to 128 and 256 are in use; 512 is free.
- Counters: `:1759` increments `st->n_ungated` and the round's `rs->n_ungated` for any hit with `ungated` set, so a round-0 ungated row is counted with no struct change; the `s3` log line prints the total (`Ft8Decoder.cs:820`).
- **Audio mode (the spec's open point).** `bothAudio` (`Ft8Decoder.cs:627`, `:939`) gates only the residual flags (`:628`, `:947`). Round 0 tier B runs on the original audio in every mode. So the new key applies **unconditionally**, except `effort = fast` (`NoTierB`: no tier B in any round).
- The probe outcome of a published candidate comes from the publish step (`po > 0`, `:690`), so a round-0 ungated row shows as published, not as `FTZ_PG_F1B`.

## Decisions

- **D1 The take rule.** In the round loop: `if (round == 0) b_take = (b_st == NEW_GATED) || (b_st == GATED_OUT && primary_ungated_on)`, with `b_ungated_row = 1` for the `GATED_OUT` case. Residual rounds unchanged.
- **D2 The fail list.** Extend `:1654-1655` to `(b_st == FTZ_B_GATED_OUT && ((round > 0 && ungated_on) || (round == 0 && primary_ungated_on)))`.
- **D3 No struct change.** One new bit in `ftz_params_t.flags`; the params version does not change (its meaning is unchanged); the managed `LeanCycleParams` gains one member, written into the wire flags where the residual flag is.
- **D4 Test seam.** `ftz_residual_b_accept` is a test export that makes the residual rule unit-testable. If a round-0 `GATED_OUT` fixture is hard to synthesise, extract the round-0 rule the same way (a tiny pure function and a test export); say so in the hand-back.
- **D5 Default true** (Captain, 2026-12-06: "option 1", after QA's OFF/ON whole-night replay: net +423 matched, +153 unmatched rows, decoder CPU +1.3 %). The first build was false; the follow-up flips the default in `DecoderConfig` (constructor and `init`) and the tests that assert absent-key behaviour. A configuration file without the key therefore gets the ungating on after the upgrade.

## Risks

- More round-0 publications mean more rows to the decode panel and PSK Reporter. They are decodes of real messages (T1-DESK: 96.6 % exactly WSJT-X's text), but about 28 per night on this data match nothing. QA's replay counts them.
- A round-0 ungated row now counts as decoded in the fail list, so a later round's fit-skip rule skips fitting near it: an effect on subtraction, measured by the replay (CPU, matched gained and lost).
