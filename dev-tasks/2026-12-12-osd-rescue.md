# Developer task: a correct OSD on strong failed candidates, published only for recently heard callsigns (decoder.osdRescue)

**From:** QA, 2026-12-12. **Authorised by:** the Captain ("yes, spec it", relayed by the Architect's spec).

## Branch

`feat/osd-rescue`, from `qa/sprint-osd-cc` (local, unpushed: the study records, the specs, the OpenSpec change and this file). Commit locally. Do not push. One combined PR; QA opens it.

## Read, in this order

1. `qa/rr-study/2026-12-12-2005-architect-to-qa-spec-osd-rescue-build.md`: §2 and then **§4a, which overrides §2** (results unacted on in native; run last in round 0; not in the partial pass; no spots).
2. `openspec/changes/osd-rescue/`: `design.md` (**D4 and D7 are the traps**), `specs/`, `tasks.md` (sections 1 and 2 are your checklist).
3. References for the arm: `qa/decoder-rebuild/osd_desk.py` (the OSD), `bit_profile_rescue.py` `extract` and `run_arm` (the amp metric and the attempt order), `call_check.py` `fields` (the callsign fields the gate uses). Our own code; no WSJT-X code; **not** the vendored `osd_decode` (#361).
4. The pattern for the config key and wiring: `dev-tasks/2026-12-12-start-cut-retry.md` and `openspec/changes/start-cut-retry/`.

## Rules

- Flag off: byte-identical to today. The key defaults to **false**. No UI.
- **An OSD result must do nothing until the gate has passed it**, and even then it feeds nothing (no seen store, no prior, no subtraction, no hash table).
- **No OSD row to any QSO service, spot uploader or UDP feed.** Nothing from this feature may be able to key a transmitter.
- **Do NOT run ASan/UBSan/fuzz locally** (Captain, 2026-11-27). No bare delays in tests.
- `Q`-prefix calls only; no radio maker or model name.
- **Do not start the station daemon,** touch its config directory, or open a serial port or audio device.
- QA's replay needs the marker on a decode and the counters readable from the harness; keep them `internal` with the harness's `InternalsVisibleTo`, or public if that is simpler.
- If a requirement cannot be met as written, stop and tell QA. Likely places: the amp-scale degenerate guard (D2), and test 1.3 (a cycle where both tier A and START-CUT fail but the OSD succeeds).

## Acceptance

The new tests green, the full unfiltered suite green, `tools/check_version_docs.py` and `check_native_version.py` OK.

## Hand-back

To the QA session: commit SHAs, test counts, the shim number, how test 1.3's cycle was built, and anything done differently.

---

## Amendment 2 (Architect, 2026-12-12 22:07Z): publish OSD rows LAST

The replay showed a flaw: 728 of 1,583 OSD rows were decodes the key-off build already made in a later round. Under D7 they kept the OSD tag, so they no longer reached the UDP feed, PSK Reporter or auto-QSO.

**Read:** spec §4b, `openspec/changes/osd-rescue/design.md` **D10** (D7 is void), `tasks.md` section 4. **Branch:** continue `feat/osd-rescue` from `qa/sprint-osd-cc` (it has your `e0af38c0` merged). Commit locally, do not push.

**The rule to meet:** with the key on, every non-OSD row and everything every consumer receives is exactly as with the key off; OSD only adds rows to the panel and ALL.TXT.

Expected to be a managed-only change. Hand back the commit SHA, test counts, and whether native changed.

---

## Amendment 3 (the Captain, 2026-12-13): the key is ON by default

"yes, on by default. proceed", after the re-run (`qa/rr-study/2026-12-12-2207-qa-to-architect-osd-rescue-replay-result.md` §8).

`decoder.osdRescue` defaults to **true**, wired as `decoder.startCutRetry` is: an absent key and a missing `decoder` section read true, an explicit false stays off. Update the doc comments, the tests that assume false, FR-174 in `REQUIREMENTS.md`, and any other text that says "off by default". Native, shim and VERSION 1.19 unchanged. `tasks.md` section 5. Commit locally, do not push.
