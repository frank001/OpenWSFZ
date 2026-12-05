Requirements: the spec, Parts A to D, with §9. Tests first; unit tests only; `Q`-prefix calls and `192.0.2.x`
addresses only; test names start with the FR number where there is one.

## 1. Restart links (FR-141; Part A, K1)

- [x] 1.1 Test T1, with a passphrase-only change.
- [x] 1.2 Hint without link; "Go to Restart Daemon"; `remoteAccessRestartDue`.

## 2. Callsign rule (FR-142; Part B)

- [x] 2.1 Tests T2 to T6.
- [x] 2.2 `BaseCallsign`, letterless refusal, CQ caller in C# and `main.js`, visibility and grammar store.

## 3. Leader address (FR-143; Part D)

- [x] 3.1 Tests T8, T9.
- [x] 3.2 Save validation, load and relay handling.

## 4. Flaky tests (Part C; #337, #338)

- [x] 4.1 Name each race with FILE:LINE (commit message; report it to QA for the issue).
- [x] 4.2 Fix at the cause (T7), a product race in the product. If a race cannot be named, change nothing and say so.

## 5. Verification

- [x] 5.1 `REQUIREMENTS.md` FR-141 to FR-143, history row 1.96; `VERSION` 1.10.
- [x] 5.2 Full unfiltered suite (T16), web tests, `openspec validate --all --strict`, version, traceability and test-delay checks.
- [ ] 5.3 QA: HK-039 review, NFR-021/NFR-019 greps, `pre_merge_check` in a new worktree.
