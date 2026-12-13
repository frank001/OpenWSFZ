# Architect to QA: PATH-LOG build. Every decode's path goes to a file of its own beside ALL.TXT, so we never rerun to learn which path delivered a row

**Stamped:** 2026-12-13 20:34Z (`date -u`, when drafting began). **To: QA**, who writes the Developer task (HK-015).
- 🔴 **`src/` AND `native/` change: a separate Developer session (HK-011).** Rebuild **both** native binaries after the export change (standing rule, 2026-12-13). `pre_merge_check` before any push (HK-006).
- Branch `arch/path-log` (docs only).

**The Product Owner, 2026-12-13:**
> *"it has occurred a few times that we needed to know which decode path delivered a result and reruns are needed to determine it. how about including the decode paths in the log somewhere"*

and, on the Architect's proposal (separate file, ALL.TXT unchanged, every row including the ones not published, spelled-out path names, on by default, **no message text**, no UI change): *"go with your recommendations"*.

🟢 **Minimal-test rule:** unit tests + QA's code review. **No replay.** The first live night is the check (§8).

**No decode changes.** No decode, gate, publication or feed changes in any way. This is instrumentation only, so the programme dossier §11 is not touched.

## 1. What exists today (why this is small)

- Each published decode already carries its provenance in memory: `DecodeResult.Path` (0 ordinary, 1 residual / third pass, 2 fallback, 3 template; `DecodeResult.cs:55`, `Ft8Decoder.cs:646-655`), `ApKind` (`:70`), `OsdRescued`, `OsdActionable`, `OsdInQso`, `OsdUnconfirmed` (`:77-98`). They are all marked **not serialised**, so ALL.TXT, the panel and UDP never show them.
- The lean engine knows each result's tier (`LeanTier` A / B / CqAp / Qso / Osd, `LeanCycle.cs:40`), and the native call can report the **round** (0–3) of each result (`out_rounds`, `ftz_decoder.h:303`).
- The per-cycle `lean:` line (`Ft8Decoder.cs:943`) has **counts only**.
- **Two things the decoder cannot tell apart today:**
  - **OSD-RESCUE and OSD-WEAK rows** share `FTZ_TIER_OSD` (`ftz_decoder.h:51-52, :67`).
  - **START-CUT retry rows** (`FTZ_FLAG_START_RETRY`) come back as ordinary tier A.
  - Both need a native tag (§4).
- **Not-published OSD rows** are counted (`osd_gated_out`, `osd_unconfirmed`, `Ft8Decoder.cs:895-938`) and dropped inside the decoder. They never reach the daemon, ALL.TXT or any sink.

## 2. The file

- **Name and place:** `decode-paths.csv`, in the **same folder as the configured ALL.TXT** (`decodeLog.path`). Appended to and never rotated, like ALL.TXT. ASCII, CRLF (as `AllTxtWriter.cs:85-88`).
- **Header row** written when the file is created (or is empty), never again.
- **One row per decode row** described in §3, written in the same order as ALL.TXT within a cycle.
- 🔒 **NO MESSAGE TEXT, NO CALLSIGN, NO GRID, NO HASH OF ANY OF THEM** (NFR-021). This is the point: the file can be copied into artefacts and quoted in reports without redaction. QA's NFR-021 scan still applies to anything committed.

### Columns (in this order)

| column | content | example |
|---|---|---|
| `utc` | the cycle stamp exactly as ALL.TXT writes it (`yyMMdd_HHmmss`) | `261213_203430` |
| `dial_mhz` | the dial frequency exactly as the ALL.TXT line has it (`F3`) | `7.074` |
| `snr` | as ALL.TXT | `-14` |
| `dt` | as ALL.TXT (`F1`) | `0.3` |
| `freq_hz` | as ALL.TXT | `1234` |
| `path` | one of the names in §3 | `OSD-WEAK` |
| `round` | lean round 0–3; empty where none applies (template, partial pass) | `0` |
| `pass` | `full` or `partial` (the early pass before the slot ends, FR-131) | `full` |
| `status` | `shown` (on the panel and in ALL.TXT), `hidden` (OSD row that failed the live test, `decoder.osdShowUnconfirmed` off), `gated` (OSD row refused by the plausibility filter or the heard-callsign gate) | `shown` |
| `osd` | for OSD rows only, any of `act` (actionable, FR-179), `unconf` (shown marked, FR-181), `qso` (engaged partner, FR-182), joined by `+`; empty otherwise | `act+qso` |

- **Joining to ALL.TXT:** a `shown` row matches the ALL.TXT line with the same `utc`, `snr`, `dt` and `freq_hz`. **The test in §6 item 3 checks that the count of `shown` rows equals the count of ALL.TXT lines a cycle.** If two ALL.TXT lines in one cycle share all four values, the file still lists them in ALL.TXT's order.

## 3. Which rows, and the path names

**A row is written for:**
- every row written to ALL.TXT (status `shown`);
- every OSD row past the native step that is withheld by the plausibility filter or the heard-callsign gate (`gated`), or by the live test with the setting off (`hidden`).

**Not written:** native candidates that decoded nothing, and rows removed as duplicates of another tier's text (`FR-175`). This is a list of decodes, not a candidate trace.

| `path` | means | source |
|---|---|---|
| `A` | tier A (magnitude likelihoods, BP, CRC) | `LeanTier.A`, not start-cut |
| `START-CUT` | tier A on the retry with the message start blanked (FR-167) | new native tag, §4 |
| `B` | tier B, coherent fallback body (round 0 or a residual round; `round` says which) | `LeanTier.B` |
| `CQ-AP` | the CQ a-priori attempt | `LeanTier.CqAp` |
| `QSO-AP` | the QSO a-priori attempt | `LeanTier.Qso` |
| `OSD-RESCUE` | ordered statistics on a strong candidate (FR-170) | new native tag, §4 |
| `OSD-WEAK` | ordered statistics on a weak candidate (FR-176) | new native tag, §4 |
| `TEMPLATE` | the cross-cycle template stage (XC-BUILD) | `Path == PathTemplate` |

The Developer lists any published-row source this table misses (if any); QA rules on its name. **No row may be written with an empty or unknown `path`.** If the code cannot tell, it writes `UNKNOWN`, and a unit test fails on any `UNKNOWN` from the fixtures.

## 4. The native tag (the only `native/` part)

- **Need:** for each result, tell OSD-RESCUE from OSD-WEAK, and START-CUT from ordinary tier A.
- 🔴 **Constraint: `out_tiers` and every existing branch on a tier value stay exactly as they are.** The managed side's OSD handling (gate, live test, last batch, `OsdRescued`) keys on `LeanTier.Osd` today; it must not have to change.
- **Preferred shape:** a separate per-result **origin byte** buffer (for example `FTZ_ORIGIN_NONE / START_CUT / OSD_RESCUE / OSD_WEAK`), passed by a new params field (params version 9, shim bump), NULL allowed (then nothing is written, as today). The round-0 callback carries it too if batch 1 needs it.
- The Developer may propose another shape; QA checks it against the constraint.
- Rebuild **both** binaries and check the exports of every committed binary (QA's lesson, OSD-WEAK review).

## 5. Setting

- **`decodeLog.pathLog`**, bool, **default true**. False: no file is opened or written. An absent key reads true.
- With `decodeLog.enabled` false (ALL.TXT off), no path file is written either. The path file follows ALL.TXT.
- Wired like the other `decodeLog` keys (`DecodeLogConfig.cs`). It shows on the settings page beside the ALL.TXT setting, if that is shown there.
- **Failure:** an I/O error logs one warning, as `AllTxtWriter` does (`AllTxtWriter.cs` catch blocks), and changes nothing else. ALL.TXT, the panel and every feed are unaffected.

## 6. Unit tests

1. **Nothing else changes:** with the setting on vs off, the decode rows, ALL.TXT bytes, panel batches and every channel's batches are identical on the existing lean fixtures.
2. **No text:** no field of any written row contains any substring of length ≥ 3 of the cycle's message texts, callsigns or grids (checked against the fixture's messages, including hidden and gated rows).
3. **`shown` count == ALL.TXT line count** per cycle, and the `utc / snr / dt / freq_hz` of each `shown` row equal its ALL.TXT line's.
4. **Path names:** each name in §3 is produced on a fixture that makes it. START-CUT, OSD-RESCUE and OSD-WEAK come from the native origin tag. No fixture row is `UNKNOWN`.
5. **Withheld rows:** with `osdShowUnconfirmed` false, a failing OSD row is written `hidden` and is in no sink. A gate-refused OSD row is written `gated`. With the setting true, the same row is `shown` with `osd` = `unconf`.
6. **`osd` flags** `act`, `unconf`, `qso` set exactly as `OsdActionable`, `OsdUnconfirmed`, `OsdInQso`.
7. **Partial pass:** a partial-pass row is written with `pass=partial`, and the full window writes no second `shown` row for it unless ALL.TXT gets a second line.
8. **Setting false** (and `decodeLog.enabled` false): no file is created.
9. **Header:** written once on a new or empty file, not on append.
10. **Native:** the origin buffer NULL gives today's output byte for byte. With it, the tags match the flags that produced each row. `out_tiers` is unchanged in both cases.

🛑 **Do NOT run ASan / UBSan / fuzz locally.**

## 7. Proposed requirements (the Developer adds them as usual; wording may be tightened, sense kept)

- **FR-183 — Each decode's path is logged.** When decode logging is on and `decodeLog.pathLog` is on, the system SHALL append one row per decode row to `decode-paths.csv` beside ALL.TXT, giving the cycle stamp, dial frequency, SNR, DT, audio frequency, the path that produced it, its round, its pass and its status. Rows withheld from publication (ordered-statistics rows refused or not actionable) SHALL be included with their status. ALL.TXT SHALL be unchanged. *Should Have.*
- **FR-184 — The path log holds no message content.** The path file SHALL NOT contain message text, callsigns, grids or any value derived from them. *Must Have.*

## 8. The first live night (whenever it comes; no run of its own)

Read beside the v1.21 night checks on the board:
- `shown` rows == ALL.TXT lines for the night;
- the per-path counts match the `lean:` counters where both exist (for example `OSD-RESCUE` + `OSD-WEAK` `shown` == `osd_act` (+ `osd_unconfirmed` when shown); `hidden` == `osd_unconfirmed` with the setting off; `gated` == `osd_gated_out`);
- no `UNKNOWN`;
- no warning from the writer.

From then on, **"which path delivered this row" is a lookup in the file, not a rerun.**
