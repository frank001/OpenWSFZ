# Developer task: serial CAT sends no carriage return (live failure of the TX-safety sprint)

**From:** QA, 2026-12-05. **Authorised by:** the Captain's sprint go ("take that sprint including #312"); this fixes a
defect in it that his live test found. Spec: Architect, **section 10** of
`qa/rr-study/2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md` (byte table included).

## Branch

`feat/tx-safety-sprint`: fast-forward to `qa/sprint-tx-safety` (the commit holding this file), then commit locally.
Do not push.

## What failed

On `31f10b78`, serial CAT with the CAT-command PTT dropped the link on the first poll after the unkey-on-connect (3 of
3). The radio treats a `\r` as a command and **loses the command written straight after it**, an unkey included.

## Do

Section 10, A10.1 to A10.4, with tests T21 to T25:

1. No `\r` on any serial CAT command (probe, poll, `TX;` read, sets). Remove the "firmware needs the CR" comments;
   rewrite the `PostConnectSettleDelay` comment (the value stays).
2. The reader skips a lone `?` or empty reply within the same 500 ms. A skipped reply confirms nothing.
3. The release retries `TX0;` once on a timeout or malformed read-back too; still bad = Error plus the page reason;
   never throws because of a read.
4. `CreateConnection` / `RigModelFactory.Create` pass the logger factory; a test on the production construction path.
5. Rewrite the tests that assert `FA;\r` or `TX;\r`. `openspec/specs/cat-control/spec.md` is already updated by QA;
   check `REQUIREMENTS.md` for `\r` wording.

## Rules and acceptance

As in `2026-12-05-tx-safety-sprint.md`: fakes only, **no real serial port and no daemon against the station config (the
station is live and the antenna is now connected)**, no radio maker or model names, `Q`-prefix calls only. Also run
`python tools/check_test_delay_sync.py` and `python tools/check_version_docs.py`. Full unfiltered suite green.

## Hand-back

To QA: commit SHA, test counts, anything done differently.
