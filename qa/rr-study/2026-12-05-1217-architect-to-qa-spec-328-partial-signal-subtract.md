# Architect to QA: issue #328. Subtract a signal that is only partly inside the window

**Stamped:** 2026-12-05 12:17Z (`date -u` 12:17:08Z, when drafting began). **To: QA.** QA writes the OpenSpec change and
the Developer handoff (HK-015, HK-000). The Developer implements in a separate session (HK-011). QA does the HK-039
review and the push. Branch `arch/partial-signal-subtract-328`, off `origin/main` `39b4fe99` (v1.7; local, docs only).
`native/` is unchanged since `37897ef3` (shim 20260087).

**The Captain, via QA, 2026-12-05:** *"give the go on #328. if it isn't specced yet, ask the architect to spec it"*.

🔴 **A native fix, always on, no setting.** A fit whose whole search range lies inside the window must give **exactly**
today's result, bit for bit (§2 R3). Only fits that today return "no valid fit" at an edge change.
🔴 **Candidate thinning is out of scope.** The only evidence against it is synthetic, and it was adopted for a gain on
real audio. Do not change it in this change.
🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests and QA's review, **one** replay (§4), numbers reported, he
decides. **No local ASan/UBSan/fuzz runs** by the Developer.

## 0. Evidence this rests on (`origin/main` `39b4fe99`)

- **QA's diagnosis** (issue #328; `qa/rr-study/results/2026-12-03-37897ef-LINUX-sol-STATION/s7-diagnostic-replay.md`):
  on `sol` every S7 and S8 signal arrives about 0.2 s before the window starts. As recorded: 242 fits, **20
  subtracted**. Every successful subtraction had a positive start time. The same audio delayed 0.5 s gave 307 fits and
  244 subtracted: S7 129 → 190 / 215, S8 50 → 55 / 60, S3c-E50 0 → 32 / 32, with 0 unmatched decodes in every arm.
  **That is a synthetic delay applied to synthetic signals, not the fix**: it shows what is lost, not what the fix will
  recover.
- **The rule that skips a position.** The fit tries a start position `base_start + k × 12` samples for k = −100 … +100
  (±100 ms in 1 ms steps), where `base_start = round((decoded DT + τ0) × 12 000)` and τ0 = −0.16 s
  (`subfeas_fit.h:56`, `subfeas_fit.c:1353`). A position is skipped if `start < 0 || start + N_TX > SUBFEAS_PCM_LEN`
  (N_TX = 151 680 samples = 12.64 s, PCM_LEN = 180 000). That rule is in three places: the reference fit's step 1
  (`subfeas_fit.c:778`), and `dt_candidate_valid` (`:714-718`), which the production fit's steps 1 and 3 use and the
  reference fit's step 3 uses. If no position is left, the fit returns 0 and the entry point returns **−3, "no valid
  fit"** (`:1359`). The lean engine counts that as `n_fit_none` and adds nothing to the residual
  (`ftz_decoder.c:1300`). So **only start positions from 0 s to 2.36 s can ever be
  subtracted.**
- **The envelope assumes the whole template lies on audio.** `lp_envelope` divides the smoothed `x · conj(r)` by
  `den_tab`, the 0.32 s Hann window's sum over the template's own N_TX samples (FIT-COST F3a, `subfeas_fit.c:371-390`,
  used at `:1080`). For a signal partly outside the window, `x` is zero outside, so within 0.16 s of the window edge the
  gain would come out up to about half of the true gain. Simply letting the position through (R1 alone) would therefore
  under-subtract the edge.
- **The public fit contract** (`subfeas_fit.h`): analytic and `out_shat` buffers are SUBFEAS_PCM_LEN long, and
  `out_shat` is zero outside the fitted signal. Managed code binds these exports (`Ft8LibInterop.cs:737-760`, tests).
  **The contract must not change.**
- **The early candidate limit.** `ftx_find_candidates` scans `time_offset` from −10 to 19 symbols, i.e. a start
  from −1.6 s to +3.04 s (`native/ft8_lib_build/patched/ft8/decode.c:305`). The loop is **shared by FT8 and FT4**
  (protocol switch at `:292`). Symbols outside the waterfall are already handled: the sync score skips them (`:175`,
  `:241`) and the likelihood extraction gives them zero LLR (`:366-367`, `:392-393`). So a wider range needs no change to
  extraction. S3c-E50 arrives at about −1.76 s, one symbol beyond the limit, so no round produces a candidate for it.
- **A hard-coded copy of that range.** `ftz_grid_capacity` assumes 30 time offsets (`ftz_decoder.c:931-935`). The
  thinning wrapper sizes its scratch from it. If the range widens and this does not follow, the whole-grid call is
  capped short. That changes thinning's input without anyone noticing.
- **On air** (QA, four November nights at the station, OpenWSFZ's own logs): 0.8 to 1.3 % of decodes start before
  0 s, and 0.4 to 2.0 % are at DT ≥ 2.5 s. How much lies hidden under them was not measured. **Expect a far smaller
  effect on air than on `sol`**, where the sweeps put every signal at the early edge.

## 1. What it does

1. **Edge fit:** a decoded signal that starts before the window or ends after it is fitted on the part that lies inside
   and subtracted there. Today it is decoded and published but left in the audio.
2. **Earlier first candidate (FT8):** the candidate search starts at −2.08 s instead of −1.6 s, so a signal that
   arrives up to about 2 s early can be decoded in the first place.

Both are in one change: one shim bump and one era instead of two, and the replay measures them together. Each has
its own unit tests.

## 2. Requirements (for the Developer, via QA)

**R1. Edge positions are valid.** A fit candidate position is valid if its segment overlaps the window
[0, PCM_LEN) by at least **N_TX / 2 samples** (6.32 s). Samples of the segment outside the window count as
**zero** (no audio). This applies in steps 1 and 3 of both the production and the reference fit, and in step 2's held
position. The overlap floor is a guard only: every position the candidate search can produce (R5) overlaps by more than
10 s. **How** is the Developer's choice: for example, a zero-padded copy of the analytic signal in the fit's workspace,
built only when the fit's ±100 ms range touches an edge, or clipped loop bounds. Constraints:
- the public signatures and buffer contracts in `subfeas_fit.h` are unchanged;
- a fit that never touches an edge does no extra work (no copy, no extra pass);
- no shared or global state: each fit uses only its leased workspace;
- the pool's bytes-per-workspace figure is reported in the handoff if it grows.

**R2. The envelope uses only the part inside the window.** For a fit at start `s`, the envelope's denominator at
template sample i is the Hann window's sum over the template samples j that are **inside both** the template and the
window (0 ≤ s + j < PCM_LEN). For a fully inside fit that equals today's `den_tab[i]` exactly, so R3 holds. The
numerator already sees zeros outside. `out_shat` is written **only** at indices in [0, PCM_LEN). Everything else stays
zero, as the contract says. Where the denominator is below the existing 1e-12 floor, the gain is zero, as today.

**R3. Fully inside fits are unchanged, bit for bit.** If every position of a fit's ±100 ms range lies inside the window,
the fit's `out_shat` and its five `out_params` are **bit-identical** to `39b4fe99`, in both production and reference
mode. **Straddling fits** (some positions valid today, some not) may change: today they choose among the inside
positions only. That is the same defect, and fixing it is intended. The handoff report gives their count on the
fixture.

**R4. Reference mode follows the same rule.** `fine_fit_with_drift_ref` gets the same edge rule and envelope, so the
FIT-COST tolerance tests (`LeanEngineFitCostTests`) still compare like with like, now including edge fits.

**R5. FT8's candidate search starts at −13 symbols (−2.08 s).** In `ftx_find_candidates`, the lowest `time_offset`
becomes a **protocol-keyed constant**: FT8 −13, **FT4 unchanged at −10**. The upper bound (19) is unchanged.
`ftz_grid_capacity` derives its count from the **same constants** (FT8: 33 time offsets), not from a literal. A
compile-time check or a unit test ties the two together. The Developer reports the change in per-cycle
candidate-search time on the test fixture. (Why −13: −1.76 s needs −11, and two more symbols give margin. At −13 a
signal has lost its first Costas array and 6 data symbols, 18 of 174 bits, which then have zero LLR. Decision value,
§6.)

**R6. Test seam.** `ft8_subfeas_set_edge_fit(int on)`, default **1**, exported like `ft8_subfeas_set_test_park`.
0 restores today's validity rule and envelope exactly. Never set in production. Not thread-safe against fits in flight
(same note as `set_reference_mode`). It exists for test 2 (§3) and its positive control. The R5 range has no seam: the
replay compares builds.

**R7. Count edge fits.** Each residual round counts the fits that used an edge position (`fit_edge`), next to
`n_fit_none`. It is appended **at the end** of the existing per-cycle `lean:` log line as `fit_edge=N`, so existing log
parsers keep working (QA checks the parsers in `qa/` during the (k) review). Counts only (HK-037).

**R8. Build and docs.** Bump `FT8_SHIM_VERSION` (from 20260087), rebuild `libft8.dll` and `libft8.so` (macOS by CI), and
update the managed shim-version check. `REQUIREMENTS.md`: a new FR (the next free one, FR-133 at `39b4fe99`) covering R1,
R2 and R5. `VERSION` 1.7 → 1.8. No config key, no README settings row.

## 3. Tests (unit, the Developer's)

1. **Edge fit works.** Synthesise a zero-noise FT8 signal from its own tones (as the fit self-test does,
   `subfeas_fit.c:1453` onward) that starts at −0.2 s, at −1.9 s, and at +2.6 s (ends at 15.24 s, past the window).
   Each fit returns **0**, and the residual energy **inside the window** is at most 1 % of the signal's in-window energy.
   That is the self-test's own bar (`:1525`, set for a zero-noise exact-model round trip), here applied to the in-window
   part. **Positive control:** with the seam at 0, the same inputs return −3.
2. **Fully inside fits unchanged (the key test).** On the existing fit fixtures and a fixture cycle of recorded audio,
   for every fit whose range lies inside: `out_shat` and `out_params` are bit-identical with the seam at 1 and at 0, in
   both modes. Also, the whole lean cycle (rows and residual) on a fixture where **no** fit touches an edge is identical
   with the seam at 1 and at 0. Say which fixture and that it has no edge fits.
3. **Envelope at the edge.** For test 1's −0.2 s signal, the fitted gain over the first 0.16 s inside the window is
   within **10 %** of the synthesised gain. **Positive control:** with the denominator forced to today's `den_tab`, the
   gain at the edge sample is about half (show the check can fail). 10 % is a decision value.
4. **Earlier candidate.** A synthetic FT8 signal starting at −1.9 s is decoded by lean round 0 and then subtracted
   (test 1's criterion). The FT4 range is still −10 (assert the constant). The grid capacity equals the range times
   bins times sub-positions (assert).
5. The existing FIT-COST tolerance tests, pool tests and lean engine tests pass unchanged, apart from expected values
   that R5 changes. **Each such value is listed in the handoff with the reason.**

## 4. QA steps

1. **(k) review** of the OpenSpec change against this spec, and an HK-039 review of each Developer commit.
2. **No separate run on the synthetic case.** The next routine `sol` R&R sweep on this build reads S7, S8 and S3c-E50
   as usual; PE2 and PE3 are scored from it. QA's harness `_qa-scratch\s7-diag` (`sol`'s recorded audio as recorded,
   minutes) is there if the Captain wants that figure sooner: **his call, not a step of this spec**.
3. **The one replay (real audio):** choose a **busy** recording, after listing every `artefacts\` folder with WAVs
   (standing rule). Run the new build and `39b4fe99` on the same cycles. Report as point figures:
   - decodes per cycle, pooled and per density bin, and the difference;
   - decodes found by only one build (counts by build, aggregates only, HK-037), and the share of the new build's extra
     decodes that start before 0 s or after 2.36 s, or sit next to such a signal in frequency (descriptive);
   - `fit_edge` per cycle; `n_fit_none` per cycle, old against new;
   - lean cycle wall time, median / P90 / max (name the CPU).
   Real audio has no truth, so there is **no false-decode rate**. Say so. Results go to
   `D:\Projects\claude\OpenWSFZ\qa\rr-study\results\` (standing rule).
4. `pre_merge_check` once, before push (HK-006). Push on his go.

## 5. Eras and measurements

- **A new era** starts at the first daemon start on this build. Live decode figures are never pooled across it.
- **R&R sweeps:** S7, S8 and S3c read differently from this build on. On `sol` the change will be large (every signal
  at the early edge). Trend rows across the era are not comparable. Say so in the first sweep's report.
- The new `fit_edge=` field (R7) shows how often the edge path runs live.

## 6. Limits, stated in the report

- **Decision values, not measured:** the −13 symbol limit, the N_TX/2 overlap guard, test 3's 10 %.
- **On air the gain is small:** 1 to 3 % of decodes sit at an edge, and what lies under them is unmeasured. The
  replay (§4.3) gives the first real-audio figure.
- **A partial fit uses less audio:** at the −2.08 s limit about 10.5 s of the 12.64 s signal is inside. How good the
  fit is on so much less audio is tested on synthetic signals only (§3.1, §3.3).
- **Not addressed:** the three-signal stack (S7 P2, 0 / 15), candidate thinning (P15), why the removed classic decoder
  read higher on `sol`, and a Windows sweep's different capture offset.
- **FT4:** its range is deliberately unchanged. When FT4 receive is built (multi-mode plan), its own limit is decided
  there.

## 7. Decisions

- **The Captain's, 2026-12-05 (via QA):** the go on #328; spec it.
- **The Architect's calls, open to his veto:**
  - **Both edges** (start before 0 s and end after 15 s), as QA proposed.
  - **The early limit in the same change** (one shim bump, one era), at **−13 symbols** for FT8 only.
  - **No setting:** it is a defect fix, and fully inside fits are unchanged by construction (R3).
  - **Thinning stays out** (QA's proposal; synthetic evidence only).
  - **The one replay is on real audio** (§4.3): it is the one that says what changes on his station. The synthetic
    case is read from the next routine `sol` sweep (§4.2); a quick re-check on `sol`'s saved audio only if he asks.

## 8. Predictions (blind; scored at the ruling)

| # | prediction | P | class |
|---|---|---:|:---:|
| PE1 | §3.2: fully inside fits are bit-identical (seam on/off) on the first build | 0.80 | C |
| PE2 | next `sol` sweep on this build (§4.2): S7 ≥ 180 / 215 with thinning on (the 0.5 s-delayed replay read 190) | 0.70 | C |
| PE3 | same sweep: S3c-E50 ≥ 28 / 32 (the delayed replay read 32, with no symbols missing; here 11 are) | 0.55 | H |
| PE4 | §4.3 (real audio): decodes per cycle rise, pooled, by more than 0 and by at most 1.0 % | 0.65 | C |
| PE5 | §4.3: median lean cycle wall time rises by at most 5 % | 0.80 | C |

*Architect. Docs only; `git diff --stat -- src/ native/` is empty.*

## 9. Ruling on QA's (k) review (C1 to C4)

**Stamped:** 2026-12-05 12:20Z (`date -u` 12:20:45Z). QA's review: local `qa/328-partial-signal-subtract` `099fb0bc`
(review, OpenSpec change `partial-signal-subtract`, Developer task). ACCEPTED with C1 to C4. **All four accepted as QA
wrote them.** They bind the OpenSpec change and the Developer task.

- **C1, accepted.** Test 3's positive control cannot use the R6 seam: at 0 the seam restores today's validity rule, so
  the edge fit returns −3 and there is no gain to check. The control is a temporary, test-only mutation that forces
  today's `den_tab` with the edge rule on. My §3.3 wording implied the seam would do it.
- **C2, accepted.** `fit_edge` is the total over the residual rounds **and** the cross-cycle round (same fit, same
  rule).
- **C3, accepted.** The expected `lean:` line in `LeanEngineWiringTests.cs:281` changes (the appended field). A
  reserved stats int may carry the count.
- **C4, accepted.** In §4.3, "next to" means **within 50 Hz** (about one FT8 signal's width). Decision value, used for a
  descriptive figure only.
- **C5 (QA's ruling, 2026-12-05, sent after the review), no objection.** `LeanEngineFitCostTests` C1 goes red on one
  synthetic case (seed 100) that R1 makes fittable. The cause predates this change: the test's dt convention plus τ0
  puts every one of its 36 synthetic signals about 3,100 samples from the nominal position, outside the ±1,200-sample
  search. So those cases compare the two fits on noise peaks, where coarse-to-fine and the full scan may legitimately
  differ. QA's ruling stands: the bars are unchanged and applied to the same population as before; return codes must be
  equal for all cases; **new in-range cases (fully inside and edge) are added**, which is what R4's like-with-like
  needs; the fixture is not re-based; there is a comment at `Signal()`. Note for the record: until now the tolerance
  tests never compared the two fits on a signal inside the search range.

*Architect. Docs only; `git diff --stat -- src/ native/` is empty.*

## 10. Ruling on the replay (§4.3)

**Stamped:** 2026-12-05 13:21Z (`date -u` 13:21:42Z). QA's report: `qa/rr-study/results/2026-12-05-328-replay/report.md`
(`qa/328-partial-signal-subtract` `73674d5a`; build `f0d5f6bc`, shim 20260088, HK-039 APPROVED). 400 real cycles, one
night (23/24 Sep), the station's decoder settings. **Accepted as reported; descriptive, no bar.**

- **The fix works on real audio:** "no valid fit" 0.750 → 0.000 per cycle; 1.008 edge fits per cycle. +0.81 % decodes
  per cycle (41.91 → 42.24): 160 rows found only by the new build, 24 only by the old one. 61 % of the new-only rows lie
  within 50 Hz of an edge row, against 2.3 % for shared rows. 159 of the 160 come from later rounds, where subtraction
  acts. That is the mechanism as specified.
- **Against WSJT-X's log** (the Captain's addition, a comparison, not truth): 118 of the 160 are in WSJT-X's same cycle
  (74 %), and 15 of the 24 lost rows are too. So at least **+103 net rows** that WSJT-X also saw.
- **No cost:** median lean wall 951 → 943 ms, P90 unchanged, max +15 ms; nothing abandoned.
- **The 24 lost rows** are not examined. A changed residual alters the later rounds, so some churn is expected. 24
  against 160 is not a reason to hold the change.
- **The 8 new-only rows inside the window that WSJT-X never lists** (5 %, against 1 % of shared rows) may be weak real
  signals or false decodes; this cannot tell. 0.02 per cycle. Recorded as a limit.
- **The −13 symbol limit stays**, with one check first. 14 new-only rows start earlier than −1.6 s (QA's correction: 20
  such rows in the new build in all; the other 6 the old build also has). The 14 are one message, at a fixed
  1053-1055 Hz, in the same slot phase for 13 minutes. Random false decodes do not repeat one text like that, **unless
  an a-priori pass supplied the text**: an AP decode can repeat a fixed hypothesis. So, **before the push, QA reads the
  provenance tag of those 14 rows** from the existing per-row files (a lookup, not a run).
  - **No AP tag:** −13 stays, as specified.
  - **AP tag:** this goes to the Captain as a choice. Keep −13 (S3c-E50 can be reached; possibly 14 false rows in
    400 cycles, 0.08 % of rows), or set the limit back to −10 (E50 stays 0 / 32; the rest of this change is
    unaffected). Each option is one constant.
  That WSJT-X lists none of the 14 is consistent with both readings, so it decides nothing here.
  - **Result (QA, 2026-12-05, report `6987b7be`): no AP tag on any of the 14. −13 stays.** QA had to repeat the new
    arm to get the tag, and the rows were identical to the first run. 8 of the 14 come from the cross-cycle template
    stage, which can also repeat a text, but only one it has already decoded. The other 6 (5 ordinary, 1 coherent
    fallback) are independent decodes, and the first of the 14 is ordinary. Six independent decodes of one text at one
    frequency over 13 minutes are not what random false decodes look like. The template rows follow from a real seed.
- **Accepted deviations:** C5 (§9). Test 2's committed form is synthetic plus an opt-in local WAV test, because the repo
  has no recorded-audio fixture (and NFR-021 keeps real audio out of git).
- **Predictions:** PE1 HIT (the Developer reports bit identity on the first build, and QA's HK-039 review approved it);
  PE4 HIT (+0.81 %); PE5 HIT (−0.8 %); PE2 and PE3 open until the next `sol` sweep.

*Architect. Docs only; `git diff --stat -- src/ native/` is empty.*
