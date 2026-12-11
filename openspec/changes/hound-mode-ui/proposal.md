**User-facing:** yes
**To:** QA (for a LATER sprint, not sprint 354)
**Builds on:** `ft8-hound-mode` (FR-154 to FR-158, merged in PR #355, `main` `41c23d48`)
**Captain's approval (2026-12-11, through QA):** "I like that. Go with it"

## Why

Three things are wrong with Hound mode's UI today (Captain, 2026-12-11):

1. The Hound mode checkbox (`web/index.html:153-158`) is always on the main page, which makes it too prominent for a mode he uses rarely.
2. He cannot see which decodes come from a Fox. The only marking is `partner` when a row names him.
3. A newcomer would not know what "Hound mode" means or when to use it.

## What Changes

- **FR-160: Fox rows are always marked**, whether Hound mode is on or off. A row is a Fox row when its text is a DXpedition
  (type 0.1) message: `<call> RR73; <call> <hashed Fox call> <report>`. The marking is a label ("Fox") plus a tooltip, not
  colour alone. The test is narrower than today's `isContestFormTokens` (`web/js/decodeRowClasses.js:38`), so RTTY Roundup
  rows (`TU;`, RST + state/serial) are NOT marked.
- **FR-161: Double-clicking a Fox row (on a phone, tapping it and choosing "Call this Fox") starts Hound mode and the
  engagement in one step.** Hound mode started this way switches itself off when that engagement ends, however it ends.
  **Any** Hound mode, including one ticked by hand, switches itself off after a completed QSO with a Fox (Captain,
  2026-12-11; design D2 table). The daemon's existing refusals (FR-155: offset below 1000 Hz, etc.) still apply and are
  shown. A refused pick leaves Hound mode as it was.
- **FR-163: A Fox already in the log on this band gets a "worked" tag, and the daemon asks before calling it again**
  (Captain, 2026-12-11: a Fox counts one QSO per band, so a repeat call wastes its slots). The answer comes from the
  existing worked-before index, which is built from the whole ADIF log (design D5a).
- **FR-164: A double-click during a running Hound engagement does not silently lose a QSO** (Captain's edge case,
  2026-12-11). After the Fox's report, any pick that would end the engagement asks first, and the same Fox again changes
  nothing. While still calling, switching Fox is immediate. An ordinary row during a click-started call ends Hound mode
  and gets its normal answer: **provisional**, he decides after seeing it (design D3a).
- **FR-166: The Hound's first call goes out only as a whole transmission.** A pick made more than 2.36 s into our own
  slot waits for the next own slot, instead of a cut-short call that uses up one of the 4 attempts (Captain's question
  after his first live engagement, 2026-12-11; design D3b).
- **FR-162: The Hound mode switch row is shown only while Hound mode is on**, or when a new Settings option "Show the Hound
  mode switch on the main page" (stored in the daemon config, default off) is ticked. While Hound mode is on, the notice and
  the switch to turn it off are always visible, whatever the setting.

## Capabilities

### Modified Capabilities

- `hound-mode`: FR-160 to FR-164 and FR-166 added. The texts of FR-154 to FR-158 are unchanged. FR-161 adds what happens after
  FR-157's completion: Hound mode switches off.

## Impact

- **Web UI:** `web/index.html`, `web/settings.html`, `web/js/main.js`, `web/js/decodeRowClasses.js`, `web/js/phoneLayout.js`,
  `web/js/houndMode.js`, `web/js/settings.js` / `settingsLogic.js`, `web/css/app.css`, `web/palette-tokens.json` and the
  four shipped palettes in `web/palettes/`.
- 🔴 **Managed code too, unlike QA's brief ("all web UI").** FR-161's "switches itself off when the engagement ends" belongs
  in the daemon, because only the daemon reliably knows when an engagement has ended (design D2). That means a small change to
  `QsoControllerRouter` and the engage-decode endpoint, one new `TxConfig` field for FR-162, and `IWorkedBeforeIndex`
  injected into `QsoHoundService.Prepare` for FR-163. This is managed code only:
  **no native change and no shim version change** (HK-011: a Developer session does it).
- `REQUIREMENTS.md` FR-160 to FR-164 and FR-166; user documentation (the Hound section); `VERSION` minor bump.
- With no Fox on the air, the only visible change is that the Hound mode checkbox is gone from the main page.

## Out of scope

A Fox-only decode filter; a list of DXpedition callsigns; marking a Fox's plain CQ or its standard messages (design D1);
running as the Fox; SuperFox.
