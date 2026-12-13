# QA code review: OSD-WEAK

Reviewed-commit: e365d70aa10d45fcf09e64dfdc4957033e2a972d

Verdict: APPROVED

Developer commit on `feat/osd-weak`, on `qa/tb-recheck` `cb10a5e4`. Read: the diff of `ftz_decoder.{c,h}`, the managed layer, `REQUIREMENTS.md`, and the new and changed tests. Tests not re-run by QA here (Developer: all ten assemblies pass, 0 failed); `pre_merge_check` runs them before the push.

Checked against spec `2026-12-13-1513` with amendment 1, and `openspec/changes/osd-weak/design.md`:
- **As measured (§1):** round 0; no tier result; tier B `FTZ_B_NO_CRC` with V3 run; score below 14; V3's raw LLRs only, copied before BP, the later sets passing NULL; one `ftz_osd_decode`, then CRC-14 and non-zero through a helper now shared with the rescue (same statements). No start variants, no BP.
- **D4:** tier OSD through the rescue's return-only rows; the managed gate loop is unchanged. Rescue hits are placed before weak hits, so a full result array and a payload tie both favour the rescue.
- **D5:** `b_freq` / `b_dt`. **D6:** either flag allocates the path; the cross-cycle request clears `OsdWeak`; the partial-pass request is built without it (tested); no tier B, no step; an absent key reads false.
- **D7:** new 32-byte block, `total_cpu_us` includes it. **D8:** same job and deadline check.
- **Tests:** positive case present (rescue off), eligibility, refusals, off/on row equality, gate refusal, state untouched.
- **Binary:** committed `win-x64/libft8.dll` hashes `409851e400dab26c9df95c9093cea0881b881726cc75e1f081715584318106ab`, as handed back.

Notes, none blocking:
- A weak row's SNR is the spectrogram estimate at the candidate (as rescue rows), not tier B's coherent SNR.
- The time to assemble the rows is charged to the rescue when both are on.
- The `published` / `osd_gated_out` counts cover both steps.
- Old binary against new with the key off: the Developer's 587 synthetic rows were identical; the replay's OFF arm is the check on real audio.
