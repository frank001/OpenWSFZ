Requirements: the spec, Part E, with §9. Tests first; unit tests only; `Q`-prefix calls only; test names start with the
FR number.

## 1. Token clean-up (FR-146; E5) — its own commit, before any editor code

- [ ] 1.1 Tests T13, T15.
- [ ] 1.2 Tokens by role with groups and labels; `spectrum.js` and `waterfallHistory.js` read them.
- [ ] 1.3 Hand back this commit's SHA: QA compares screenshots against its **parent** (the colours must be identical; T13a: the table equals today's).
- [ ] 1.4 **A separate commit on top** changes only the five built-in waterfall stops (spec §10; T13b). Name any element other than the waterfall canvas that draws from the same table, so QA can mask it. Hand back this SHA too.

## 2. Palette files and API (FR-144; E1 to E4, K3)

- [ ] 2.1 Tests T10, T11, T12.
- [ ] 2.2 Store, endpoints, CSS endpoint.

## 3. Loader and editor (FR-145; E3, E6, K2)

- [ ] 3.1 Test T14; loader tests (header sent, 401 applies nothing, parent's `?palette=default` honoured).
- [ ] 3.2 Loader on every page but login; "Colours" tab; live preview; contrast warning.

## 4. Verification

- [ ] 4.1 `REQUIREMENTS.md` FR-144 to FR-146; user documentation for the palette files.
- [ ] 4.2 Full unfiltered suite, web tests, `openspec validate --all --strict`, version and traceability checks. No local ASan/UBSan/fuzz.
- [ ] 4.3 QA: screenshot comparison, HK-039 review, `pre_merge_check` in a new worktree.
