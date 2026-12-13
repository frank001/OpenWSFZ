# QA review (HK-039): TX-safety sprint (#261, #312, #213, #233, #189, serial CAT PTT)

Reviewed-commit: a3714a31e0e71476e5cbbfc622a279abf38a559d
Verdict: APPROVED

Range `aeb88dbb..a3714a31` (`feat/tx-safety-sprint`; base `main` `b4cdb668`). Spec: Architect
`2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md`; QA additions K1 to K3.

## Result

- First head `1c82c5bf` returned with two changes, both done in `a3714a31`:
  - R1: a failed unkey stays retryable (`CatPttController.KeyUpAsync`).
  - R2: a failed or cancelled key gets an unkey on the same connection (`CatPollingService.KeyAsync`), which covers
    the rigctld path.
- Read: serial CAT command sets (chosen only from the connection's own probe; K1, K2 present), the guard (switch first,
  release never refused, output device resolved before PTT; `AudioDeviceInfo.Available` defaults to true), status and
  `cat_status` fields, Settings save rules (K3), nothing rebuilds `TxConfig` and loses the new switch.
- Developer's additions to the spec accepted: unkey before closing a keyed link; `tx.transmitAllowed` posted only when
  changed; the "may still be transmitting" alert clears on the next release; `ptt.method` added to the FR-076 value list.
- NFR-019 and NFR-021 greps of the added lines: no maker names, no non-`Q` calls.

## Not covered

- Nothing was tried on a radio (antenna disconnected). The serial CAT PTT rests on the manual and fake ports.
- Switching transmitting off does not stop a transmission already running.
- The new page notices were not checked at phone size.
- The CAT "radio does not answer" sentence also appears when rigctld itself is down (the spec's table has no row for it).
- One flaky test seen once by the Developer: #337.
- QA has not mutation-tested the new tests. The full suite and `pre_merge_check` are run on the commit to be pushed.
