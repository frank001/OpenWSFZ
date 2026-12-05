Requirements and details: the Architect's spec (§1 = what, §2 = tests T1 to T20) and `design.md` (K1 to K3).
Tests first; unit tests only; fake ports and clock; `Q`-prefix calls only; test names start with the FR number.

## 1. Transmit switch (FR-134; spec A1 to A6)

- [x] 1.1 Tests T1, T2.
- [x] 1.2 `tx.transmitAllowed`, guard refusal, test endpoint, status field, main-page line, startup log, `PttRefusedException` message.

## 2. Serial CAT PTT (FR-135; spec B1 to B8; K1, K2)

- [x] 2.1 Tests T3, T5 to T12. T6 also covers "cancelled during the read" and "IOException on the read" (K1; the unkey write uses `CancellationToken.None`). One test: a stale reply in the buffer does not confirm (K2).
- [x] 2.2 Command set from the probe, read-back, release path, gate refusals, lock release in `finally`.
- [x] 2.3 Rewrite (do not delete) the old `TX;`/`RX;` tests. Remove maker names from `SerialCatConnection.cs` and `CatPollingService.cs`.

## 3. CAT failures on the page (FR-136; spec C1 to C4)

- [x] 3.1 Tests T4, T13.
- [x] 3.2 Probe validity, log lines, `cat_status.reason`, refusal sentences, setup note.

## 4. Running PTT method (FR-137; spec M1 to M5)

- [x] 4.1 Tests T14 to T17.
- [x] 4.2 `pttMethodRunning`, test endpoint and button, conditional `ptt` in the save, change summary, stale comment.

## 5. Unlisted device kept (FR-138; spec E1, E2; K3)

- [x] 5.1 Test T18, including that the posted friendly name is the stored one.
- [x] 5.2 Synthetic option for capture and output.

## 6. TX output device by name (FR-139; spec F1 to F3)

- [x] 6.1 Test T19.
- [x] 6.2 Resolution in the guard, before PTT.

## 7. Housekeeping and verification

- [x] 7.1 `REQUIREMENTS.md` FR-134 to FR-139 and history row 1.95; update FR-056 and FR-112 wording where it says `TX;`/`RX;`; `VERSION` 1.9.
- [x] 7.2 Full unfiltered `dotnet test OpenWSFZ.slnx -c Release` (T20); the web tests; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main`; TraceabilityCheck. Do NOT run ASan/UBSan/fuzz locally.
- [ ] 7.3 QA: HK-039 review of each Developer commit; NFR-021 and NFR-019 grep of the whole diff.
- [ ] 7.4 QA: `pre_merge_check` in a new worktree; push on the Captain's go. No replay, no live check.
