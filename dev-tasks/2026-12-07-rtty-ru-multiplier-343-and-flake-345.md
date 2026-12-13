# Developer task: RTTY Roundup state/province multiplier (#343) and the FR-115 T10 flake (#345)

**From:** QA, 2026-12-07. **Authorised by:** the Captain ("let's start with #343, #345").

## Branch

`feat/rtty-multiplier-343`, from `qa/sprint-343-345` (local; `main` `1fc5fefb` plus this file and one spec scenario). Commit
locally. Do not push. One combined PR; QA opens it.

Code locations below are at `1fc5fefb`: the multiplier drop is `message.c:359` (comment `:345-348`); the serial-only form check is
`Ft8Decoder.cs:1500` and `:1543`; the publish-then-log order is `CatPollingService.RigControl.cs:174-175`; the flaky assertion is
`RigControlTests.cs:317`.

## Part 1: #343, render the multiplier

**The blocker named in the issue is gone.** The published protocol description (Franke, Somerville, Taylor, QEX July/August 2020,
Appendix A) says: `s13` 8001 to 8065 encode US states and Canadian provinces through `states_provinces.txt` in its reference [14],
and places that archive's contents in the **public domain**.

- Archive: `https://www.arrl.org/files/file/QEX%20Binaries/2020/ft4_ft8_protocols.tgz`
- SHA-256 as fetched by QA on 2026-12-07: `19d680a2676490a829245b90d386b72c8f2ea857fcaff3c872a7bcd9ba784f84`

The table, as the file gives it (65 entries; entry 1 is `s13` = 8001; trailing pad spaces are not printed):

```
AL AK AZ AR CA CO CT DE FL GA   HI ID IL IN IA KS KY LA ME MD
MA MI MN MS MO MT NE NV NH NJ   NM NY NC ND OH OK OR PA RI SC
SD TN TX UT VT VA WA WV WI WY   NB NS QC ON MB SK AB BC NWT NF
LB NU YT PEI DC
```

Check it against the archive yourself before typing it in.

1. `native/ft8_lib_vendor/ft8/message.c`, `ftx_message_decode_arrl_rtty`: render 8001 to 8065 as `[TU; ]<call1> <call2> [R ]<RST> <abbr>`.
   8000 and 8066 and above stay unrendered, and the check must stay **before** `unpack28` (no call saved from a dropped payload).
   Replace the comment that says the table is not available. Keep the no-truncation length check correct for 2 and 3 letter entries.
2. `src/OpenWSFZ.Ft8/Ft8Decoder.cs`, `JudgeContestForm`: accept a four-digit serial **or** an abbreviation from the same 65-entry set
   as the last token. Match the set exactly, not "2 or 3 letters". No other change to the filter.
3. Record the source (URL, SHA-256, public domain) next to the table and in `native/ft8_lib_vendor/PROVENANCE.md`. Update FR-147 in
   `REQUIREMENTS.md`.
4. Clean-room as before: read no WSJT-X source. Say so in the commit message.

### Tests

- Every one of the 65 values round-trips through the **real native library** and passes `IsContestFormMessage`. One test over both
  keeps the C table and the C# set from drifting. Write the expected list in the test independently, from the archive.
- 8000, 8066 and 8191 render nothing. This replaces `ArrlRtty_MultiplierIsNotRendered`.
- One `TU;` + `R` case and one three-letter entry (`NWT` or `PEI`).
- `ContestFormConsumerTests`: a multiplier text, with and without `MyCall`, starts and advances nothing (FR-150).

## Part 2: #345, the flake (test only, no `src/` change)

QA's reading of the cause: `CatPollingService.RigControl.cs`, `PollRigAsync` publishes the reading (`_rigState.SetReading`) **before**
`LogObservedChange` writes the line. The test waits on the reading, so it can assert on the log before the line exists. The production
order is harmless; leave it.

In `tests/OpenWSFZ.Daemon.Tests/RigControlTests.cs`, `ChangeLog_OneLinePerSetAndPerObservedChange`, use the harness's manual mode
(`manualPolls: true`, `WaitFirstPollAsync`, `StepAsync`), which returns only after the whole poll has finished. This also fixes the
jitter assertion, which today can pass before the line it forbids would have been written.

Then look through the rest of that file and its sibling rig tests for the same pattern (wait on the reading, then assert on the log
or a broadcast) and fix what you find. List what you changed. To show the cause, a temporary delay between the two lines in `src/`
should make the old test fail and the new one pass; do not commit the delay.

## Rules

- **Do NOT run ASan/UBSan/fuzz locally.** No bare delays in committed tests.
- `Q`-prefix calls only; no radio maker or model name.
- Do not start the station daemon or touch its config directory or any serial or audio device.
- Bump the shim version and `VERSION`; commit before `check_version_bump.py` reads them.

## Acceptance

The tests above green and the full unfiltered suite green. No replay: the night on file holds no multiplier message.

## Hand-back

To the QA session: commit SHAs, test counts, the shim version chosen, and anything done differently.
