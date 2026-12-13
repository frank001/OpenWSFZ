# QA (k) review and P0 of the #252 step-1 spec

**Stamped:** 2026-11-30T16:19Z (`date -u`). **Spec:** `qa/rr-study/2026-11-13-2238-architect-to-qa-spec-252-radio-control-safety.md` (Architect, `72aa7ef9`). **Verdict: ACCEPTED, with amendments A1 to A5**, all carried into `openspec/changes/radio-control-rigctld/design.md`. No (k) refusal: every pre-registered check in the spec is mechanical (T1 to T19 are tests, W1 to W4 are reported, not gated).

## FILE:LINE on `origin/main` `6611c0cd`

All §0 citations hold (IRadioConnection.cs:12-13, :23; RigctldConnection.cs:28, :84, :119, :127; RigModelFactory.cs:38-44; CatConfig.cs:53, :61, :84, :90, :96; CatPollingService.cs:45, :96, :258, :390, :471-475, :531; PttConfig.cs:53, :96; Program.cs:615, :621; CatPttController.cs:149; SerialRtsDtrPttController.cs:169; QsoAnswererService.cs:1713; QsoCallerService.cs:1393; WebApp.cs:345, :364-365, :1153, :1214, :1269, :1926; QsoRecord.cs:54; AdifLogWriter.cs:170; TxConfig.cs:159; FR-110 the last in use). **One wrong cite: NFR-019 is `REQUIREMENTS.md:342`, not `:335`** (A5).

## P0: §1 against Hamlib 4.7.2, `rigctld -m 1`

Installed outside the repo at `D:\Projects\claude\_qa-scratch\hamlib\x\hamlib-w64-4.7.2\bin` (release zip checksum equals the published MD5). Every §1 line holds; details and three surprises in `design.md`. PR1 ("no contradiction") **scored: holds in substance** (no contradiction of a stated fact), but §1 was silent on three points that matter: the daemon must validate range and mode itself (`RPRT 0` for `RFPOWER 1.5` and `BOGUS`), the dummy's mode list omits a token it reports, and `RFPOWER(` must be matched as a whole token. Not yet done: P0-station (the transceiver's own caps, `rigctl --dump-caps -m <N>`), which needs the Captain's go and the model number.

## Findings and amendments

| id | finding | resolution |
|---|---|---|
| A1 | `docs/cat-control-operator-guide.md:114-116,125,320` name makers and models (NFR-019, merge-blocking), and R12 edits that file | scrubbed in the same commit; source comments naming a protocol family are pre-existing and left |
| A2 | `IPttController` has no keyed state, which D1 and R7 need | `RigPttGuard` decorator always installed, tracks `IsKeyed` |
| A3 | the interlock's behaviour with a connection that cannot report was unspecified (it would refuse everything, silently) | refuse with `rig-state-unknown`, as specified and tested; the cap check only when a cap is set |
| A4 | R2 restart on a launch-field change could kill `rigctld` while keyed, the case R3 warns about | defer to the unkey; daemon stop does not wait (T18) |
| A5 | NFR-019 cite line | `:342` |

Licence (R13): an optional external tool that is not distributed needs no `THIRD-PARTY-NOTICES.md` line; QA confirms again at the HK-039 review.

Predictions scored so far: PR1 above; PR2 to PR4 open.
