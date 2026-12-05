# QA review (HK-039): callsign rule, restart links, leader address, two flaky tests, colour-palette editor

Reviewed-commit: 737fe4315b75e6c288e737d21393c0944946a8bf
Verdict: APPROVED

Range `391ba5b0..737fe431`. Spec: Architect `2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`
(§9 K1-K3, §10 green waterfall).

## Result

- Palette store: file names come only from validated names; reserved device names refused; colour values matched by an
  anchored pattern before they reach CSS; writes are temporary-file-then-rename.
- Loader: fetches with the API key, injects a style element, applies nothing on failure, honours the parent's
  `?palette=default`.
- Callsign rule: one `BaseCallsign`; the parsed-callsign result is unchanged for every slash shape.
- `leaderUrl`: refused on save when the body sends it; ignored with one Warning when a stored value is bad.
- #337: test-only race (wall-clock stamp against a fixed clock). #338: product race (queued-reply timer not closed by
  `StopAsync`), fixed.
- Developer's judgement calls (1) to (4) accepted.
- Greps: no maker names (one hit is `encodeURIComponent`), no non-`Q` calls, no non-documentation addresses.

## Screenshot checks (QA, scratch daemon, no audio, no CAT)

- Token commit `9af4a54e` against `5dd4da7b`: 24 of 24 views identical; stylesheet with every token substituted:
  1366 = 1366 entries, 0 differences.
- Green commit `f7acde0c` against `9af4a54e`, waterfall masked: identical on the repeat run (the first run's two
  differences were timing noise; a version compared with itself also showed one).
- Head `737fe431` against `0497775f`, waterfall masked: main, logs, radio and login identical; 10 Settings views differ
  (restart links, and the new tab). Spec §10's "only the waterfall differs" does not hold for Settings.
- Colours tab driven once: preview, two contrast warnings, no page errors, `NUL` and a bad value answered 400.

## Notes

- The "Colours" tab wraps to a second row at 1280 px, which moves Settings content down by 30 px.
- Choosing a palette applies it at once and drops unsaved edits without asking (spec E6: switching reverts).
- Not audited: other background services that rely on `ExecuteAsync` for cleanup (the .NET 10 behaviour behind #338).
